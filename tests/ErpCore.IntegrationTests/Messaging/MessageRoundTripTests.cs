using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Wolverine;
using Wolverine.Runtime;

namespace ErpCore.IntegrationTests.Messaging;

/// <summary>
/// An event is stored as JSON and read back after a restart, a scheduled retry or a replay, so whatever it holds must survive the
/// bus's serializer: a value it writes and cannot read comes back empty, with no error (GH #1140). The first delivery hands the
/// object over in memory, so no other test sees this.
/// </summary>
public sealed class MessageRoundTripTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Every_event_of_every_contracts_assembly_reads_back_from_the_store_as_it_was_written()
    {
        await using var host = new BffHarness(postgres);
        await host.InitializeAsync();
        var serializer = host.Factory.Services.GetRequiredService<IWolverineRuntime>().Options.DefaultSerializer;

        // What the releases up to 0.1.6 wrote, and would read after somebody goes back: Wolverine's serializer as it comes.
        var released = new WolverineOptions().DefaultSerializer;
        var events = EventTypes();

        var differences = new List<string>();
        foreach (var type in events)
        {
            var sent = Construct(type);
            var stored = serializer.Write(new Envelope(sent));

            var writtenBefore = Encoding.UTF8.GetString(released.Write(new Envelope(sent)));
            if (writtenBefore != Encoding.UTF8.GetString(stored))
            {
                differences.Add($"{type.Name}: written {Encoding.UTF8.GetString(stored)}, up to 0.1.6 {writtenBefore}");
            }

            Compare(sent, serializer.ReadFromData(type, new Envelope { Data = stored }), type.Name, differences);

            // A bare code is read too.
            var bare = Encoding.UTF8.GetString(stored).Replace("{\"code\":\"AZN\"}", "\"AZN\"", StringComparison.Ordinal);
            Compare(sent, serializer.ReadFromData(type, new Envelope { Data = Encoding.UTF8.GetBytes(bare) }), $"{type.Name} (bare code)", differences);

            // And the name in capitals.
            var capital = Encoding.UTF8.GetString(stored).Replace("{\"code\":", "{\"Code\":", StringComparison.Ordinal);
            Compare(sent, serializer.ReadFromData(type, new Envelope { Data = Encoding.UTF8.GetBytes(capital) }), $"{type.Name} (capital name)", differences);
        }

        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));

        // Without a code nothing is sent and nothing is read.
        var empty = new StockMoved(
            Guid.CreateVersion7(), TenantId.New(), Guid.CreateVersion7(), "receipt", Guid.CreateVersion7(), Guid.CreateVersion7(),
            1m, new Money(10m, default), DateTimeOffset.UnixEpoch, SourceKey: null, ActorUserId: null);
        Assert.ThrowsAny<JsonException>(() => serializer.Write(new Envelope(empty)));
        Assert.ThrowsAny<JsonException>(
            () => serializer.ReadFromData(typeof(StockMoved), new Envelope { Data = released.Write(new Envelope(empty)) }));

        // The API's JSON has options of its own, which the bus's converter is not part of.
        var api = host.Factory.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        Assert.DoesNotContain(api.Converters, converter => converter.CanConvert(typeof(Currency)));
        Assert.Equal(
            """{"amount":10,"currency":{"code":"AZN"}}""",
            JsonSerializer.Serialize(new Money(10m, new Currency("AZN")), api));
    }

    /// <summary>
    /// A message in the store, and a refused posting waiting for its retry, are read by the classes of the version that comes after.
    /// So each release leaves here what it stored; a change of an event that cannot read them loses postings at the upgrade.
    /// </summary>
    [Fact]
    public async Task What_an_earlier_release_stored_is_read_by_todays_events()
    {
        await using var host = new BffHarness(postgres);
        await host.InitializeAsync();
        var serializer = host.Factory.Services.GetRequiredService<IWolverineRuntime>().Options.DefaultSerializer;
        var differences = new List<string>();

        foreach (var (release, expected, stored) in StoredEvents.All)
        {
            var read = serializer.ReadFromData(expected.GetType(), new Envelope { Data = Encoding.UTF8.GetBytes(stored) });
            Compare(expected, read, $"{release} {expected.GetType().Name}", differences);
        }

        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
        Assert.Equal(EventTypes(), StoredEvents.All.Select(sample => sample.Event.GetType()).Distinct().OrderBy(type => type.FullName, StringComparer.Ordinal));
    }

    private static List<Type> EventTypes()
    {
        var events = Directory.GetFiles(AppContext.BaseDirectory, "ErpCore*.Contracts.dll")
            .Select(file => Assembly.Load(new AssemblyName(Path.GetFileNameWithoutExtension(file))))
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => !type.IsAbstract && !type.IsInterface && typeof(ICompanyEvent).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToList();
        Assert.True(events.Count >= 9, $"expected the events of five modules, found: {string.Join(", ", events.Select(type => type.Name))}");
        return events;
    }

    private static object Construct(Type type)
    {
        var constructor = type.GetConstructors().OrderByDescending(candidate => candidate.GetParameters().Length).First();
        return constructor.Invoke([.. constructor.GetParameters().Select(parameter => Sample(parameter.ParameterType))]);
    }

    /// <summary>A value that is not the type's default, so that one lost on the way shows.</summary>
    private static object Sample(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner)
        {
            return Sample(inner);
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            var items = Array.CreateInstance(type.GetGenericArguments()[0], 2);
            items.SetValue(Sample(type.GetGenericArguments()[0]), 0);
            items.SetValue(Sample(type.GetGenericArguments()[0]), 1);
            return items;
        }

        return type switch
        {
            _ when type == typeof(Guid) => Guid.CreateVersion7(),
            _ when type == typeof(string) => "sales:ə-1",
            _ when type == typeof(decimal) => 1234.5678m,
            _ when type == typeof(int) => 7,
            _ when type == typeof(bool) => true,
            _ when type == typeof(DateOnly) => new DateOnly(2026, 12, 31),
            _ when type == typeof(DateTimeOffset) => new DateTimeOffset(2026, 12, 31, 23, 59, 58, TimeSpan.FromHours(4)),
            _ when type == typeof(Currency) => new Currency("AZN"),
            _ when type.IsEnum => Enum.GetValues(type).Cast<object>().Last(),
            _ when type.Namespace?.StartsWith("ErpCore", StringComparison.Ordinal) == true => Construct(type),
            _ => throw new InvalidOperationException($"Teach this test to fill a {type}."),
        };
    }

    private static void Compare(object? sent, object? read, string path, List<string> differences)
    {
        if (sent is IEnumerable list and not string)
        {
            var before = list.Cast<object>().ToList();
            var after = (read as IEnumerable)?.Cast<object>().ToList() ?? [];
            if (before.Count != after.Count)
            {
                differences.Add($"{path}: sent {before.Count} items, read {after.Count}");
                return;
            }

            for (var index = 0; index < before.Count; index++)
            {
                Compare(before[index], after[index], $"{path}[{index}]", differences);
            }
        }
        else if (sent is not null && read is not null && sent.GetType().Namespace?.StartsWith("ErpCore", StringComparison.Ordinal) == true)
        {
            foreach (var property in sent.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                Compare(property.GetValue(sent), property.GetValue(read), $"{path}.{property.Name}", differences);
            }
        }
        else if (!Equals(sent, read))
        {
            differences.Add($"{path}: sent '{sent}', read '{read}'");
        }
    }
}

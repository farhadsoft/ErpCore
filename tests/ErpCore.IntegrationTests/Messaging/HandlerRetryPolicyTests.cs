using System.Collections.Concurrent;
using ErpCore.IntegrationTests.Api;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine;

namespace ErpCore.IntegrationTests.Messaging;

/// <summary>
/// Which failures of a message handler are tried again: one with a database cause anywhere in its exception chain is run again after
/// each of the three cooldowns and then parked; any other failure is parked after the first run, because retrying a bug loops.
/// </summary>
public sealed class HandlerRetryPolicyTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(HandlerFault.Database, 4)]
    [InlineData(HandlerFault.DatabaseUnderAQuery, 4)]
    [InlineData(HandlerFault.DatabaseUnderASave, 4)]
    [InlineData(HandlerFault.NotTheDatabase, 1)]
    [InlineData(HandlerFault.SaveWithoutADatabaseCause, 1)]
    public async Task A_failed_handler_is_retried_only_for_a_database_cause(HandlerFault fault, int runs)
    {
        await using var factory = new ApiFactory(
            postgres,
            ApiFactory.EmptyPluginsDirectory(),
            configureServices: services => services.ConfigureWolverine(
                options => options.Discovery.IncludeType<ThrowingHandler>()));

        var run = Guid.NewGuid();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMessageBus>()
                .PublishAsync(new ThrowingEvent(new TenantId(Guid.NewGuid()), Guid.NewGuid(), run, fault));
        }

        // The message is parked once no run is left, so the count read after the dead letter is the final one.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            ct => TestDatabase.StringsAsync(
                owner,
                $"SELECT id::text FROM wolverine.wolverine_dead_letters WHERE position('{run}' in encode(body, 'escape')) > 0",
                ct),
            parked => parked.Count == 1,
            "the failed message is in the error queue",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(30)));

        Assert.Equal(runs, ThrowingHandler.Runs.GetValueOrDefault(run));
    }
}

public enum HandlerFault
{
    Database,
    DatabaseUnderAQuery,
    DatabaseUnderASave,
    NotTheDatabase,
    SaveWithoutADatabaseCause,
}

public sealed record ThrowingEvent(TenantId TenantId, Guid? ActorUserId, Guid Run, HandlerFault Fault) : ICompanyEvent;

public sealed class ThrowingHandler
{
    /// <summary>How many times each run's event reached the handler.</summary>
    public static readonly ConcurrentDictionary<Guid, int> Runs = new();

    public static void Handle(ThrowingEvent message)
    {
        Runs.AddOrUpdate(message.Run, 1, (_, count) => count + 1);
        throw Build(message.Fault);
    }

    private static Exception Build(HandlerFault fault)
    {
        var database = new NpgsqlException("the connection was lost");
        return fault switch
        {
            HandlerFault.Database => database,
            HandlerFault.DatabaseUnderAQuery => new InvalidOperationException("likely transient", database),
            HandlerFault.DatabaseUnderASave =>
                new InvalidOperationException("likely transient", new DbUpdateException("save failed", database)),
            HandlerFault.NotTheDatabase => new InvalidOperationException("a bug"),
            _ => new InvalidOperationException("a bug", new DbUpdateException("save failed", new TimeoutException())),
        };
    }
}

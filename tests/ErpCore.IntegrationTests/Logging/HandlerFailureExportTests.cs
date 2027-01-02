using System.Collections.Concurrent;
using System.Diagnostics;
using ErpCore.IntegrationTests.Api;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine;

namespace ErpCore.IntegrationTests.Logging;

/// <summary>
/// What leaves the server when a message handler fails: a production host exports to a stand-in collector while three company events
/// fail in their handlers (an exception whose message is a marker, a parser that quotes its marker input, and an aggregate whose inner
/// exception holds one marker while the event's body holds another). The messages go to the error queue at once, and the raw traces,
/// logs and metrics, and the console lines, are searched for every marker once the host has flushed. A fourth event succeeds, so a
/// message span reaches the collector even when every failed handler's span is dropped.
///
/// Wolverine ends a message's span only after the handler returned and the inbox or the error queue was written, so neither the
/// handler's own signal nor the dead letter says that the span is there to be flushed. The test therefore waits until the span of
/// each of the four messages has ended. A flush before that misses the span, the passing one or a failed one that carries a marker, and
/// leaves it to the export at shutdown, which can be lost (see <see cref="OtlpReceiver.Flush"/>).
///
/// Two layers keep a failure's text off a span: Wolverine does not record the exception on the span
/// (<c>RecordExceptionsOnSpans = false</c>), and the trace filter drops any span that still holds an event with data. Each layer alone
/// keeps this test green; it turns red only when both are removed.
/// </summary>
public sealed class HandlerFailureExportTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task No_marker_from_a_failed_handler_reaches_the_collector_or_the_console()
    {
        await using var receiver = await OtlpReceiver.StartAsync();
        var log = new LogCapture();
        var markers = new Dictionary<string, string>
        {
            ["throw"] = RequestLogTests.Marker("throw"),
            ["parse"] = RequestLogTests.Marker("parse"),
            ["inner"] = RequestLogTests.Marker("inner"),
            ["body"] = RequestLogTests.Marker("body"),
        };
        var company = new TenantId(Guid.NewGuid());
        var user = Guid.NewGuid();
        var run = Guid.NewGuid();

        using (var certificates = new IdentityCertificates())
        {
            await using var factory = new ApiFactory(
                postgres,
                ApiFactory.EmptyPluginsDirectory(),
                "Production",
                certificates,
                receiver.Settings,
                services =>
                {
                    log.Register(services);
                    services.ConfigureWolverine(options => options.Discovery.IncludeType<FailingHandlers>());
                });

            // Started after the host, so the host's trace provider has already taken a span when it is counted here as ended.
            var services = factory.Services;
            using var spans = new EndedMessageSpans();

            await using (var scope = services.CreateAsyncScope())
            {
                var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
                await bus.PublishAsync(new FailingThrowEvent(company, user, markers["throw"], "plain"));
                await bus.PublishAsync(new FailingParseEvent(company, user, markers["parse"], "plain"));
                await bus.PublishAsync(new FailingAggregateEvent(company, user, markers["inner"], markers["body"]));
                await bus.PublishAsync(new PassingEvent(company, user, run));
            }

            // The control for the spans: a message that succeeds, whose span is exported whatever happens to the failed ones.
            await Eventually.UntilAsync(
                _ => Task.FromResult(FailingHandlers.Passed.ContainsKey(run)),
                passed => passed,
                "the passing event is handled",
                Ct);

            // The control in the database: each message reached its handler, failed and went to the error queue with its marker.
            var exceptionMarkers = new[] { markers["throw"], markers["parse"], markers["inner"] };
            var deadLetters = await Eventually.UntilAsync(
                cancellation => DeadLettersAsync(exceptionMarkers, markers["body"], cancellation),
                rows => exceptionMarkers.All(marker => rows.Any(row => row.Contains(marker, StringComparison.Ordinal))),
                "a dead letter for each failing handler",
                Ct,
                describe: rows => $"[{string.Join(" | ", rows)}]");
            Assert.Contains(deadLetters, row => row.Contains(markers["body"], StringComparison.Ordinal));

            await Eventually.UntilAsync(
                _ => Task.FromResult(spans.Missing()),
                missing => missing.Count == 0,
                "the span of every message has ended",
                Ct,
                describe: missing => $"still open: {string.Join(", ", missing)}");

            OtlpReceiver.Flush(services);
        }

        // The controls at the collector: the passing message's span and the failure's log record (its exception's type) arrived.
        var traces = receiver.Raw("traces");
        var logs = receiver.Raw("logs");
        var metrics = receiver.Raw("metrics");
        Assert.Contains("messaging.message_type", traces, StringComparison.Ordinal);
        Assert.Contains(typeof(PassingEvent).FullName!, traces, StringComparison.Ordinal);
        Assert.Contains(typeof(InvalidOperationException).FullName!, logs, StringComparison.Ordinal);

        Assert.All(markers, marker =>
        {
            Assert.False(traces.Contains(marker.Value, StringComparison.Ordinal), $"The {marker.Key} marker reached the collector's traces.");
            Assert.False(logs.Contains(marker.Value, StringComparison.Ordinal), $"The {marker.Key} marker reached the collector's logs.");
            Assert.False(metrics.Contains(marker.Value, StringComparison.Ordinal), $"The {marker.Key} marker reached the collector's metrics.");
            Assert.False(log.Text.Contains(marker.Value, StringComparison.Ordinal), $"The {marker.Key} marker reached the console.");
        });

        // The handler's own line was written, in the scope of its event, so the console search above covered the scope too.
        Assert.Contains(log.Lines, line => line.Text.Contains(FailingHandlers.Line, StringComparison.Ordinal));

        // A span carries no exception text and no status description; the company and the user stay in the logs.
        Assert.DoesNotContain("exception.message", traces, StringComparison.Ordinal);
        Assert.DoesNotContain("exception.stacktrace", traces, StringComparison.Ordinal);
        Assert.DoesNotContain("otel.status_description", traces, StringComparison.Ordinal);
        Assert.DoesNotContain(company.Value.ToString(), traces, StringComparison.Ordinal);
        Assert.DoesNotContain(user.ToString(), traces, StringComparison.Ordinal);
    }

    /// <summary>The message types of this test whose processing span has ended; no other test publishes them.</summary>
    private sealed class EndedMessageSpans : IDisposable
    {
        private static readonly string[] Expected =
        [
            typeof(FailingThrowEvent).FullName!,
            typeof(FailingParseEvent).FullName!,
            typeof(FailingAggregateEvent).FullName!,
            typeof(PassingEvent).FullName!,
        ];

        private readonly ConcurrentDictionary<string, bool> _ended = new(StringComparer.Ordinal);

        private readonly ActivityListener _listener;

        public EndedMessageSpans()
        {
            // It asks for no span of its own (no Sample callback): it only hears of the ones the host's provider created.
            _listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == "Wolverine",
                ActivityStopped = span => _ended[span.OperationName] = true,
            };
            ActivitySource.AddActivityListener(_listener);
        }

        public IReadOnlyList<string> Missing() => [.. Expected.Where(type => !_ended.ContainsKey(type))];

        public void Dispose() => _listener.Dispose();
    }

    /// <summary>The dead letters that hold one of the markers.</summary>
    private async Task<IReadOnlyList<string>> DeadLettersAsync(
        IReadOnlyList<string> exceptionMarkers,
        string bodyMarker,
        CancellationToken cancellationToken)
    {
        var filter = string.Join(" OR ", exceptionMarkers.Append(bodyMarker).Select(marker => $"text LIKE '%{marker}%'"));
        var sql =
            "SELECT text FROM (SELECT exception_type || ': ' || exception_message || ' body: ' || encode(body, 'escape') AS text " +
            $"FROM wolverine.wolverine_dead_letters) d WHERE {filter}";
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        return await TestDatabase.StringsAsync(owner, sql, cancellationToken);
    }
}

public sealed record FailingThrowEvent(TenantId TenantId, Guid? ActorUserId, string Marker, string Body) : ICompanyEvent;

public sealed record FailingParseEvent(TenantId TenantId, Guid? ActorUserId, string Marker, string Body) : ICompanyEvent;

public sealed record FailingAggregateEvent(TenantId TenantId, Guid? ActorUserId, string Marker, string Body) : ICompanyEvent;

public sealed record PassingEvent(TenantId TenantId, Guid? ActorUserId, Guid Run) : ICompanyEvent;

public sealed partial class FailingHandlers
{
    public const string Line = "failing test handler started";

    /// <summary>The runs whose passing event was handled.</summary>
    public static readonly ConcurrentDictionary<Guid, bool> Passed = new();

    public static void Handle(PassingEvent message) => Passed[message.Run] = true;

    public static void Handle(FailingThrowEvent message, ILogger<FailingHandlers> logger)
    {
        Started(logger);
        throw new InvalidOperationException(message.Marker);
    }

    public static void Handle(FailingParseEvent message, ILogger<FailingHandlers> logger)
    {
        Started(logger);
        _ = int.Parse(message.Marker, System.Globalization.CultureInfo.InvariantCulture);
    }

    public static void Handle(FailingAggregateEvent message, ILogger<FailingHandlers> logger)
    {
        Started(logger);
        throw new AggregateException(new InvalidOperationException(message.Marker));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = Line)]
    private static partial void Started(ILogger logger);
}

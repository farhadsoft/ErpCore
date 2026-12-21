using System.Diagnostics;
using System.Net;
using System.Text.Json;
using ErpCore.Infrastructure.Logging;
using ErpCore.IntegrationTests.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ErpCore.IntegrationTests.Logging;

/// <summary>
/// What the console log of a production host holds, read through the formatter its shipped configuration selects: one JSON line per
/// request with the route template and never the path, the exception of a failing request as its type and frames without its message,
/// and the trace id of a valid <c>traceparent</c> while <c>tracestate</c> and <c>baggage</c> stay out. Every value a client chose is a
/// marker, and the whole captured text is searched for it.
/// </summary>
public sealed class RequestLogTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string CodeRoute = "/api/ledger/accounts/{code}/entries";

    private readonly LogCapture _log = new();

    private IdentityCertificates _certificates = null!;

    private ApiFactory _factory = null!;

    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _certificates = new IdentityCertificates();
        _factory = Production(postgres, _certificates, _log);
        _client = _factory.CreateClient();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        _certificates.Dispose();
    }

    /// <summary>A production host with the test endpoints and the capture; <paramref name="settings"/> are added host settings.</summary>
    internal static ApiFactory Production(
        PostgresFixture postgres,
        IdentityCertificates certificates,
        LogCapture log,
        IReadOnlyDictionary<string, string?>? settings = null) =>
        new(
            postgres,
            ApiFactory.EmptyPluginsDirectory(),
            "Production",
            certificates,
            settings,
            services =>
            {
                log.Register(services);
                services.AddSingleton<IStartupFilter, LogTestEndpoints>();
            });

    internal static string Marker(string what) => $"mrk{what}{Guid.NewGuid():N}"[..24];

    [Fact]
    public async Task The_shipped_configuration_prints_json_through_the_erpcore_formatter()
    {
        Assert.Equal(200, (int)(await _client.GetAsync("/alive", Ct)).StatusCode);

        Assert.Equal(ErpConsoleFormatter.FormatterName, _log.FormatterName);
        Assert.NotEmpty(_log.Json());
    }

    [Fact]
    public async Task Each_request_writes_one_line_with_its_route_template_and_never_its_path()
    {
        var marker = Marker("path");
        _log.Clear();

        for (var i = 0; i < 100; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync($"/api/ledger/accounts/{marker}/entries", Ct)).StatusCode);
        }

        // The probes a monitor polls every few seconds write no line.
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/alive", Ct)).StatusCode);
        await _client.GetAsync("/health", Ct);

        var lines = _log.Json(ErpLogFields.RequestCategory);
        Assert.Equal(100, lines.Count);
        Assert.All(lines, line =>
        {
            Assert.Equal(CodeRoute, line.GetProperty(ErpLogFields.Route).GetString());
            Assert.Equal("GET", line.GetProperty(ErpLogFields.Method).GetString());
            Assert.Equal(401, line.GetProperty(ErpLogFields.Status).GetInt32());
            Assert.True(line.GetProperty(ErpLogFields.ElapsedMs).GetDouble() >= 0);
            Assert.Matches("^[0-9a-f]{32}$", line.GetProperty(ErpLogFields.TraceId).GetString());
        });
        Assert.DoesNotContain(marker, _log.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_field_names_the_support_bundle_reads_stay_the_same()
    {
        // The support bundle keeps a fixed list of fields by name; a renamed field would silently drop out of it. Literals, not the
        // constants, so a rename has to change this test too.
        _log.Clear();
        await _client.GetAsync($"/api/ledger/accounts/{Marker("f")}/entries", Ct);
        await _client.GetAsync($"/log-test/throw/{Marker("f")}", Ct);

        var request = _log.Json(ErpLogFields.RequestCategory)[0];
        Assert.Equal(
            ["category", "eventId", "level", "message", "method", "ms", "route", "status", "time", "traceId"],
            request.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
        var failed = _log.Json(ErpLogFields.RequestCategory)[^1];
        Assert.True(failed.TryGetProperty("exceptionType", out _));
        var error = Assert.Single(_log.Json(), line => line.TryGetProperty("stack", out _));
        Assert.True(error.TryGetProperty("exceptionType", out _));
        Assert.Equal(ErpConsoleFormatter.FormatterName, "erpcore");
        Assert.Equal("ErpCore.Requests", ErpLogFields.RequestCategory);
    }

    [Theory]
    [InlineData("/api/nothing/{0}?{0}={0}", "/api/{**path}")]
    [InlineData("/{0}.js?{0}={0}", RequestLoggingMiddleware.Unmatched)]
    public async Task A_path_no_endpoint_names_is_logged_as_its_fallback_template_or_as_unmatched(string path, string route)
    {
        // An unknown API path lands on the API's 404 fallback; a missing file matches no endpoint at all.
        var marker = Marker("404");
        _log.Clear();

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, path, marker), Ct)).StatusCode);

        var line = Assert.Single(_log.Json(ErpLogFields.RequestCategory));
        Assert.Equal(route, line.GetProperty(ErpLogFields.Route).GetString());
        Assert.Equal(404, line.GetProperty(ErpLogFields.Status).GetInt32());
        Assert.DoesNotContain(marker, _log.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_method_the_host_does_not_know_is_logged_as_other()
    {
        var marker = Marker("METHOD").ToUpperInvariant();
        _log.Clear();

        using var request = new HttpRequestMessage(new HttpMethod(marker), "/api/nothing");
        await _client.SendAsync(request, Ct);

        var line = Assert.Single(_log.Json(ErpLogFields.RequestCategory));
        Assert.Equal(RequestLoggingMiddleware.OtherMethod, line.GetProperty(ErpLogFields.Method).GetString());
        Assert.DoesNotContain(marker, _log.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failing_request_logs_the_exception_type_and_frames_and_not_its_message()
    {
        var marker = Marker("throw");
        _log.Clear();

        var response = await _client.GetAsync($"/log-test/throw/{marker}", Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var request = Assert.Single(_log.Json(ErpLogFields.RequestCategory));
        Assert.Equal("/log-test/throw/{marker}", request.GetProperty(ErpLogFields.Route).GetString());
        Assert.Equal(500, request.GetProperty(ErpLogFields.Status).GetInt32());
        Assert.Equal(typeof(InvalidOperationException).FullName, request.GetProperty(ErpLogFields.ExceptionType).GetString());
        var traceId = request.GetProperty(ErpLogFields.TraceId).GetString();

        // The exception handler's own error line: the type and the frames, the same trace id and route, no message.
        var error = Assert.Single(_log.Json(), line => line.TryGetProperty(ErpLogFields.Stack, out _));
        Assert.Equal("Error", error.GetProperty(ErpLogFields.Level).GetString());
        Assert.Equal(typeof(InvalidOperationException).FullName, error.GetProperty(ErpLogFields.ExceptionType).GetString());
        Assert.NotEqual(0, error.GetProperty(ErpLogFields.Stack).GetArrayLength());
        Assert.False(error.TryGetProperty(ErpLogFields.ExceptionMessage, out _));
        Assert.Equal(traceId, error.GetProperty(ErpLogFields.TraceId).GetString());
        Assert.Equal("/log-test/throw/{marker}", error.GetProperty(ErpLogFields.Route).GetString());
        Assert.DoesNotContain(marker, _log.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_parser_that_quotes_its_input_leaves_the_input_out_of_the_log()
    {
        var marker = Marker("parse");

        // The control: the parser's message does quote the value, so its absence below is the formatter's doing.
        Assert.Contains(marker, Assert.Throws<FormatException>(() => int.Parse(marker, System.Globalization.CultureInfo.InvariantCulture)).Message, StringComparison.Ordinal);
        _log.Clear();

        Assert.Equal(HttpStatusCode.InternalServerError, (await _client.GetAsync($"/log-test/parse/{marker}", Ct)).StatusCode);

        Assert.Contains(_log.Json(), line => line.TryGetProperty(ErpLogFields.ExceptionType, out var type) && type.GetString() == typeof(FormatException).FullName);
        Assert.DoesNotContain(marker, _log.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_aggregate_logs_every_inner_type_and_no_message_and_ignores_an_overridden_text()
    {
        var marker = Marker("aggr");
        _log.Clear();

        Assert.Equal(HttpStatusCode.InternalServerError, (await _client.GetAsync($"/log-test/aggregate/{marker}", Ct)).StatusCode);

        var error = Assert.Single(_log.Json(), line => line.TryGetProperty(ErpLogFields.Stack, out _));
        Assert.Equal(typeof(AggregateException).FullName, error.GetProperty(ErpLogFields.ExceptionType).GetString());
        var inner = error.GetProperty(ErpLogFields.Inner).EnumerateArray().ToList();
        Assert.Equal(
            [typeof(InvalidOperationException).FullName, typeof(LogTestEndpoints.ToStringException).FullName],
            inner.Select(exception => exception.GetProperty(ErpLogFields.ExceptionType).GetString()));
        var nested = Assert.Single(inner[0].GetProperty(ErpLogFields.Inner).EnumerateArray());
        Assert.Equal(typeof(KeyNotFoundException).FullName, nested.GetProperty(ErpLogFields.ExceptionType).GetString());
        Assert.DoesNotContain(marker, _log.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_trace_id_comes_from_traceparent_and_tracestate_and_baggage_never_reach_the_log()
    {
        var marker = Marker("trace");
        var traceId = ActivityTraceId.CreateRandom().ToHexString();
        _log.Clear();

        using var request = new HttpRequestMessage(HttpMethod.Get, $"/log-test/throw/{Marker("t")}");
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
        request.Headers.Add("tracestate", $"erp={marker}");
        request.Headers.Add("baggage", $"key={marker}");
        request.Headers.UserAgent.ParseAdd(marker);
        Assert.Equal(HttpStatusCode.InternalServerError, (await _client.SendAsync(request, Ct)).StatusCode);

        var line = Assert.Single(_log.Json(ErpLogFields.RequestCategory));
        Assert.Equal(traceId, line.GetProperty(ErpLogFields.TraceId).GetString());
        Assert.All(_log.Json().Where(entry => entry.TryGetProperty(ErpLogFields.TraceId, out _)), entry =>
            Assert.Equal(traceId, entry.GetProperty(ErpLogFields.TraceId).GetString()));
        Assert.DoesNotContain(marker, _log.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_shipped_settings_raise_no_logging_warning_and_health_shows_no_flag()
    {
        var health = await _client.GetAsync("/health", Ct);

        using var body = JsonDocument.Parse(await health.Content.ReadAsStringAsync(Ct));
        Assert.False(body.RootElement.TryGetProperty("exceptionMessagesLogged", out _));
        Assert.DoesNotContain(_log.Lines, line => line.Category == "ErpCore.Logging");
    }

    [Fact]
    public async Task The_switch_writes_messages_warns_at_start_and_shows_on_health()
    {
        var marker = Marker("switch");
        var log = new LogCapture();
        using var certificates = new IdentityCertificates();
        await using var factory = Production(postgres, certificates, log, new Dictionary<string, string?>
        {
            [ErpLogFields.ExceptionMessagesVariable] = "true",
        });
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.InternalServerError, (await client.GetAsync($"/log-test/throw/{marker}", Ct)).StatusCode);
        using var health = JsonDocument.Parse(await (await client.GetAsync("/health", Ct)).Content.ReadAsStringAsync(Ct));

        var error = Assert.Single(log.Json(), line => line.TryGetProperty(ErpLogFields.Stack, out _));
        Assert.Equal(marker, error.GetProperty(ErpLogFields.ExceptionMessage).GetString());
        Assert.Contains(log.Lines, line => line is { Category: "ErpCore.Logging", Level: LogLevel.Warning, EventId: 3 });
        Assert.True(health.RootElement.GetProperty("exceptionMessagesLogged").GetBoolean());
    }

    [Fact]
    public async Task Request_diagnostics_turned_up_to_information_warn_at_start()
    {
        var log = new LogCapture();
        using var certificates = new IdentityCertificates();
        await using var factory = Production(postgres, certificates, log, new Dictionary<string, string?>
        {
            ["Logging__LogLevel__Microsoft.AspNetCore"] = "Information",
        });
        _ = factory.Services;

        Assert.Contains(log.Lines, line => line is { Category: "ErpCore.Logging", Level: LogLevel.Warning, EventId: 1 });
    }

    [Fact]
    public async Task A_connection_string_with_error_detail_warns_at_start()
    {
        var log = new LogCapture();
        using var certificates = new IdentityCertificates();
        await using var factory = Production(postgres, certificates, log, new Dictionary<string, string?>
        {
            ["ConnectionStrings__erpcore"] = postgres.AppConnectionString + ";Include Error Detail=true",
        });
        _ = factory.Services;

        Assert.Contains(log.Lines, line => line is { Category: "ErpCore.Logging", Level: LogLevel.Warning, EventId: 2 });
    }

    [Fact]
    public async Task A_failure_in_development_still_writes_the_request_line_with_its_type()
    {
        var marker = Marker("dev");
        var log = new LogCapture();
        await using var factory = new ApiFactory(
            postgres,
            ApiFactory.EmptyPluginsDirectory(),
            environmentVariables: new Dictionary<string, string?> { ["Logging__Console__FormatterName"] = ErpConsoleFormatter.FormatterName },
            configureServices: services =>
            {
                log.Register(services);
                services.AddSingleton<IStartupFilter, LogTestEndpoints>();
            });
        using var client = factory.CreateClient();

        // The developer page answers outside the pipeline, so the request line sees the exception itself, not the handler's feature.
        Assert.Equal(HttpStatusCode.InternalServerError, (await client.GetAsync($"/log-test/throw/{marker}", Ct)).StatusCode);

        var line = Assert.Single(log.Json(ErpLogFields.RequestCategory));
        Assert.Equal(500, line.GetProperty(ErpLogFields.Status).GetInt32());
        Assert.Equal(typeof(InvalidOperationException).FullName, line.GetProperty(ErpLogFields.ExceptionType).GetString());
    }
}

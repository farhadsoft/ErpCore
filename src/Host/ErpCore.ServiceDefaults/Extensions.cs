using System.Text.Json;
using ErpCore.Infrastructure.Logging;
using ErpCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace ErpCore.ServiceDefaults;

/// <summary>Cross-cutting host wiring shared by the API: OpenTelemetry, resilience, service discovery and health checks.</summary>
public static class Extensions
{
    public static IHostApplicationBuilder AddServiceDefaults(this IHostApplicationBuilder builder)
    {
        builder.Logging.AddErpConsoleFormatter(builder.Configuration);
        builder.ConfigureOpenTelemetry();
        builder.AddDefaultHealthChecks();

        builder.Services.ConfigureHttpClientDefaults(http => http.AddStandardResilienceHandler());
        builder.Services.AddServiceDiscovery();

        return builder;
    }

    public static IHostApplicationBuilder ConfigureOpenTelemetry(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter("ErpCore"))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddSource("Npgsql", "Wolverine"));

        // Metrics, traces and logs go to an OTLP collector only when one is configured; without it nothing leaves the server.
        // The two processors run before the exporter (they are registered first): TraceExportFilter decides which spans and tags may
        // go, LogExportRedactor takes the exception off a record and adds the fixed context fields instead of the logger's scopes.
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            builder.Services.AddOpenTelemetry()
                .WithTracing(tracing => tracing.AddProcessor(new TraceExportFilter()))
                .WithLogging(
                    logging => logging.AddProcessor(new LogExportRedactor()),
                    options =>
                    {
                        options.IncludeScopes = false;
                        options.IncludeFormattedMessage = true;
                    })
                .UseOtlpExporter();
        }

        return builder;
    }

    private static IHostApplicationBuilder AddDefaultHealthChecks(this IHostApplicationBuilder builder)
    {
        var healthChecks = builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"]);

        var connectionString = builder.Configuration.GetConnectionString(ConnectionStringNames.Runtime);
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            healthChecks.AddNpgSql(connectionString, name: "postgres", tags: ["ready"]);

            // A parked message is the operator's to drain; the readiness endpoint says so and the gauge carries the number.
            healthChecks.AddAsyncCheck("dead_letters", async cancellationToken =>
            {
                await using var connection = new NpgsqlConnection(connectionString);
                await connection.OpenAsync(cancellationToken);
                await using var command = new NpgsqlCommand(
                    "SELECT CASE WHEN to_regclass('wolverine.wolverine_dead_letters') IS NULL THEN 0 " +
                    "ELSE (SELECT count(*) FROM wolverine.wolverine_dead_letters) END",
                    connection);
                return DeadLetters.Report((long)(await command.ExecuteScalarAsync(cancellationToken))!);
            }, tags: ["ready"]);
        }

        return builder;
    }

    /// <summary><c>/health</c> reports every check (readiness), <c>/alive</c> only the liveness checks.</summary>
    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = WriteHealthJson });
        app.MapHealthChecks("/alive", new HealthCheckOptions { Predicate = registration => registration.Tags.Contains("live"), ResponseWriter = WriteHealthJson });
        return app;
    }

    /// <summary>Writes the public health report: overall status and per check its name and status; only the dead-letter count is allowed as data, and one flag while exception messages are logged. Descriptions and exceptions go to the log, never the body.</summary>
    private static async Task WriteHealthJson(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";
        using var buffer = new MemoryStream();
        await using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        writer.WriteString("status", report.Status.ToString());
        writer.WriteStartArray("checks");
        foreach (var (name, entry) in report.Entries)
        {
            writer.WriteStartObject();
            writer.WriteString("name", name);
            writer.WriteString("status", entry.Status.ToString());

            // wolverine.wolverine_dead_letters is the instance's global table with no tenant_id; the count is one instance-wide
            // integer with no tenant id, message type, body or exception text, so it identifies no tenant.
            if (entry.Data.TryGetValue("count", out var value) && value is long count)
            {
                writer.WriteStartObject("data");
                writer.WriteNumber("count", count);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        // The debugging switch for exception messages is visible here, so a monitor notices it was left on.
        if (ErpLoggingExtensions.ExceptionMessagesOn(context.RequestServices.GetRequiredService<IConfiguration>()))
        {
            writer.WriteBoolean("exceptionMessagesLogged", true);
        }

        writer.WriteEndObject();
        await writer.FlushAsync();
        buffer.Position = 0;
        await buffer.CopyToAsync(context.Response.Body);
    }
}

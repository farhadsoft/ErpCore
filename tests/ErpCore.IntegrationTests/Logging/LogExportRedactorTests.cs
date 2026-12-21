using ErpCore.Infrastructure.Logging;
using ErpCore.ServiceDefaults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace ErpCore.IntegrationTests.Logging;

/// <summary>
/// What a log record holds after the shipped logging pipeline, without a database: a host is built with the production OpenTelemetry
/// set-up (an endpoint set, so the redactor and the exporter are on) and a processor after the redactor reads each record as the
/// exporter would. The exception is gone and only its type stays; the logger's scopes are not on the record; the company and the user
/// come from the fixed context fields.
/// </summary>
public sealed partial class LogExportRedactorTests
{
    [Fact]
    public void A_record_keeps_the_exception_type_and_no_exception_or_scope()
    {
        var marker = RequestLogTests.Marker("scope");
        var company = Guid.NewGuid();
        var user = Guid.NewGuid();
        var seen = new SeenRecords();

        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Production" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://127.0.0.1:9",
        });
        builder.ConfigureOpenTelemetry();
        builder.Services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddProcessor(seen));

        using (var app = builder.Build())
        {
            var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("ErpCore.Tests.Redactor");
            using (logger.BeginScope(new Dictionary<string, object?> { ["scopeKey"] = marker }))
            using (ErpLogContext.Push(ErpLogScope.ForMessage(company, user)))
            {
                Failed(logger, new InvalidOperationException(marker));
            }
        }

        var record = Assert.Single(seen.Records);
        Assert.False(record.HadException);
        Assert.Contains(new KeyValuePair<string, string?>("exception.type", typeof(InvalidOperationException).FullName), record.Attributes);
        Assert.Contains(new KeyValuePair<string, string?>(ErpLogFields.CompanyId, company.ToString()), record.Attributes);
        Assert.Contains(new KeyValuePair<string, string?>(ErpLogFields.UserId, user.ToString()), record.Attributes);
        Assert.Equal(0, record.Scopes);
        Assert.DoesNotContain(record.Attributes, attribute => attribute.Key == "scopeKey");
        Assert.DoesNotContain(record.Attributes, attribute => attribute.Value?.Contains(marker, StringComparison.Ordinal) == true);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Something failed")]
    private static partial void Failed(ILogger logger, Exception exception);

    private sealed record SeenRecord(bool HadException, IReadOnlyList<KeyValuePair<string, string?>> Attributes, int Scopes);

    /// <summary>Copies what the exporter would read from each record.</summary>
    private sealed class SeenRecords : BaseProcessor<LogRecord>
    {
        private readonly List<SeenRecord> _records = [];

        public IReadOnlyList<SeenRecord> Records
        {
            get
            {
                lock (_records)
                {
                    return [.. _records];
                }
            }
        }

        public override void OnEnd(LogRecord data)
        {
            if (data.CategoryName != "ErpCore.Tests.Redactor")
            {
                return;
            }

            var scopes = 0;
            data.ForEachScope<object?>((_, _) => scopes++, null);
            var attributes = (data.Attributes ?? [])
                .Select(attribute => new KeyValuePair<string, string?>(attribute.Key, attribute.Value?.ToString()))
                .ToList();
            lock (_records)
            {
                _records.Add(new SeenRecord(data.Exception is not null, attributes, scopes));
            }
        }
    }
}

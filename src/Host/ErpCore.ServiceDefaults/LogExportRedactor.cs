using ErpCore.Infrastructure.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace ErpCore.ServiceDefaults;

/// <summary>
/// What a log record may carry to an OTLP endpoint. The exporter writes a record's exception as its type, message and full text, so the
/// exception is taken off the record and only its type stays, as the <c>exception.type</c> attribute. The logger's scopes are not
/// exported (the logging options turn them off); the company, user and route template are added from <see cref="ErpLogContext"/>, the
/// same fixed list the console writes. The switch for exception messages never applies here.
/// </summary>
public sealed class LogExportRedactor : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord data)
    {
        var attributes = new List<KeyValuePair<string, object?>>((data.Attributes?.Count ?? 0) + 4);
        if (data.Attributes is { } existing)
        {
            attributes.AddRange(existing);
        }

        if (data.Exception is { } exception)
        {
            attributes.Add(new("exception.type", exception.GetType().FullName));
            data.Exception = null;
        }

        var context = ErpLogContext.Current;
        if (context?.CompanyId is { } companyId)
        {
            attributes.Add(new(ErpLogFields.CompanyId, companyId.ToString()));
        }

        if (context?.UserId is { } userId)
        {
            attributes.Add(new(ErpLogFields.UserId, userId.ToString()));
        }

        if (context?.Route is { } route)
        {
            attributes.Add(new(ErpLogFields.Route, route));
        }

        data.Attributes = attributes;
    }
}

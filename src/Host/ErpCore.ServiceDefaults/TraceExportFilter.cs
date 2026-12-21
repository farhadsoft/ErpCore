using System.Diagnostics;
using OpenTelemetry;

namespace ErpCore.ServiceDefaults;

/// <summary>
/// Decides what of a span may leave the server when an OTLP endpoint is set. Only the request, message and ErpCore's own spans are
/// exported: the database driver's spans carry the statement text and, on failure, the exception's message, and the HTTP client's carry
/// the outbound URL and record a failure as an exception event, which cannot be edited once added. Those spans are still created (the
/// trace id flows through them), they are only not exported. Of the spans that stay, only the tags on <see cref="AllowedTags"/> are kept:
/// a list of what may go, so a tag a library adds later stays at home. The path, the query, the user agent and the client's tracestate
/// are never on it, and a span that holds an event with data, such as an exception, is not exported at all.
/// </summary>
public sealed class TraceExportFilter : BaseProcessor<Activity>
{
    /// <summary>The sources whose spans may be exported.</summary>
    public static readonly IReadOnlySet<string> ExportedSources = new HashSet<string>(StringComparer.Ordinal)
    {
        "Microsoft.AspNetCore",
        "Wolverine",
        "ErpCore",
    };

    /// <summary>The tags an exported span keeps; every other tag is removed.</summary>
    public static readonly IReadOnlySet<string> AllowedTags = new HashSet<string>(StringComparer.Ordinal)
    {
        "http.request.method",
        "http.route",
        "http.response.status_code",
        "network.protocol.version",
        "url.scheme",
        "error.type",
        "messaging.system",
        "messaging.message_id",
        "messaging.conversation_id",
        "messaging.message_type",
        "messaging.destination",
        "messaging.destination_kind",
        "messaging.message_payload_size_bytes",
        "message.handler",
        "handler.type",
    };

    public override void OnEnd(Activity data)
    {
        if (!ExportedSources.Contains(data.Source.Name) || HasEventWithData(data))
        {
            // The export processor skips a span that is not recorded.
            data.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
            return;
        }

        List<string>? removed = null;
        foreach (var tag in data.TagObjects)
        {
            if (!AllowedTags.Contains(tag.Key))
            {
                (removed ??= []).Add(tag.Key);
            }
        }

        foreach (var key in removed ?? [])
        {
            data.SetTag(key, null);
        }

        // Free text from the client (tracestate) or from an exception (a status description) is not copied either.
        data.TraceStateString = null;
        if (data.StatusDescription is not null)
        {
            data.SetStatus(data.Status);
        }
    }

    private static bool HasEventWithData(Activity activity)
    {
        foreach (var activityEvent in activity.Events)
        {
            if (activityEvent.Name == "exception" || activityEvent.Tags.Any())
            {
                return true;
            }
        }

        return false;
    }
}

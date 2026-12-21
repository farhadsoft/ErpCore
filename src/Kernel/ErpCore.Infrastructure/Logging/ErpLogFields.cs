namespace ErpCore.Infrastructure.Logging;

/// <summary>
/// The field names of a JSON log line. The support bundle reads these names, so a rename is a breaking change for it (test
/// <c>The_field_names_the_support_bundle_reads_stay_the_same</c>).
/// </summary>
public static class ErpLogFields
{
    public const string Time = "time";
    public const string Level = "level";
    public const string Category = "category";
    public const string EventId = "eventId";
    public const string Message = "message";
    public const string TraceId = "traceId";
    public const string CompanyId = "companyId";
    public const string UserId = "userId";
    public const string Route = "route";
    public const string Method = "method";
    public const string Status = "status";
    public const string ElapsedMs = "ms";
    public const string ExceptionType = "exceptionType";
    public const string ExceptionMessage = "exceptionMessage";
    public const string Stack = "stack";
    public const string Inner = "inner";

    /// <summary>The category of the one line written per request.</summary>
    public const string RequestCategory = "ErpCore.Requests";

    /// <summary>
    /// The environment variable that puts exception messages back into the console log for one debugging session (default off). The
    /// app warns at every start while it is on, and <c>/health</c> shows it; the OTLP output never carries them.
    /// </summary>
    public const string ExceptionMessagesVariable = "ERPCORE_LOG_EXCEPTION_MESSAGES";
}

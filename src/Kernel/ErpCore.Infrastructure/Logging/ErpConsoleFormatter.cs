using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace ErpCore.Infrastructure.Logging;

/// <summary>Options of <see cref="ErpConsoleFormatter"/>.</summary>
public sealed class ErpConsoleFormatterOptions : ConsoleFormatterOptions
{
    /// <summary>Writes each exception's message too. Off by default; set from <see cref="ErpLogFields.ExceptionMessagesVariable"/>.</summary>
    public bool IncludeExceptionMessages { get; set; }
}

/// <summary>
/// One JSON object per line, with a fixed list of fields (<see cref="ErpLogFields"/>). The company, user and route template come from
/// <see cref="ErpLogContext"/> and the trace id from the current activity; the logger's scopes are not printed, so a scope another library
/// opens never reaches the output. An exception is written as its type and stack frames, for itself and every inner exception, never
/// with its message: a message can quote the value that was refused (a parser's input, a key that was not found), and an exception that
/// overrides <see cref="Exception.ToString"/> can print more (PostgreSQL's detail). The messages come back only while
/// <see cref="ErpConsoleFormatterOptions.IncludeExceptionMessages"/> is on.
/// </summary>
public sealed class ErpConsoleFormatter : ConsoleFormatter, IDisposable
{
    public const string FormatterName = "erpcore";

    private const int MaxInnerDepth = 4;
    private const int MaxInnerPerLevel = 8;

    private readonly IDisposable? _reload;
    private ErpConsoleFormatterOptions _options;

    public ErpConsoleFormatter(IOptionsMonitor<ErpConsoleFormatterOptions> options)
        : base(FormatterName)
    {
        _options = options.CurrentValue;
        _reload = options.OnChange(changed => _options = changed);
    }

    public void Dispose() => _reload?.Dispose();

    public override void Write<TState>(in LogEntry<TState> logEntry, IExternalScopeProvider? scopeProvider, TextWriter textWriter)
    {
        var message = logEntry.Formatter?.Invoke(logEntry.State, null);
        if (message is null && logEntry.Exception is null)
        {
            return;
        }

        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(ErpLogFields.Time, DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
            writer.WriteString(ErpLogFields.Level, LevelName(logEntry.LogLevel));
            writer.WriteString(ErpLogFields.Category, logEntry.Category);
            writer.WriteNumber(ErpLogFields.EventId, logEntry.EventId.Id);
            if (message is not null)
            {
                writer.WriteString(ErpLogFields.Message, message);
            }

            WriteContext(writer, logEntry.State as RequestLogEntry);
            if (logEntry.Exception is { } exception)
            {
                WriteException(writer, exception, _options.IncludeExceptionMessages, depth: 0);
            }

            writer.WriteEndObject();
        }

        textWriter.Write(Encoding.UTF8.GetString(buffer.WrittenSpan));
        textWriter.Write(Environment.NewLine);
    }

    private static void WriteContext(Utf8JsonWriter writer, RequestLogEntry? request)
    {
        // The activity's id is generated or taken from a valid traceparent only: tracestate and baggage are never read.
        var activity = Activity.Current;
        if (activity is not null && activity.TraceId != default)
        {
            writer.WriteString(ErpLogFields.TraceId, activity.TraceId.ToHexString());
        }

        var context = ErpLogContext.Current;
        if (context?.CompanyId is { } companyId)
        {
            writer.WriteString(ErpLogFields.CompanyId, companyId);
        }

        if (context?.UserId is { } userId)
        {
            writer.WriteString(ErpLogFields.UserId, userId);
        }

        if ((request?.Route ?? context?.Route) is { } route)
        {
            writer.WriteString(ErpLogFields.Route, route);
        }

        if (request is not null)
        {
            writer.WriteString(ErpLogFields.Method, request.Method);
            writer.WriteNumber(ErpLogFields.Status, request.Status);
            writer.WriteNumber(ErpLogFields.ElapsedMs, request.ElapsedMs);
            if (request.ExceptionType is { } exceptionType)
            {
                writer.WriteString(ErpLogFields.ExceptionType, exceptionType);
            }
        }
    }

    private static void WriteException(Utf8JsonWriter writer, Exception exception, bool includeMessages, int depth)
    {
        writer.WriteString(ErpLogFields.ExceptionType, exception.GetType().FullName);
        if (includeMessages)
        {
            writer.WriteString(ErpLogFields.ExceptionMessage, exception.Message);
        }

        writer.WriteStartArray(ErpLogFields.Stack);
        foreach (var frame in Frames(exception))
        {
            writer.WriteStringValue(frame);
        }

        writer.WriteEndArray();

        Exception[] inner = exception is AggregateException aggregate
            ? [.. aggregate.InnerExceptions]
            : exception.InnerException is { } single ? [single] : [];
        if (inner.Length == 0 || depth >= MaxInnerDepth)
        {
            return;
        }

        writer.WriteStartArray(ErpLogFields.Inner);
        foreach (var innerException in inner.Take(MaxInnerPerLevel))
        {
            writer.WriteStartObject();
            WriteException(writer, innerException, includeMessages, depth + 1);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// The frames from <see cref="StackTrace"/>, not from <see cref="Exception.StackTrace"/> or <see cref="Exception.ToString"/>: both are
    /// virtual, so an exception type could put its data there.
    /// </summary>
    private static string[] Frames(Exception exception) =>
        new StackTrace(exception, fNeedFileInfo: true).ToString()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string LevelName(LogLevel level) => level switch
    {
        LogLevel.Trace => "Trace",
        LogLevel.Debug => "Debug",
        LogLevel.Information => "Information",
        LogLevel.Warning => "Warning",
        LogLevel.Error => "Error",
        LogLevel.Critical => "Critical",
        _ => "None",
    };
}

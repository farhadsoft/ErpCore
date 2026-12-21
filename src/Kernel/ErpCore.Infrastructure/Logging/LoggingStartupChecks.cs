using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ErpCore.Infrastructure.Logging;

/// <summary>
/// One Warning at start for each setting that puts request or row data into the log: the operator may have a reason, but should not
/// leave it on by accident.
/// </summary>
public static partial class LoggingStartupChecks
{
    /// <summary>ASP.NET Core's request lines, which hold the whole URL with its query, are written from this category at Information.</summary>
    public const string HostingDiagnosticsCategory = "Microsoft.AspNetCore.Hosting.Diagnostics";

    public static void Run(IConfiguration configuration, ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("ErpCore.Logging");

        if (loggerFactory.CreateLogger(HostingDiagnosticsCategory).IsEnabled(LogLevel.Information))
        {
            HostingDiagnosticsEnabled(logger, HostingDiagnosticsCategory);
        }

        foreach (var connection in configuration.GetSection("ConnectionStrings").GetChildren())
        {
            if (IncludesErrorDetail(connection.Value))
            {
                ErrorDetailIncluded(logger, connection.Key);
            }
        }

        if (ErpLoggingExtensions.ExceptionMessagesOn(configuration))
        {
            ExceptionMessagesOn(logger, ErpLogFields.ExceptionMessagesVariable);
        }
    }

    private static bool IncludesErrorDetail(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return false;
        }

        try
        {
            return new NpgsqlConnectionStringBuilder(connectionString).IncludeErrorDetail;
        }
        catch (ArgumentException)
        {
            // Not a valid connection string: the database connection reports that itself.
            return false;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning,
        Message = "{Category} logs at Information: request lines with the whole URL and its query reach the log. Keep it at Warning outside a debugging session")]
    private static partial void HostingDiagnosticsEnabled(ILogger logger, string category);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning,
        Message = "Connection string {Name} sets Include Error Detail: database errors carry row values into the log. Remove it outside a debugging session")]
    private static partial void ErrorDetailIncluded(ILogger logger, string name);

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning,
        Message = "{Variable} is on: exception messages, which can quote the data that was refused, are written to the console log. Turn it off after the debugging session")]
    private static partial void ExceptionMessagesOn(ILogger logger, string variable);
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ErpCore.Infrastructure.Logging;

public static class ErpLoggingExtensions
{
    /// <summary>
    /// Registers <see cref="ErpConsoleFormatter"/>; <c>Logging:Console:FormatterName</c> selects it (appsettings.json does, Development
    /// keeps the plain one). The host and the bootstrap logger both call this, so a plugin's load error is written the same way.
    /// </summary>
    public static ILoggingBuilder AddErpConsoleFormatter(this ILoggingBuilder logging, IConfiguration configuration)
    {
        var includeMessages = ExceptionMessagesOn(configuration);
        logging.AddConsoleFormatter<ErpConsoleFormatter, ErpConsoleFormatterOptions>(options =>
            options.IncludeExceptionMessages = includeMessages);
        return logging;
    }

    /// <summary>Whether <see cref="ErpLogFields.ExceptionMessagesVariable"/> is set to true.</summary>
    public static bool ExceptionMessagesOn(IConfiguration configuration) =>
        configuration.GetValue(ErpLogFields.ExceptionMessagesVariable, false);
}

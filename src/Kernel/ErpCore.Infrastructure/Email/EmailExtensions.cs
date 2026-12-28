using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Infrastructure.Email;

/// <summary>
/// Registers the mail transport: SMTP when <c>Email:Smtp:Host</c> is set, the log otherwise. Outside Development the host refuses to
/// start without an SMTP host, so a message with a one-time token is never logged in production.
/// </summary>
public static class EmailExtensions
{
    /// <summary>No mail server is set: a message is written to the log and nobody receives it.</summary>
    public static bool LogsMail(IConfiguration configuration) => string.IsNullOrWhiteSpace(configuration["Email:Smtp:Host"]);

    public static IServiceCollection AddErpEmail(this IServiceCollection services, IConfiguration configuration)
    {
        if (LogsMail(configuration))
        {
            services.AddSingleton<IEmailTransport, LoggingEmailTransport>();
        }
        else
        {
            services.AddSingleton<IEmailTransport, SmtpEmailTransport>();
        }

        services.AddOptions<EmailOptions>().Bind(configuration.GetSection("Email"));
        return services;
    }
}

namespace ErpCore.Infrastructure.Email;

/// <summary>Delivers a rendered message: SMTP in production, the log in Development.</summary>
public interface IEmailTransport
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

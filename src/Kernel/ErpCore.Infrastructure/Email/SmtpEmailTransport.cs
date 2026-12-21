using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using Microsoft.Extensions.Options;

namespace ErpCore.Infrastructure.Email;

/// <summary>Sends through SMTP. A message's attachments become real mail attachments, so an invoice PDF leaves the process as one.</summary>
public sealed class SmtpEmailTransport(IOptions<EmailOptions> options) : IEmailTransport
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var email = options.Value;
        var smtp = email.Smtp;

        using var mail = new MailMessage(email.From!, message.To, message.Subject, message.Text);
        mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(message.Html, null, MediaTypeNames.Text.Html));
        foreach (var attachment in message.Attachments ?? [])
        {
            mail.Attachments.Add(new Attachment(
                new MemoryStream(attachment.Content.ToArray(), writable: false),
                attachment.FileName,
                attachment.ContentType));
        }

        using var client = new SmtpClient(smtp.Host!, smtp.Port) { EnableSsl = smtp.EnableSsl };
        if (!string.IsNullOrEmpty(smtp.Username))
        {
            client.Credentials = new NetworkCredential(smtp.Username, smtp.Password);
        }

        await client.SendMailAsync(mail, cancellationToken);
    }
}

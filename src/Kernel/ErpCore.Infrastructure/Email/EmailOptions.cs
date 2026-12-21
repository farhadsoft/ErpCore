namespace ErpCore.Infrastructure.Email;

/// <summary>Configuration section <c>Email</c>: the sender address and the SMTP server (see docs/self-hosting.md).</summary>
public sealed class EmailOptions
{
    public string? From { get; set; }

    public SmtpOptions Smtp { get; set; } = new();
}

/// <summary>The SMTP server the transport talks to; <c>Email:Smtp:Host</c> empty means log instead of send.</summary>
public sealed class SmtpOptions
{
    public string? Host { get; set; }

    public int Port { get; set; } = 587;

    public string? Username { get; set; }

    public string? Password { get; set; }

    public bool EnableSsl { get; set; } = true;
}

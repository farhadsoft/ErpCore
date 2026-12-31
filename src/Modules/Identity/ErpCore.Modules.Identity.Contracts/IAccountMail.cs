namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// The mail of the anonymous account pages (confirmation link, reset link, "you already have an account"): it leaves after the page
/// has answered, so neither the time of the answer nor a mail server that is down tells whether an address has an account.
/// </summary>
public interface IAccountMail
{
    /// <summary>Completes when no message is waiting to be sent: for a caller that reads what was sent, such as the demo seed.</summary>
    Task WhenSentAsync(CancellationToken cancellationToken);
}

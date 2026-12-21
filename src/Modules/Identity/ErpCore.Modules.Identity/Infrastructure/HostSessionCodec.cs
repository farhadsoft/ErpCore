using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The pure half of the session store: the random id the cookie carries, the hash the row is keyed by, and the protected ticket.
/// No database here, so the unit tests reach every branch.
/// </summary>
internal static class HostSessionCodec
{
    /// <summary>The Data Protection purpose of a stored ticket: a cookie's own protector cannot open it, nor this one a cookie.</summary>
    public const string Purpose = "ErpCore.Identity.HostSessionTicket.v1";

    /// <summary>256 random bits, base64url: what the cookie's small ticket names.</summary>
    public static string NewId() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>The row key of a session id: SHA-256, lower-case hex.</summary>
    public static string Hash(string sessionId)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sessionId)));
    }

    /// <summary>
    /// The protector of one session: the raw id is a sub-purpose, so the key ring alone (a database dump that holds it, before
    /// ERPCO-79) opens no ticket, and a ticket copied into another row opens for nobody (Security Expert T78-01, T78-02).
    /// </summary>
    public static IDataProtector ProtectorFor(IDataProtectionProvider provider, string sessionId)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        return provider.CreateProtector(Purpose, sessionId);
    }

    public static byte[] Protect(IDataProtector protector, AuthenticationTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(protector);
        ArgumentNullException.ThrowIfNull(ticket);
        return protector.Protect(TicketSerializer.Default.Serialize(ticket));
    }

    /// <summary>The largest protected ticket a session may store: a principal bomb is refused, never written (Security T78-11).</summary>
    public const int MaxTicketBytes = 16 * 1024;

    /// <summary>
    /// The ticket, or null when the bytes do not open: the key ring changed (retiring old keys does that on purpose), the value is
    /// damaged or was written by someone else. Never throws for bad input; the caller treats null as no session.
    /// </summary>
    public static AuthenticationTicket? TryUnprotect(IDataProtector protector, byte[] protectedTicket) =>
        TryUnprotect(protector, protectedTicket, out _);

    /// <summary>
    /// As above, and names the kind of failure (the exception type only, never its message, which can quote the payload) for a
    /// data-free log line. Only the decrypt and the deserialize are inside the catch: nothing here touches the database.
    /// </summary>
    public static AuthenticationTicket? TryUnprotect(IDataProtector protector, byte[] protectedTicket, out string? failure)
    {
        ArgumentNullException.ThrowIfNull(protector);
        ArgumentNullException.ThrowIfNull(protectedTicket);

        try
        {
            var ticket = TicketSerializer.Default.Deserialize(protector.Unprotect(protectedTicket));
            failure = ticket is null ? "UnknownTicketFormat" : null;
            return ticket;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or EndOfStreamException
            or InvalidOperationException or ArgumentException or OverflowException)
        {
            // CryptographicException from the key ring, or EndOfStream/Format/InvalidOperation from a damaged payload: all mean the same.
            failure = exception.GetType().Name;
            return null;
        }
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

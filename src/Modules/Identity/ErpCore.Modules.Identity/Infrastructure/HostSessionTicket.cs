namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// One browser session of the host (the BFF): the cookie names it by a random id, and this row holds the rest. The key is the SHA-256
/// of that id, never the id itself, so a database dump or a backup holds nothing a browser could send back as a cookie. The ticket
/// (the user, the company and the refresh token) is Data Protection ciphertext. Global like the key ring: the row is read before any
/// company is known, so <see cref="TenantId"/> is an ordinary column, not a tenant policy. Never audited (<c>AuditCapture.Skip</c>).
/// </summary>
internal sealed class HostSessionTicket
{
    public HostSessionTicket(
        string id,
        Guid userId,
        Guid? tenantId,
        byte[] ticket,
        DateTimeOffset createdAt,
        DateTimeOffset signedInAt,
        DateTimeOffset absoluteExpiresAt,
        DateTimeOffset expiresAt,
        DateTimeOffset? tokenExpiresAt)
    {
        Id = id;
        UserId = userId;
        TenantId = tenantId;
        Ticket = ticket;
        CreatedAt = createdAt;
        SignedInAt = signedInAt;
        AbsoluteExpiresAt = absoluteExpiresAt;
        ExpiresAt = expiresAt;
        TokenExpiresAt = tokenExpiresAt;
    }

    /// <summary>The SHA-256 of the session id, lower-case hex.</summary>
    public string Id { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>The company the session is in, if any: what ending one company's sessions filters on.</summary>
    public Guid? TenantId { get; private set; }

    /// <summary>The serialized ticket, protected with its own Data Protection purpose.</summary>
    public byte[] Ticket { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// When the user signed in at the token server: a company switch stores a new row but carries this over, so switching never
    /// restarts the absolute lifetime (GH #6, T78-08).
    /// </summary>
    public DateTimeOffset SignedInAt { get; private set; }

    /// <summary>
    /// <see cref="SignedInAt"/> plus the company's session lifetime: the latest the session lives, however active it is. A renewal
    /// slides <see cref="ExpiresAt"/> but never past it; changing the company's lifetime recomputes it for that company's rows.
    /// </summary>
    public DateTimeOffset AbsoluteExpiresAt { get; private set; }

    /// <summary>The sliding expiry, never later than <see cref="AbsoluteExpiresAt"/>: the one column a read and the sweep compare.</summary>
    public DateTimeOffset ExpiresAt { get; private set; }

    /// <summary>
    /// The access token expiry the ticket carries (its <c>expires_at</c> token): the order of the session's refreshes. A renewal
    /// writes only a ticket at least this new, so a request that read the session before a refresh cannot put the rotated-away
    /// refresh token back (Security T78-09). Null for a ticket without one.
    /// </summary>
    public DateTimeOffset? TokenExpiresAt { get; private set; }
}

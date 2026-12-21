namespace ErpCore.Infrastructure.Tenancy;

/// <summary>
/// The claim types the platform reads from a token. The values are the standard JWT names; the Identity module's tests pin
/// <see cref="Subject"/> to <c>OpenIddictConstants.Claims.Subject</c>, so the kernel needs no OpenIddict reference.
/// </summary>
public static class ErpClaims
{
    public const string Subject = "sub";

    public const string TenantId = "tenant_id";
}

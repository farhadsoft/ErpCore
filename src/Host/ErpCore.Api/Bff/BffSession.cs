using System.Security.Claims;

namespace ErpCore.Api.Bff;

/// <summary>
/// One browser session: the refresh token that renews it, when the current access token expires, and the principal the identity
/// token proved. The access and identity tokens themselves are not kept: nothing in the host uses them, and a smaller ticket keeps
/// the stored session row small.
/// </summary>
internal sealed record BffSession(string RefreshToken, DateTimeOffset ExpiresAt, ClaimsPrincipal Principal);

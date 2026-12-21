using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// A clock a test moves by hand, so token lifetimes and access caches can be crossed without waiting. It is also the host's
/// <see cref="TimeProvider"/>, so the OpenID Connect handler and the app agree on when a token expires.
/// </summary>
internal sealed class FakeClock(DateTimeOffset? start = null) : TimeProvider, IClock
{
    private DateTimeOffset _now = start ?? DateTimeOffset.UtcNow;

    public DateTimeOffset UtcNow => _now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now = _now.Add(by);
}

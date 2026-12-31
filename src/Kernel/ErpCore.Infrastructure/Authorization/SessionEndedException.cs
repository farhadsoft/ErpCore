namespace ErpCore.Infrastructure.Authorization;

/// <summary>
/// The session a company switch was replacing ended while the switch ran (a password reset, an ended session), so the store wrote
/// no new one in its place.
/// </summary>
public sealed class SessionEndedException : Exception
{
    public SessionEndedException()
        : base("The session being replaced is no longer there; no new session was stored.")
    {
    }

    public SessionEndedException(string message)
        : base(message)
    {
    }

    public SessionEndedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

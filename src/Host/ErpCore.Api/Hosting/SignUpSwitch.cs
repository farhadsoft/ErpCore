namespace ErpCore.Api.Hosting;

/// <summary>
/// <c>Identity:SignUp:Enabled</c>: whether anyone may create a company from the sign-in page. Open (<c>true</c>) unless set; a closed
/// instance keeps its companies and invitations, it only stops new companies from the public page. Read on every request, so a
/// configuration reload takes effect without a restart; a value that is not <c>true</c> or <c>false</c> stops the host at startup, and
/// one that arrives by a later reload closes sign-up.
/// </summary>
internal sealed class SignUpSwitch(IConfiguration configuration)
{
    public const string Key = "Identity:SignUp:Enabled";

    public bool IsOpen => configuration[Key] is not { } value || (bool.TryParse(value, out var open) && open);
}

/// <summary>The raw <see cref="SignUpSwitch.Key"/> value, only so the host can refuse an invalid one when it starts.</summary>
internal sealed class SignUpSwitchOptions
{
    public string? Enabled { get; set; }

    public bool IsValid => Enabled is null || bool.TryParse(Enabled, out _);
}

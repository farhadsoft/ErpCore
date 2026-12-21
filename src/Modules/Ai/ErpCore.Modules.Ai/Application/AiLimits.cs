namespace ErpCore.Modules.Ai.Application;

/// <summary>
/// The budgets and rate limits of Design 11 (owner decision D3), section <c>Ai:Limits</c>. The rate limits are counted in
/// memory per instance (<see cref="ProposalLimiter"/>), like the sign-in limits, so a second instance doubles the allowance.
/// </summary>
internal sealed class AiLimits
{
    public const string Section = "Ai:Limits";

    /// <summary>Longest instruction an admin may send, in characters.</summary>
    public int MaxInstructionLength { get; set; } = 2_000;

    /// <summary>Model calls per proposal: the first answer plus at most three corrections or continuations.</summary>
    public int MaxRoundTrips { get; set; } = 4;

    /// <summary>Output tokens per model call.</summary>
    public int MaxOutputTokens { get; set; } = 4_000;

    /// <summary>Wall time for a whole proposal, all round-trips together.</summary>
    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>Proposals one user may ask for in a rolling hour, in this company or any other.</summary>
    public int ProposalsPerUserPerHour { get; set; } = 10;

    /// <summary>Proposals all the members of one company may ask for together in a rolling day.</summary>
    public int ProposalsPerCompanyPerDay { get; set; } = 60;

    /// <summary>Proposals all the companies of this instance may ask for together in a rolling day (ERPCO-311).</summary>
    public int ProposalsPerInstancePerDay { get; set; } = 500;

    public bool IsValid =>
        MaxInstructionLength > 0 && MaxRoundTrips > 0 && MaxOutputTokens > 0 && TimeoutSeconds > 0
        && ProposalsPerUserPerHour > 0 && ProposalsPerCompanyPerDay > 0 && ProposalsPerInstancePerDay > 0;
}

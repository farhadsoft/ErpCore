using System.Text.Json.Nodes;
using ErpCore.SharedKernel;
using Json.Patch;

namespace ErpCore.Modules.Ai.Contracts;

/// <summary>
/// What the admin asked for, about one entity (Design 1 and 9). <c>Definition</c> is the effective definition,
/// <c>Overlay</c> the company's active overlay and <c>BaseVersion</c> the overlay version both came from, as the Metadata reader
/// returns them. <c>Language</c> is the admin's UI language tag (for example <c>az</c>); labels are written in it and in <c>en</c>.
/// </summary>
public sealed record ConfigurationRequest(
    string Entity,
    string Instruction,
    JsonObject Definition,
    JsonObject Overlay,
    int BaseVersion,
    string Language);

/// <summary>Something the assistant decided on the admin's behalf (for example marking a field personal), shown next to the diff.</summary>
public sealed record ProposalWarning(string Code, string Field, string Message);

/// <summary>
/// A proposed overlay change that has passed the Studio's own preview checks but is not applied. The admin applies it, if at all,
/// through the Studio with <c>BaseVersion</c>.
/// </summary>
public sealed record MetadataPatchProposal(
    int BaseVersion,
    JsonPatch Patch,
    string Rationale,
    IReadOnlyList<ProposalWarning> Warnings);

/// <summary>The error codes the assistant answers with, besides the Metadata module's own (for example <c>metadata.overlay_stale</c>).</summary>
public static class ConfigurationAssistantErrors
{
    /// <summary>No model provider is configured for this company or instance: the assistant is off.</summary>
    public const string NotConfigured = "ai.not_configured";

    /// <summary>The model provider failed or timed out. The message names no provider detail.</summary>
    public const string ProviderUnavailable = "ai.provider_unavailable";

    /// <summary>The model's answer broke a rule twice, or did not finish: nothing is proposed. The message is a safe reason.</summary>
    public const string ProposalRejected = "ai.proposal_rejected";

    /// <summary>The instruction is empty or longer than the limit.</summary>
    public const string InstructionInvalid = "ai.instruction_invalid";
}

/// <summary>
/// Turns an admin's instruction into a verified overlay patch for one entity. It returns a patch, never code, and applies nothing:
/// there is no write path in the Ai module.
/// </summary>
public interface IConfigurationAssistant
{
    Task<Result<MetadataPatchProposal>> ProposeAsync(ConfigurationRequest request, CancellationToken cancellationToken);
}

using System.Globalization;
using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Ai.Application;
using ErpCore.Modules.Ai.Contracts;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Ai.Endpoints;

/// <summary>
/// The configuration assistant's API (Design 10). A proposal is checked cheapest first and nothing reaches the model before
/// every check passed: the permission (401, 403), the body (413, 400), the instruction (422), the entity (404) and the version the
/// caller holds (409 <c>metadata.overlay_stale</c>), then the rate limits and the one-in-flight rule (429). The endpoint is the only
/// caller of <see cref="IConfigurationAssistant.ProposeAsync"/>. It returns a proposal and applies nothing.
/// </summary>
internal static class AiEndpoints
{
    /// <summary>A proposal body carries an entity name, an instruction of at most 2,000 characters and a version.</summary>
    public const int MaxBodyBytes = 16 * 1024;

    private static readonly JsonSerializerOptions BodyJson = new(JsonSerializerDefaults.Web);

    public static RouteGroupBuilder MapAi(this RouteGroupBuilder group)
    {
        group.MapPost("/configuration/proposals", ProposeAsync)
            .RequirePermission(MetadataPermissions.DefinitionsManage)
            .WithSummary("Proposes an overlay patch for one entity from a plain-language instruction")
            .WithDescription(
                "Returns `baseVersion`, `patch`, `rationale` and `warnings`; nothing is applied. Hand the patch to the entity's "
                + "overlay preview, and apply it there with `baseVersion`.");

        group.MapGet("/status", StatusAsync)
            .RequirePermission(MetadataPermissions.DefinitionsManage)
            .WithSummary("Says whether the configuration assistant is configured, and its limits")
            .WithDescription("The provider and model ids when one is configured. Never a key.");

        return group;
    }

    private static async Task<IResult> ProposeAsync(
        HttpContext http,
        TenantContext tenant,
        IEntityConfigurationReader reader,
        ProposalLimiter limiter,
        IConfigurationAssistant assistant,
        IOptions<AiLimits> options,
        CancellationToken cancellationToken)
    {
        var body = await ReadBodyAsync(http.Request, cancellationToken);
        if (body.IsFailure)
        {
            return AiProblems.Failure(body.Error!);
        }

        var request = body.Value;
        var limits = options.Value;
        var instruction = request.Instruction?.Trim() ?? "";
        if (instruction.Length == 0 || instruction.Length > limits.MaxInstructionLength)
        {
            return AiProblems.Failure(new Error(
                ConfigurationAssistantErrors.InstructionInvalid,
                $"Write what you need in 1 to {limits.MaxInstructionLength} characters."));
        }

        var configuration = await reader.ReadAsync(request.Entity!, cancellationToken);
        if (configuration.IsFailure)
        {
            return AiProblems.Failure(configuration.Error!);
        }

        var current = configuration.Value;
        if (request.BaseVersion != current.Version)
        {
            return AiProblems.Failure(new Error(
                "metadata.overlay_stale",
                "The entity was changed since you opened it. Reload it and ask again."));
        }

        if (tenant is not { UserId: { } user, Current: { } company })
        {
            return AiProblems.Failure(PatchVerifier.Forbidden);
        }

        var decision = limiter.TryAcquire(user, company);
        if (decision.Slot is null)
        {
            http.Response.Headers.RetryAfter = ((long)decision.RetryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            return AiProblems.Failure(AiProblems.Limited(decision));
        }

        Result<MetadataPatchProposal> result;
        using (decision.Slot)
        {
            result = await assistant.ProposeAsync(
                new ConfigurationRequest(
                    current.Entity,
                    instruction,
                    current.Definition,
                    current.Overlay,
                    current.Version,
                    AdministratorLanguage.Normalize(request.Language)),
                cancellationToken);
        }

        if (result.IsFailure)
        {
            return AiProblems.Failure(result.Error!);
        }

        var proposal = result.Value;
        return Results.Ok(new ProposalResponse(
            proposal.BaseVersion,
            JsonSerializer.SerializeToElement(proposal.Patch),
            proposal.Rationale,
            [.. proposal.Warnings.Select(warning => new WarningResponse(warning.Code, warning.Field, warning.Message))]));
    }

    private static async Task<IResult> StatusAsync(
        IChatClientSource source,
        IOptions<AiLimits> options,
        CancellationToken cancellationToken)
    {
        using var lease = await source.AcquireAsync(cancellationToken);
        var limits = options.Value;
        return Results.Ok(new StatusResponse(
            lease is not null,
            lease?.ProviderId,
            lease?.ModelId,
            new LimitsResponse(
                limits.MaxInstructionLength,
                limits.ProposalsPerUserPerHour,
                limits.ProposalsPerCompanyPerDay,
                PatchCompiler.MaxOperations,
                MaxBodyBytes)));
    }

    /// <summary>
    /// Reads at most <see cref="MaxBodyBytes"/> and one byte more, whatever <c>Content-Length</c> claims, so a chunked body cannot
    /// slip past the cap; then reads the JSON object.
    /// </summary>
    private static async Task<Result<ProposalRequest>> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var tooLarge = new Error(AiProblems.RequestTooLarge, $"The request body may be at most {MaxBodyBytes} bytes.");
        if (request.ContentLength > MaxBodyBytes)
        {
            return Result.Failure<ProposalRequest>(tooLarge);
        }

        var buffer = new byte[MaxBodyBytes + 1];
        var read = 0;
        while (read < buffer.Length)
        {
            var count = await request.Body.ReadAsync(buffer.AsMemory(read), cancellationToken);
            if (count == 0)
            {
                break;
            }

            read += count;
        }

        if (read > MaxBodyBytes)
        {
            return Result.Failure<ProposalRequest>(tooLarge);
        }

        var invalid = new Error(
            AiProblems.RequestInvalid,
            "Send a JSON object with entity, instruction, baseVersion and, if you like, language.");
        ProposalRequest? body;
        try
        {
            body = JsonSerializer.Deserialize<ProposalRequest>(buffer.AsSpan(0, read), BodyJson);
        }
        catch (JsonException)
        {
            return Result.Failure<ProposalRequest>(invalid);
        }

        return body is { Entity.Length: > 0, BaseVersion: >= 0 }
            ? Result.Success(body)
            : Result.Failure<ProposalRequest>(invalid);
    }

    /// <summary>The proposal request: the entity, the admin's instruction, the overlay version the page holds, the UI language.</summary>
    internal sealed record ProposalRequest(string? Entity, string? Instruction, int? BaseVersion, string? Language);

    internal sealed record ProposalResponse(int BaseVersion, JsonElement Patch, string Rationale, IReadOnlyList<WarningResponse> Warnings);

    internal sealed record WarningResponse(string Code, string Field, string Message);

    internal sealed record StatusResponse(bool Configured, string? Provider, string? Model, LimitsResponse Limits);

    internal sealed record LimitsResponse(
        int MaxInstructionLength,
        int ProposalsPerUserPerHour,
        int ProposalsPerCompanyPerDay,
        int MaxOperations,
        int MaxRequestBytes);
}

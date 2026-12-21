using ErpCore.Modules.Ai.Application;
using ErpCore.Modules.Ai.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Modules.Ai.Endpoints;

/// <summary>
/// The one place that turns an Ai or Metadata <see cref="Error"/> into an RFC 7807 problem (Design 10). The code travels in
/// the <c>code</c> extension so the Studio panel can react to it; the title is the error's own message, which never carries provider
/// text (the assistant writes a fixed one).
/// </summary>
internal static class AiProblems
{
    /// <summary>A rate limit or the one-in-flight rule refused the proposal; <c>Retry-After</c> says when to ask again.</summary>
    public const string RateLimited = "ai.rate_limited";

    /// <summary>The request body is larger than <see cref="AiEndpoints.MaxBodyBytes"/>.</summary>
    public const string RequestTooLarge = "ai.request_too_large";

    /// <summary>The request body is not the JSON object the endpoint takes.</summary>
    public const string RequestInvalid = "ai.request_invalid";

    public static IResult Failure(Error error)
    {
        var status = error.Code switch
        {
            ConfigurationAssistantErrors.NotConfigured => StatusCodes.Status409Conflict,
            ConfigurationAssistantErrors.InstructionInvalid => StatusCodes.Status422UnprocessableEntity,
            ConfigurationAssistantErrors.ProposalRejected => StatusCodes.Status422UnprocessableEntity,
            ConfigurationAssistantErrors.ProviderUnavailable => StatusCodes.Status502BadGateway,
            RateLimited => StatusCodes.Status429TooManyRequests,
            RequestTooLarge => StatusCodes.Status413PayloadTooLarge,
            "ai.forbidden" => StatusCodes.Status403Forbidden,
            "metadata.entity_not_found" => StatusCodes.Status404NotFound,
            "metadata.overlay_stale" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        };

        return Results.Problem(
            statusCode: status,
            title: error.Message,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }

    public static Error Limited(LimitDecision decision) => decision.Reason switch
    {
        LimitReason.InFlight => new Error(RateLimited, "Your previous request to the assistant is still running. Wait for it to finish."),
        LimitReason.Company => new Error(RateLimited, "Your company has used today's requests to the assistant. Try again later."),
        LimitReason.Instance => new Error(RateLimited, "The assistant has had today's requests for this installation. Try again later."),
        _ => new Error(RateLimited, "You have used this hour's requests to the assistant. Try again later."),
    };
}

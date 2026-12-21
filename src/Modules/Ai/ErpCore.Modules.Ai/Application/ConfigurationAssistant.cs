using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using ErpCore.Modules.Ai.Contracts;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.SharedKernel;
using Json.Patch;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Ai.Application;

/// <summary>
/// The configuration assistant (Designs 1 to 6): masks the instruction, asks the model with the six tools, compiles each
/// tool call (answering "ok" or the compiler's message, so the model can correct itself once), and runs the Studio's own preview on
/// the finished patch through <see cref="PatchVerifier"/>. A second refusal, a model that does not finish within
/// <see cref="AiLimits.MaxRoundTrips"/> calls, or an empty proposal ends as <c>ai.proposal_rejected</c>. It writes nothing and
/// stores nothing; the one log line holds counts, latency, token counts and ids, never text.
/// </summary>
internal sealed partial class ConfigurationAssistant(
    IChatClientSource source,
    PatchVerifier verifier,
    IEntityConfigurationReader reader,
    IOptions<AiLimits> options,
    TimeProvider time,
    ILogger<ConfigurationAssistant> logger) : IConfigurationAssistant
{
    public const int MaxRationaleLength = 1_000;

    /// <summary>The tools as the model is shown them: the vocabulary's own names, descriptions and argument schemas.</summary>
    private static readonly IList<AITool> Tools =
    [
        .. ToolVocabulary.All.Select(tool => (AITool)AIFunctionFactory.CreateDeclaration(
            tool.Name,
            tool.Description,
            JsonSerializer.SerializeToElement(tool.Parameters),
            returnJsonSchema: null)),
    ];

    /// <summary>Errors that are not the model's fault: they end the proposal at once, unchanged.</summary>
    private static readonly HashSet<string> CallerErrors = new(StringComparer.Ordinal)
    {
        PatchVerifier.Forbidden.Code,
        "metadata.overlay_stale",
        "metadata.entity_not_found",
        "metadata.tenant_required",
    };

    private readonly AiLimits _limits = options.Value;

    public async Task<Result<MetadataPatchProposal>> ProposeAsync(ConfigurationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var instruction = request.Instruction?.Trim() ?? "";
        if (instruction.Length == 0 || instruction.Length > _limits.MaxInstructionLength)
        {
            return Fail(new Error(
                ConfigurationAssistantErrors.InstructionInvalid,
                $"Write what you need in 1 to {_limits.MaxInstructionLength} characters."));
        }

        using var lease = await source.AcquireAsync(cancellationToken);
        if (lease is null)
        {
            return Fail(new Error(
                ConfigurationAssistantErrors.NotConfigured,
                "No AI provider is configured, so the configuration assistant is off."));
        }

        var started = time.GetTimestamp();
        var run = new Run(lease);
        var result = await RunAsync(request, InstructionMasker.Mask(instruction), lease.Client, run, cancellationToken);
        var outcome = result.IsSuccess ? "ok" : result.Error!.Code;
        var operations = result.IsSuccess ? result.Value.Patch.Operations.Count : 0;
        var warnings = result.IsSuccess ? result.Value.Warnings.Count : 0;
        var elapsedMs = (long)time.GetElapsedTime(started).TotalMilliseconds;
        Log.Proposal(
            logger,
            request.Entity,
            outcome,
            run.RoundTrips,
            operations,
            warnings,
            elapsedMs,
            run.InputTokens,
            run.OutputTokens,
            lease.ProviderId,
            lease.ModelId);
        return result;
    }

    private async Task<Result<MetadataPatchProposal>> RunAsync(
        ConfigurationRequest request,
        string maskedInstruction,
        IChatClient client,
        Run run,
        CancellationToken cancellationToken)
    {
        var configuration = new EntityConfiguration(
            request.Entity, (JsonObject)request.Definition.DeepClone(), (JsonObject)request.Overlay.DeepClone(), request.BaseVersion);
        var messages = PromptBuilder.Build(request, await reader.ListAsync(cancellationToken), maskedInstruction);
        var chatOptions = new ChatOptions
        {
            Tools = Tools,
            ToolMode = ChatToolMode.Auto,
            Temperature = 0,
            MaxOutputTokens = _limits.MaxOutputTokens,
        };

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(_limits.TimeoutSeconds), time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        var compiler = new PatchCompiler(configuration);
        var refusals = 0;
        while (run.RoundTrips < _limits.MaxRoundTrips)
        {
            run.RoundTrips++;
            ChatResponse response;
            try
            {
                response = await client.GetResponseAsync(messages, chatOptions, linked.Token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
#pragma warning disable CA1031 // A provider failure of any kind is an expected outcome here; its text can echo the prompt, so only its type is logged.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                Log.ProviderFailed(logger, exception.GetType().Name, run.ProviderId, run.ModelId);
                return Result.Failure<MetadataPatchProposal>(new Error(
                    ConfigurationAssistantErrors.ProviderUnavailable,
                    "The AI provider did not answer. Try again later; manual editing in Studio still works."));
            }

            run.InputTokens += response.Usage?.InputTokenCount ?? 0;
            run.OutputTokens += response.Usage?.OutputTokenCount ?? 0;
            messages.AddRange(response.Messages);

            var calls = response.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>().ToList();
            if (calls.Count > 0)
            {
                var answers = new List<AIContent>(calls.Count);
                Error? refusal = null;
                foreach (var call in calls)
                {
                    var added = compiler.Add(new ToolCall(call.Name, Arguments(call)));
                    refusal ??= added.Error;
                    answers.Add(new FunctionResultContent(call.CallId, added.IsSuccess ? "ok" : $"refused: {added.Error!.Message}"));
                }

                if (refusal is not null && ++refusals >= 2)
                {
                    return Rejected(refusal);
                }

                messages.Add(new ChatMessage(ChatRole.Tool, answers));
                continue;
            }

            var built = compiler.Build();
            var verified = built.IsSuccess
                ? await verifier.VerifyAsync(request.Entity, built.Value.BaseVersion, built.Value.Operations, cancellationToken)
                : Result.Failure<OverlayPreviewResult>(built.Error!);
            if (verified.IsSuccess)
            {
                return Result.Success(new MetadataPatchProposal(
                    built.Value.BaseVersion,
                    built.Value.Operations.Deserialize<JsonPatch>()!,
                    Rationale(response.Text),
                    [.. built.Value.Warnings.Select(warning => new ProposalWarning(warning.Code, warning.Field, warning.Message))]));
            }

            if (CallerErrors.Contains(verified.Error!.Code))
            {
                return Result.Failure<MetadataPatchProposal>(verified.Error);
            }

            if (++refusals >= 2)
            {
                return Rejected(verified.Error);
            }

            compiler = new PatchCompiler(configuration);
            messages.Add(new ChatMessage(
                ChatRole.User,
                $"The whole proposal was refused and discarded: {verified.Error.Message} Propose the change again from the start, with the tools."));
        }

        return Rejected(new Error(
            ConfigurationAssistantErrors.ProposalRejected,
            $"The assistant did not finish within {_limits.MaxRoundTrips} steps."));
    }

    private static JsonObject? Arguments(FunctionCallContent call) =>
        call.Arguments is null ? null : JsonSerializer.SerializeToNode(call.Arguments) as JsonObject;

    private static string Rationale(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= MaxRationaleLength ? trimmed : string.Concat(trimmed.AsSpan(0, MaxRationaleLength), "…");
    }

    private static Result<MetadataPatchProposal> Rejected(Error reason) =>
        Result.Failure<MetadataPatchProposal>(new Error(
            ConfigurationAssistantErrors.ProposalRejected,
            $"The assistant could not make a valid proposal: {reason.Message}"));

    private static Result<MetadataPatchProposal> Fail(Error error) => Result.Failure<MetadataPatchProposal>(error);

    private sealed class Run(ChatClientLease lease)
    {
        public string ProviderId { get; } = lease.ProviderId;

        public string ModelId { get; } = lease.ModelId;

        public int RoundTrips { get; set; }

        public long InputTokens { get; set; }

        public long OutputTokens { get; set; }
    }

    private static partial class Log
    {
        [LoggerMessage(
            Level = LogLevel.Information,
            Message = "AI proposal for {Entity}: {Outcome}, {RoundTrips} round-trips, {Operations} operations, {Warnings} warnings, "
                + "{ElapsedMs} ms, {InputTokens} input and {OutputTokens} output tokens, provider {ProviderId}, model {ModelId}")]
        public static partial void Proposal(
            ILogger logger,
            string entity,
            string outcome,
            int roundTrips,
            int operations,
            int warnings,
            long elapsedMs,
            long inputTokens,
            long outputTokens,
            string providerId,
            string modelId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI provider {ProviderId} ({ModelId}) failed with {ExceptionType}")]
        public static partial void ProviderFailed(ILogger logger, string exceptionType, string providerId, string modelId);
    }
}

using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Ai.Application;
using ErpCore.Modules.Ai.Contracts;
using ErpCore.Modules.Ai.Tests.Compiler;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Ai.Tests.Assistant;

/// <summary>
/// An assistant over the product fixture of the compiler tests, a scripted model, an admin of one company, a previewer that answers
/// what the test says and a logger that keeps every line.
/// </summary>
internal sealed class AssistantHarness
{
    public static readonly TenantId Company = new(Guid.Parse("0193b6a8-0000-7000-8000-00000000c0de"));
    public static readonly Guid User = Guid.Parse("0193b6a8-0000-7000-8000-0000000000a1");

    public AssistantHarness(ScriptedChatClient? client, params Result<OverlayPreviewResult>[] previews)
    {
        Client = client;
        Previewer = new QueuedPreviewer(previews);
        var verifier = new PatchVerifier(
            new AdminAccess(),
            new TenantContext { Current = Company, UserId = User },
            Previewer);
        Assistant = new ConfigurationAssistant(
            client is null ? new UnconfiguredChatClientSource() : new FixedSource(client),
            verifier,
            new FixedReader(),
            Options.Create(new AiLimits()),
            TimeProvider.System,
            Logger);
    }

    public ScriptedChatClient? Client { get; }

    public QueuedPreviewer Previewer { get; }

    public CapturingLogger<ConfigurationAssistant> Logger { get; } = new();

    public ConfigurationAssistant Assistant { get; }

    public static ConfigurationRequest Request(string instruction, string language = "az")
    {
        var product = CompilerFixture.Product();
        return new ConfigurationRequest(product.Entity, instruction, product.Definition, product.Overlay, product.Version, language);
    }

    public static Result<OverlayPreviewResult> Accepted() =>
        Result.Success(new OverlayPreviewResult(new JsonObject { ["name"] = "product" }, new JsonArray()));

    public Task<Result<MetadataPatchProposal>> ProposeAsync(string instruction) =>
        Assistant.ProposeAsync(Request(instruction), TestContext.Current.CancellationToken);

    internal sealed class QueuedPreviewer(IEnumerable<Result<OverlayPreviewResult>> answers) : IOverlayPreviewer
    {
        private readonly Queue<Result<OverlayPreviewResult>> _answers = new(answers);

        public List<JsonNode> Patches { get; } = [];

        public Task<Result<OverlayPreviewResult>> PreviewAsync(string entity, int baseVersion, JsonNode patch, CancellationToken cancellationToken)
        {
            Patches.Add(patch.DeepClone());
            return Task.FromResult(_answers.TryDequeue(out var answer) ? answer : Accepted());
        }
    }

    internal sealed class FixedSource(ScriptedChatClient client) : IChatClientSource
    {
        public ValueTask<ChatClientLease?> AcquireAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<ChatClientLease?>(new ChatClientLease(client, "scripted", "scripted-model", ownsClient: false));
    }

    /// <summary>The entity list the reader gives: labels only, as the Metadata reader returns them.</summary>
    internal sealed class FixedReader : IEntityConfigurationReader
    {
        public Task<Result<EntityConfiguration>> ReadAsync(string entity, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(CompilerFixture.Product()));

        public Task<IReadOnlyList<EntityListing>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<EntityListing>>(
            [
                new EntityListing("product", new JsonObject { ["en"] = "Product", ["az"] = "Məhsul" }, false),
                new EntityListing("customer", new JsonObject { ["en"] = "Customer", ["az"] = "Müştəri" }, false),
                new EntityListing("x_vehicle", new JsonObject { ["en"] = "Vehicle" }, true),
            ]);
    }

    private sealed class AdminAccess : ITenantAccessResolver
    {
        public ValueTask<TenantAccess> GetAsync(Guid userId, TenantId tenantId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new TenantAccess(true, [MetadataPermissions.DefinitionsManage]));
    }
}

/// <summary>Keeps every formatted log line and its structured values.</summary>
internal sealed class CapturingLogger<T> : ILogger<T>
{
    public List<string> Lines { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? string.Join(" ", pairs.Select(pair => $"{pair.Key}={pair.Value}")) : "";
        Lines.Add($"{formatter(state, exception)} | {values} | {exception}");
    }
}

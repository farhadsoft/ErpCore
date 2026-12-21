using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Metadata.Application;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Metadata.Tests;

/// <summary>
/// <see cref="IOverlayPreviewer"/>, the preview another module (the AI configuration assistant) gets: the Studio's own guard,
/// limits and schema decide, and nothing is ever written or locked.
/// </summary>
public sealed class OverlayPreviewerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string AddVin =
        """[{ "op": "add", "path": "/customFields/-", "value": { "name": "x_vin", "type": "string", "maxLength": 17, "label": { "en": "VIN" } } }]""";

    [Fact]
    public async Task Preview_returns_the_effective_definition_and_the_diff_for_an_allowed_patch()
    {
        var store = new RecordingOverlayStore();

        var result = await Previewer(store).PreviewAsync("customer", 0, JsonNode.Parse(AddVin)!, Ct);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var fields = result.Value.Effective["fields"]!.AsArray().OfType<JsonObject>().Select(field => field["name"]!.GetValue<string>());
        Assert.Contains("x_vin", fields);
        Assert.Contains("x_vin", result.Value.Diff.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Preview_rejects_a_path_outside_the_vocabulary()
    {
        var result = await Previewer(new RecordingOverlayStore()).PreviewAsync(
            "customer",
            0,
            JsonNode.Parse("""[{ "op": "add", "path": "/baseFields/name/type", "value": "number" }]""")!,
            Ct);

        Assert.Equal("metadata.patch_not_allowed", result.Error?.Code);
    }

    [Fact]
    public async Task Preview_rejects_more_than_200_operations()
    {
        var operations = new JsonArray();
        for (var index = 0; index < 201; index++)
        {
            operations.Add(new JsonObject { ["op"] = "add", ["path"] = "/label", ["value"] = new JsonObject { ["en"] = $"L{index}" } });
        }

        var result = await Previewer(new RecordingOverlayStore()).PreviewAsync("customer", 0, operations, Ct);

        Assert.Equal("metadata.limit_exceeded", result.Error?.Code);
    }

    [Fact]
    public async Task Preview_rejects_a_change_to_source()
    {
        var result = await Previewer(new RecordingOverlayStore()).PreviewAsync(
            "customer",
            0,
            JsonNode.Parse("""[{ "op": "add", "path": "/source", "value": "custom" }]""")!,
            Ct);

        Assert.Equal("metadata.source_immutable", result.Error?.Code);
    }

    [Fact]
    public async Task Preview_rejects_a_schema_invalid_result()
    {
        var result = await Previewer(new RecordingOverlayStore()).PreviewAsync(
            "customer",
            0,
            JsonNode.Parse("""[{ "op": "add", "path": "/customFields/-", "value": { "name": "x_ratio", "type": "float", "label": { "en": "Ratio" } } }]""")!,
            Ct);

        Assert.True(result.IsFailure);
        Assert.Equal("metadata.invalid_overlay", result.Error!.Code);
    }

    [Fact]
    public async Task Preview_rejects_a_document_that_is_not_a_json_patch()
    {
        var result = await Previewer(new RecordingOverlayStore()).PreviewAsync(
            "customer",
            0,
            JsonNode.Parse("""[{ "op": "teleport", "path": "/label" }]""")!,
            Ct);

        Assert.Equal("metadata.patch_not_allowed", result.Error?.Code);
    }

    [Fact]
    public async Task Preview_refuses_a_stale_base_version()
    {
        var result = await Previewer(new RecordingOverlayStore()).PreviewAsync("customer", 3, JsonNode.Parse(AddVin)!, Ct);

        Assert.Equal("metadata.overlay_stale", result.Error?.Code);
    }

    [Fact]
    public async Task Preview_writes_nothing()
    {
        var store = new RecordingOverlayStore();

        var result = await Previewer(store).PreviewAsync("customer", 0, JsonNode.Parse(AddVin)!, Ct);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.True(
            store.Writes.Count == 0,
            $"A preview wrote or locked: {string.Join(", ", store.Writes)}");
        Assert.Equal(0, store.ActiveVersion);
        Assert.Empty(store.Documents);
    }

    private static OverlayPreviewer Previewer(RecordingOverlayStore store) =>
        new(new OverlayChangeService(
            store,
            new MetadataValidator(),
            new TenantContext { Current = TenantId.New(), UserId = Guid.CreateVersion7() },
            new SystemClock(),
            Options.Create(new MetadataLimits()),
            new FakeRecordStore(),
            []));

    /// <summary>An in-memory store that records every call that locks, writes or ends a unit of work.</summary>
    private sealed class RecordingOverlayStore : IOverlayStore
    {
        public List<string> Documents { get; } = [];

        public List<string> Writes { get; } = [];

        public int ActiveVersion { get; private set; }

        public Task<OverlaySnapshot> ReadAsync(string entity, CancellationToken cancellationToken) =>
            Task.FromResult(Snapshot());

        public Task<OverlaySnapshot> LockAsync(string entity, CancellationToken cancellationToken)
        {
            Writes.Add("lock");
            return Task.FromResult(Snapshot());
        }

        public Task<ApplyOutcome> AppendAsync(
            string entity,
            string document,
            DateTimeOffset now,
            Guid? userId,
            CancellationToken cancellationToken)
        {
            Writes.Add("append");
            Documents.Add(document);
            ActiveVersion = Documents.Count;
            return Task.FromResult(new ApplyOutcome(false, ActiveVersion));
        }

        public Task<ApplyOutcome> ActivateAsync(string entity, int version, DateTimeOffset now, CancellationToken cancellationToken)
        {
            Writes.Add("activate");
            ActiveVersion = version;
            return Task.FromResult(new ApplyOutcome(false, version));
        }

        public Task CommitAsync(CancellationToken cancellationToken)
        {
            Writes.Add("commit");
            return Task.CompletedTask;
        }

        public Task RollbackAsync(CancellationToken cancellationToken)
        {
            Writes.Add("rollback");
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<string>> DocumentsAsync(string entity, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>([.. Documents]);

        public Task<OverlayVersions> VersionsAsync(string entity, CancellationToken cancellationToken) =>
            Task.FromResult(new OverlayVersions(ActiveVersion, []));

        public Task<IReadOnlyList<string>> ActiveCustomEntitiesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        private OverlaySnapshot Snapshot() =>
            Documents.Count == 0
                ? OverlaySnapshot.None
                : new OverlaySnapshot(true, ActiveVersion, Documents[ActiveVersion - 1]);
    }
}

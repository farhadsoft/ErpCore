using System.Text.Json;
using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Metadata.Application;
using ErpCore.SharedKernel;
using Json.Patch;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Metadata.Tests;

/// <summary>
/// The pipeline's decisions, without a database: which type a returning field may have, whether a field may stop being personal,
/// the limits, and the two ways a caller can be out of date.
/// </summary>
public sealed class OverlayChangeServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string NumberField =
        """{ "customFields": [{ "name": "x_a", "type": "number", "label": { "en": "A" } }] }""";

    private static readonly string StringField =
        """{ "customFields": [{ "name": "x_a", "type": "string", "label": { "en": "A" } }] }""";

    private static readonly string PersonalField =
        """{ "customFields": [{ "name": "x_a", "type": "string", "label": { "en": "A" }, "personal": true }] }""";

    [Fact]
    public async Task A_name_from_a_rolled_back_version_cannot_come_back_with_another_type()
    {
        var store = new FakeOverlayStore();
        store.Documents.Add(NumberField);

        var result = await Service(store).ApplyAsync(
            "customer",
            0,
            Patch("""[{ "op": "add", "path": "/customFields/-", "value": { "name": "x_a", "type": "boolean", "label": { "en": "A" } } }]"""),
            TestContext.Current.CancellationToken);

        Assert.Equal("metadata.field_name_reused", result.Error?.Code);
        Assert.Contains("number", result.Error!.Message, StringComparison.Ordinal);
        Assert.Equal("name=x_a type=boolean earlierType=number", Facts(result.Error));
        Assert.Empty(store.Written);
    }

    [Fact]
    public async Task The_same_name_may_come_back_with_the_type_it_was_declared_with()
    {
        var store = new FakeOverlayStore();
        store.Documents.Add(NumberField);

        var result = await Service(store).ApplyAsync(
            "customer",
            0,
            Patch("""[{ "op": "add", "path": "/customFields/-", "value": { "name": "x_a", "type": "number", "label": { "en": "A" } } }]"""),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(2, result.Value);
        Assert.Single(store.Written);
    }

    [Fact]
    public async Task Personal_data_cannot_stop_being_personal()
    {
        var store = new FakeOverlayStore();
        store.Documents.Add(PersonalField);
        store.ActiveVersion = 1;

        var result = await Service(store).ApplyAsync(
            "customer",
            1,
            Patch("""[{ "op": "replace", "path": "/customFields/0/personal", "value": false }]"""),
            TestContext.Current.CancellationToken);

        Assert.Equal("metadata.personal_downgrade_refused", result.Error?.Code);
        Assert.Equal("name=x_a", Facts(result.Error));
    }

    [Fact]
    public async Task A_name_declared_twice_is_named_as_a_fact()
    {
        var store = new FakeOverlayStore();
        store.Documents.Add(NumberField);
        store.ActiveVersion = 1;

        var result = await Service(store).ApplyAsync(
            "customer",
            1,
            Patch("""[{ "op": "add", "path": "/customFields/-", "value": { "name": "x_a", "type": "number", "label": { "en": "A" } } }]"""),
            TestContext.Current.CancellationToken);

        Assert.Equal("metadata.duplicate_field", result.Error?.Code);
        Assert.Equal("name=x_a", Facts(result.Error));
    }

    [Fact]
    public async Task A_field_may_become_personal()
    {
        var store = new FakeOverlayStore();
        store.Documents.Add(StringField);
        store.ActiveVersion = 1;

        var result = await Service(store).ApplyAsync(
            "customer",
            1,
            Patch("""[{ "op": "add", "path": "/customFields/0/personal", "value": true }]"""),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.Error?.Message);
    }

    [Fact]
    public async Task A_type_change_on_the_active_overlay_is_refused_but_string_to_text_is_allowed()
    {
        var store = new FakeOverlayStore();
        store.Documents.Add(StringField);
        store.ActiveVersion = 1;
        var service = Service(store);
        var cancellationToken = TestContext.Current.CancellationToken;

        var narrowed = await service.ApplyAsync(
            "customer",
            1,
            Patch("""[{ "op": "replace", "path": "/customFields/0/type", "value": "number" }]"""),
            cancellationToken);
        var widened = await service.ApplyAsync(
            "customer",
            1,
            Patch("""[{ "op": "replace", "path": "/customFields/0/type", "value": "text" }]"""),
            cancellationToken);

        Assert.Equal("metadata.type_change_refused", narrowed.Error?.Code);
        Assert.True(widened.IsSuccess, widened.Error?.Message);
    }

    [Fact]
    public async Task A_custom_field_over_the_limit_is_refused()
    {
        var store = new FakeOverlayStore();

        var result = await Service(store, new MetadataLimits { MaxCustomFieldsPerEntity = 2 }).ApplyAsync(
            "customer",
            0,
            Patch(
                """
                [
                  { "op": "add", "path": "/customFields/-", "value": { "name": "x_a", "type": "string", "label": { "en": "A" } } },
                  { "op": "add", "path": "/customFields/-", "value": { "name": "x_b", "type": "string", "label": { "en": "B" } } },
                  { "op": "add", "path": "/customFields/-", "value": { "name": "x_c", "type": "string", "label": { "en": "C" } } }
                ]
                """),
            TestContext.Current.CancellationToken);

        Assert.Equal("metadata.limit_exceeded", result.Error?.Code);
    }

    [Fact]
    public async Task An_overlay_over_the_byte_limit_is_refused()
    {
        var store = new FakeOverlayStore();

        var result = await Service(store, new MetadataLimits { MaxOverlayBytes = 40 }).ApplyAsync(
            "customer",
            0,
            Patch("""[{ "op": "add", "path": "/customFields/-", "value": { "name": "x_a", "type": "string", "label": { "en": "A" } } }]"""),
            TestContext.Current.CancellationToken);

        Assert.Equal("metadata.limit_exceeded", result.Error?.Code);
    }

    [Fact]
    public async Task A_company_entity_over_the_limit_is_refused()
    {
        var store = new FakeOverlayStore();
        store.Custom.Add("x_existing");

        var result = await Service(store, new MetadataLimits { MaxCustomEntitiesPerTenant = 1 }).ApplyAsync(
            "x_project",
            0,
            Patch("""[{ "op": "add", "path": "/customFields/-", "value": { "name": "x_a", "type": "string", "label": { "en": "A" } } }]"""),
            TestContext.Current.CancellationToken);

        Assert.Equal("metadata.limit_exceeded", result.Error?.Code);
    }

    [Theory]
    [InlineData("""[{ "op": "add", "path": "/baseFields/notAField", "value": { "hidden": true } }]""", "metadata.unknown_base_field")]
    [InlineData(
        """[{ "op": "replace", "path": "/customFields/0/name", "value": "x_b" }]""",
        "metadata.field_immutable")]
    public async Task A_patch_the_guard_refuses_never_reaches_storage(string patch, string code)
    {
        var store = new FakeOverlayStore();

        var result = await Service(store).ApplyAsync("customer", 0, Patch(patch), TestContext.Current.CancellationToken);

        Assert.Equal(code, result.Error?.Code);
        Assert.Empty(store.Written);
    }

    [Theory]
    [InlineData("""[{ "op": "add", "path": "/baseFields/phone/hidden", "value": true }]""", "hidden")]
    [InlineData("""[{ "op": "add", "path": "/baseFields/phone/label", "value": { "en": "Mobile" } }]""", "label")]
    public async Task The_first_change_to_a_built_in_field_previews_and_applies_on_an_empty_overlay(string patch, string property)
    {
        var store = new FakeOverlayStore();

        var preview = await Service(store).PreviewAsync("customer", 0, Patch(patch), Ct);
        var applied = await Service(store).ApplyAsync("customer", 0, Patch(patch), Ct);

        Assert.True(preview.IsSuccess, preview.Error?.Message);
        Assert.True(applied.IsSuccess, applied.Error?.Message);
        var written = JsonNode.Parse(Assert.Single(store.Written))!;
        Assert.NotNull(written["baseFields"]?["phone"]?[property]);
    }

    [Fact]
    public async Task A_later_change_to_a_built_in_field_keeps_what_was_already_overridden()
    {
        var store = new FakeOverlayStore();
        store.Documents.Add("""{ "baseFields": { "phone": { "label": { "en": "Mobile" } } } }""");
        store.ActiveVersion = 1;

        var applied = await Service(store).ApplyAsync(
            "customer",
            1,
            Patch("""[{ "op": "add", "path": "/baseFields/phone/hidden", "value": true }]"""),
            Ct);

        Assert.True(applied.IsSuccess, applied.Error?.Message);
        var phone = JsonNode.Parse(Assert.Single(store.Written))!["baseFields"]!["phone"]!;
        Assert.Equal("Mobile", phone["label"]?["en"]?.GetValue<string>());
        Assert.True(phone["hidden"]?.GetValue<bool>());
    }

    [Fact]
    public async Task Two_first_writers_cannot_both_apply_from_the_base_definition()
    {
        var store = new FakeOverlayStore();
        store.Documents.Add(StringField);
        store.ActiveVersion = 1;

        var result = await Service(store).ApplyAsync(
            "customer",
            0,
            Patch("""[{ "op": "replace", "path": "/label", "value": { "en": "Client" } }]"""),
            TestContext.Current.CancellationToken);

        Assert.Equal("metadata.overlay_stale", result.Error?.Code);
    }

    [Fact]
    public async Task A_rollback_to_a_version_that_was_never_written_is_not_found()
    {
        var store = new FakeOverlayStore();
        store.Documents.Add(StringField);
        store.ActiveVersion = 1;

        var result = await Service(store).RollbackAsync("customer", 1, 9, TestContext.Current.CancellationToken);

        Assert.Equal("metadata.version_not_found", result.Error?.Code);
    }

    [Fact]
    public async Task A_rollback_activates_the_named_version()
    {
        var store = new FakeOverlayStore();
        store.Documents.Add(StringField);
        store.Documents.Add(NumberField);
        store.ActiveVersion = 2;

        var result = await Service(store).RollbackAsync("customer", 2, 1, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(1, store.ActiveVersion);
        Assert.Equal(2, store.Documents.Count);
    }

    [Fact]
    public async Task Removing_an_option_asks_the_records_only_about_the_removed_values_and_refuses_a_held_one()
    {
        var store = new FakeOverlayStore();
        var records = new FakeRecordStore();
        var service = Service(store, records: records);
        await service.ApplyAsync("x_contract", 0, Patch(AddColour), Ct);

        // Adding and relabelling take nothing away, so the records are not asked.
        var widened = await service.ApplyAsync("x_contract", 1, Patch(SetColours("red:Crimson", "green:Green", "blue:Blue")), Ct);

        Assert.True(widened.IsSuccess, widened.Error?.Message);
        Assert.Empty(records.Asked);

        records.Held.Add("red");
        var refused = await service.ApplyAsync("x_contract", 2, Patch(SetColours("green:Green")), Ct);

        Assert.Equal("metadata.option_in_use", refused.Error?.Code);
        Assert.Equal("name=x_colour option=red", Facts(refused.Error));
        Assert.Equal("x_contract.x_colour: blue,red", Assert.Single(records.Asked));
        Assert.Equal(2, store.Documents.Count);

        // The same answer before anything is applied.
        var preview = await service.PreviewAsync("x_contract", 2, Patch(SetColours("green:Green")), Ct);
        Assert.Equal("metadata.option_in_use", preview.Error?.Code);

        var unused = await service.ApplyAsync("x_contract", 2, Patch(SetColours("red:Red", "green:Green")), Ct);
        Assert.True(unused.IsSuccess, unused.Error?.Message);
    }

    [Fact]
    public async Task A_name_that_comes_back_or_a_rollback_may_not_drop_an_option_records_hold()
    {
        var store = new FakeOverlayStore();
        var records = new FakeRecordStore();
        var service = Service(store, records: records);
        await service.ApplyAsync("x_contract", 0, Patch(AddColour), Ct);
        await service.ApplyAsync("x_contract", 1, Patch(SetColours("red:Red", "green:Green", "blue:Blue")), Ct);
        records.Held.Add("blue");

        var rollback = await service.RollbackAsync("x_contract", 2, 1, Ct);

        Assert.Equal("metadata.option_in_use", rollback.Error?.Code);
        Assert.Equal("name=x_colour option=blue", Facts(rollback.Error));
        Assert.Equal(2, store.ActiveVersion);

        // Version 0 has no such field: its stored values wait under the name, so nothing is taken from them yet.
        var toBase = await service.RollbackAsync("x_contract", 2, 0, Ct);
        Assert.True(toBase.IsSuccess, toBase.Error?.Message);

        var returned = await service.ApplyAsync("x_contract", 0, Patch(AddColour), Ct);
        Assert.Equal("metadata.option_in_use", returned.Error?.Code);
        Assert.Equal("name=x_colour option=blue", Facts(returned.Error));
    }

    /// <summary>The refused field as the Studio reads it, a missing fact left out.</summary>
    private static string Facts(Error? error) =>
        string.Join(' ', Assert.IsType<Dictionary<string, object?>>(error?.Extensions?["refusedField"]).Select(fact => $"{fact.Key}={fact.Value}"));

    private const string AddColour =
        """[{ "op": "add", "path": "/customFields/-", "value": { "name": "x_colour", "type": "enum", "label": { "en": "Colour" }, "options": [{ "value": "red", "label": { "en": "Red" } }, { "value": "green", "label": { "en": "Green" } }] } }]""";

    private static string SetColours(params string[] options) =>
        JsonSerializer.Serialize(new object[]
        {
            new
            {
                op = "add",
                path = "/customFields/0/options",
                value = options.Select(option => option.Split(':'))
                    .Select(parts => new { value = parts[0], label = new { en = parts[1] } }),
            },
        });

    private static OverlayChangeService Service(
        FakeOverlayStore store,
        MetadataLimits? limits = null,
        FakeRecordStore? records = null) =>
        new(
            store,
            new MetadataValidator(),
            new TenantContext { Current = TenantId.New(), UserId = Guid.CreateVersion7() },
            new SystemClock(),
            Options.Create(limits ?? new MetadataLimits()),
            records ?? new FakeRecordStore(),
            []);

    private static JsonPatch Patch(string json) => JsonSerializer.Deserialize<JsonPatch>(json)!;

    /// <summary>The store the pipeline talks to, in memory: documents oldest first, and the version that is active.</summary>
    private sealed class FakeOverlayStore : IOverlayStore
    {
        public List<string> Documents { get; } = [];

        public List<string> Written { get; } = [];

        public List<string> Custom { get; } = [];

        public int ActiveVersion { get; set; }

        public Task<OverlaySnapshot> ReadAsync(string entity, CancellationToken cancellationToken) =>
            Task.FromResult(Snapshot());

        public Task<OverlaySnapshot> LockAsync(string entity, CancellationToken cancellationToken) =>
            Task.FromResult(Snapshot());

        public Task<ApplyOutcome> AppendAsync(
            string entity,
            string document,
            DateTimeOffset now,
            Guid? userId,
            CancellationToken cancellationToken)
        {
            Documents.Add(document);
            Written.Add(document);
            ActiveVersion = Documents.Count;
            return Task.FromResult(new ApplyOutcome(false, ActiveVersion));
        }

        public Task<ApplyOutcome> ActivateAsync(string entity, int version, DateTimeOffset now, CancellationToken cancellationToken)
        {
            ActiveVersion = version;
            return Task.FromResult(new ApplyOutcome(false, version));
        }

        public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task RollbackAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> DocumentsAsync(string entity, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>([.. Documents]);

        public Task<OverlayVersions> VersionsAsync(string entity, CancellationToken cancellationToken) =>
            Task.FromResult(new OverlayVersions(
                ActiveVersion,
                [.. Documents.Select((_, index) => new OverlayVersionRow(
                    index + 1,
                    0,
                    DateTimeOffset.UnixEpoch,
                    null,
                    index + 1 == ActiveVersion))]));

        public Task<IReadOnlyList<string>> ActiveCustomEntitiesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>([.. Custom]);

        private OverlaySnapshot Snapshot() =>
            Documents.Count == 0
                ? OverlaySnapshot.None
                : new OverlaySnapshot(true, ActiveVersion, ActiveVersion == 0 ? "{}" : Documents[ActiveVersion - 1]);
    }
}

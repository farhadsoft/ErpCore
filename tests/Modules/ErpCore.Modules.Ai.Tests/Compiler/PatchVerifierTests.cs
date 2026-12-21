using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Ai.Application;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ai.Tests.Compiler;

/// <summary>
/// Criterion 3a (owner's note): the Ai module enforces <c>metadata.definitions.manage</c> itself before it
/// calls <see cref="IOverlayPreviewer"/>, which checks no permission. A caller without it never reaches the previewer.
/// </summary>
public sealed class PatchVerifierTests
{
    private static readonly TenantId Company = new(Guid.Parse("0193b6a8-0000-7000-8000-00000000c0de"));
    private static readonly Guid User = Guid.Parse("0193b6a8-0000-7000-8000-0000000000a1");
    private static readonly JsonArray Patch = [new JsonObject { ["op"] = "add", ["path"] = "/label", ["value"] = new JsonObject { ["en"] = "Part" } }];

    public static TheoryData<string, TenantAccess, bool, bool> Denied => new()
    {
        { "read only", new TenantAccess(true, [MetadataPermissions.DefinitionsRead, MetadataPermissions.RecordsWrite]), true, true },
        { "inactive membership with manage", new TenantAccess(false, [MetadataPermissions.DefinitionsManage]), true, true },
        { "inactive admin", new TenantAccess(false, [TenantAccess.AllPermissions]), true, true },
        { "no membership", TenantAccess.None, true, true },
        { "no user", new TenantAccess(true, [MetadataPermissions.DefinitionsManage]), false, true },
        { "no company", new TenantAccess(true, [MetadataPermissions.DefinitionsManage]), true, false },
    };

    [Theory]
    [MemberData(nameof(Denied))]
    public async Task A_caller_without_manage_is_refused_and_the_previewer_is_never_called(
        string because,
        TenantAccess access,
        bool withUser,
        bool withCompany)
    {
        var previewer = new CountingPreviewer(Result.Success(Preview()));
        var verifier = new PatchVerifier(new StubAccess(access), Tenant(withUser, withCompany), previewer);

        var result = await verifier.VerifyAsync("product", 4, Patch, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure, because);
        Assert.Equal("ai.forbidden", result.Error!.Code);
        Assert.Equal(0, previewer.Calls);
    }

    [Theory]
    [InlineData(MetadataPermissions.DefinitionsManage)]
    [InlineData(TenantAccess.AllPermissions)]
    public async Task A_manager_gets_exactly_one_preview_and_its_result_unchanged(string permission)
    {
        var expected = Result.Success(Preview());
        var previewer = new CountingPreviewer(expected);
        var verifier = new PatchVerifier(new StubAccess(new TenantAccess(true, [permission])), Tenant(true, true), previewer);

        var result = await verifier.VerifyAsync("product", 4, Patch, TestContext.Current.CancellationToken);

        Assert.Equal(1, previewer.Calls);
        Assert.Same(expected.Value, result.Value);
        Assert.Equal(("product", 4), (previewer.Entity, previewer.BaseVersion));
        Assert.Same(Patch, previewer.Patch);
    }

    [Fact]
    public async Task A_managers_preview_error_comes_back_unchanged()
    {
        var stale = new Error("metadata.overlay_stale", "The overlay changed.");
        var previewer = new CountingPreviewer(Result.Failure<OverlayPreviewResult>(stale));
        var verifier = new PatchVerifier(
            new StubAccess(new TenantAccess(true, [MetadataPermissions.DefinitionsManage])), Tenant(true, true), previewer);

        var result = await verifier.VerifyAsync("product", 3, Patch, TestContext.Current.CancellationToken);

        Assert.Equal(1, previewer.Calls);
        Assert.Same(stale, result.Error);
    }

    private static TenantContext Tenant(bool withUser, bool withCompany) =>
        new() { UserId = withUser ? User : null, Current = withCompany ? Company : null };

    private static OverlayPreviewResult Preview() => new(new JsonObject { ["name"] = "product" }, new JsonArray());

    /// <summary>Answers the same access for the one user and company of the test; anyone else has none.</summary>
    private sealed class StubAccess(TenantAccess access) : ITenantAccessResolver
    {
        public ValueTask<TenantAccess> GetAsync(Guid userId, TenantId tenantId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(userId == User && tenantId == Company ? access : TenantAccess.None);
    }

    private sealed class CountingPreviewer(Result<OverlayPreviewResult> answer) : IOverlayPreviewer
    {
        public int Calls { get; private set; }

        public string? Entity { get; private set; }

        public int BaseVersion { get; private set; }

        public JsonNode? Patch { get; private set; }

        public Task<Result<OverlayPreviewResult>> PreviewAsync(string entity, int baseVersion, JsonNode patch, CancellationToken cancellationToken)
        {
            Calls++;
            (Entity, BaseVersion, Patch) = (entity, baseVersion, patch);
            return Task.FromResult(answer);
        }
    }
}

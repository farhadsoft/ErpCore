using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Sales.Application;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Sales.Endpoints;

/// <summary>
/// The company's VAT status (GH #89): every member reads whether the company is a payer today; only a holder of
/// <c>identity.company.manage</c> (the Admin role) reads the history and records a change. Rows are never edited or deleted.
/// </summary>
internal static class VatStatusEndpoints
{
    /// <summary>"From the beginning": no document of a company is dated before it.</summary>
    private static readonly DateOnly Earliest = new(2000, 1, 1);

    private const string CompanyWide = "the VAT status belongs to the company as a whole";

    public static RouteGroupBuilder MapVatStatus(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapGet("/vat-status", async (IVatStatusService statuses, CancellationToken cancellationToken) =>
                await statuses.GetTodayAsync(cancellationToken) is { } status
                    ? Results.Ok(new
                    {
                        today = Text(status.Today),
                        isVatPayer = status.IsVatPayer,
                        since = status.Since is { } since ? Text(since) : null,
                        nextChange = status.NextFrom is { } next ? new { effectiveFrom = Text(next), isVatPayer = !status.IsVatPayer } : null,
                    })
                    : SalesProblems.Failure(new Error("sales.tenant_required", "Sales documents live inside a company.")))
            .RequireAuthorization()
            .ScopeNotLocationData(CompanyWide)
            .WithSummary("Reads whether the company is a VAT payer today")
            .WithDescription("`since` is the effective date of the record in force (null: nothing is recorded and the company counts as a payer). `nextChange` is the first later day on which the status differs, or null.");

        group.MapGet("/vat-statuses", async (IVatStatusService statuses, CancellationToken cancellationToken) =>
                Results.Ok((await statuses.ListAsync(cancellationToken)).Select(Response)))
            .RequirePermission(IdentityPermissions.CompanyManage)
            .ScopeNotLocationData(CompanyWide)
            .WithSummary("Reads the history of the company's VAT status")
            .WithDescription("The latest effective date first. `replaced` marks a record that a later one with the same date overrides.");

        group.MapPost("/vat-statuses", async (VatStatusBody body, IVatStatusService statuses, CancellationToken cancellationToken) =>
            {
                if (SalesWire.Date(body.EffectiveFrom, "effective date", "/effectiveFrom", out var effectiveFrom) is { } invalid)
                {
                    return SalesProblems.Failure(invalid);
                }

                if (effectiveFrom < Earliest)
                {
                    return SalesProblems.Failure(SalesWire.Fail("A VAT status starts on 2000-01-01 or later.", "/effectiveFrom"));
                }

                if (body.IsVatPayer is not { } isVatPayer)
                {
                    return SalesProblems.Failure(SalesWire.Fail("Say whether the company is a VAT payer.", "/isVatPayer"));
                }

                var result = await statuses.RecordAsync(effectiveFrom, isVatPayer, cancellationToken);
                return result.IsSuccess ? Recorded(result.Value) : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(IdentityPermissions.CompanyManage)
            .ScopeNotLocationData(CompanyWide)
            .Idempotent<VatStatusEntry>("sales", Recorded)
            .WithSummary("Records the company's VAT status from a date")
            .WithDescription("Adds a record and changes no document. Waits for postings in progress. An `Idempotency-Key` header makes it repeatable: a repeat replays the first answer with Idempotent-Replay: true for 24 hours.");

        return group;
    }

    private static IResult Recorded(VatStatusEntry entry) => Results.Created("/api/sales/vat-statuses", Response(entry));

    private static object Response(VatStatusEntry entry) => new
    {
        id = entry.Id,
        effectiveFrom = Text(entry.EffectiveFrom),
        isVatPayer = entry.IsVatPayer,
        recordedAt = entry.RecordedAt,
        recordedBy = entry.RecordedBy,
        replaced = entry.Replaced,
    };

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>Both fields are required; a date in the past or the future is allowed.</summary>
internal sealed record VatStatusBody(string? EffectiveFrom, bool? IsVatPayer);

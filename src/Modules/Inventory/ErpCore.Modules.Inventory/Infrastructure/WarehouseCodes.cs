using System.Data.Common;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Numbering.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// The codes warehouses get when nobody types one (GH #771): the company's format, its built-in default <c>A-001</c> and the
/// two queries over this module's own codes that Numbering asks for. The year in a code is the one of the company's date.
/// </summary>
internal sealed class WarehouseCodes(
    InventoryDbContext db,
    ICodeSeriesService codes,
    ITenantProfileQuery profiles,
    IClock clock) : IWarehouseCodes
{
    private const string Series = "WAREHOUSE";

    private static readonly SeriesFormat Default = new("A-", 3, YearPart: false, StartValue: 1, Enabled: true, Version: 0);

    public Task<Result<SeriesFormat>> GetAsync(CancellationToken cancellationToken) =>
        codes.GetFormatAsync(Series, Default, cancellationToken);

    public async Task<Result<SeriesFormat>> SetAsync(SeriesFormatInput input, CancellationToken cancellationToken)
    {
        var format = input.ToFormat();
        return format.IsSuccess
            ? await codes.SetFormatAsync(Series, format.Value, format.Value.Version, cancellationToken)
            : format;
    }

    public async Task<Result<string>> PreviewAsync(CancellationToken cancellationToken) =>
        await codes.PreviewAsync(
            Series,
            Default,
            await profiles.TodayAsync(clock, cancellationToken),
            HighestTypedAsync,
            IsTakenAsync,
            cancellationToken);

    public Task<Result<string>> AssignAsync(DateOnly day, DbTransaction transaction, CancellationToken cancellationToken) =>
        codes.AssignAsync(Series, Default, day, HighestTypedAsync, IsTakenAsync, transaction, cancellationToken);

    // The stem is compared as text and never becomes a pattern, so a prefix such as A_ matches only itself.
    private Task<long> HighestTypedAsync(string stem, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<long>($$"""
            SELECT COALESCE(max(substr(code, length({{stem}}) + 1)::bigint), 0) AS "Value"
            FROM inventory.warehouses
            WHERE left(code, length({{stem}})) = {{stem}} AND substr(code, length({{stem}}) + 1) ~ '^[0-9]{1,9}$'
            """).SingleAsync(cancellationToken);

    private Task<bool> IsTakenAsync(string code, CancellationToken cancellationToken) =>
        db.Warehouses.AnyAsync(warehouse => warehouse.Code == code, cancellationToken);
}

using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>The catalog use cases over <see cref="CatalogDbContext"/>; see <see cref="ICatalogService"/>.</summary>
internal sealed class CatalogService(
    CatalogDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    ICostAccess cost,
    ITenantAccessResolver access,
    TenantContext caller)
    : ICatalogService
{
    private const string BarcodeUniqueIndex = "ux_product_barcodes_tenant_code";

    private const string PriceItemIndex = "ux_price_list_items_list_product_date";

    private static readonly Error NotFound = new("catalog.not_found", "No product or price list has that id.");

    private static readonly Error PriceNotFound = new("catalog.price_not_found", "No price of that product is valid on that date.");

    public async Task<Result> SetDeletionMarkAsync(Guid productId, bool marked, CancellationToken cancellationToken)
    {
        var product = await db.Products.FirstOrDefaultAsync(entity => entity.Id == new ProductId(productId), cancellationToken);
        if (product is null)
        {
            return Result.Failure(NotFound);
        }

        if (!product.SetDeletionMark(marked, clock.UtcNow, tenant.UserId))
        {
            return Result.Success();
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(new Error(
                "catalog.write_contended",
                "Another change to this product happened at the same time; try again."));
        }
    }

    public async Task<Result<BarcodeView>> AddBarcodeAsync(
        Guid productId,
        BarcodeInput input,
        CancellationToken cancellationToken)
    {
        var product = await db.Products.FirstOrDefaultAsync(entity => entity.Id == new ProductId(productId), cancellationToken);
        if (product is null)
        {
            return Result.Failure<BarcodeView>(NotFound);
        }

        var code = input.Code?.Trim() ?? string.Empty;
        var kind = input.Kind?.Trim() ?? string.Empty;
        if (!BarcodeKinds.Contains(kind))
        {
            return Result.Failure<BarcodeView>(Field("catalog.barcode_invalid", $"'{kind}' is not a barcode kind.", "/kind"));
        }

        if (!Barcodes.IsValid(kind, code))
        {
            return Result.Failure<BarcodeView>(Field(
                "catalog.barcode_invalid",
                $"'{code}' is not a valid {kind}: its check digit is wrong.",
                "/code"));
        }

        var barcode = ProductBarcode.Create(product.TenantId, product.Id, code, kind);
        db.Barcodes.Add(barcode);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (UniqueViolation(exception, BarcodeUniqueIndex))
        {
            db.ChangeTracker.Clear();
            return Result.Failure<BarcodeView>(await BarcodeTakenAsync(product.Id, code, cancellationToken));
        }

        return Result.Success(new BarcodeView(barcode.Id.Value, barcode.ProductId.Value, barcode.Code, barcode.Kind));
    }

    /// <summary>The refusal of a barcode that is stored already; it names the product that holds it (decision 174) to who may read it.</summary>
    private async Task<Error> BarcodeTakenAsync(ProductId asked, string code, CancellationToken cancellationToken)
    {
        var holder = await (
                from barcode in db.Barcodes.AsNoTracking()
                join product in db.Products.AsNoTracking() on barcode.ProductId equals product.Id
                where barcode.Code == code
                select new { product.Id, product.Code, product.Name })
            .FirstOrDefaultAsync(cancellationToken);

        // The barcode may have been removed since the save was refused: then nobody is named.
        var message = holder?.Id == asked
            ? $"This product already has the barcode {code}. There is nothing to add."
            : holder is not null
                && await AuthorizationSetup.HasPermissionAsync(access, caller, CatalogPermissions.Read, cancellationToken)
                ? $"The barcode {code} is already on {holder.Code} {holder.Name}. Remove it from that product, or use another barcode."
                : $"Another product already carries the barcode {code}. Use another barcode.";
        return new Error("catalog.barcode_taken", message, new Dictionary<string, IReadOnlyList<string>> { ["/code"] = [message] });
    }

    public async Task<Result> DeleteBarcodeAsync(Guid productId, Guid barcodeId, CancellationToken cancellationToken)
    {
        var barcode = await db.Barcodes.FirstOrDefaultAsync(
            entity => entity.Id == new ProductBarcodeId(barcodeId) && entity.ProductId == new ProductId(productId),
            cancellationToken);
        if (barcode is null)
        {
            return Result.Failure(new Error("catalog.not_found", "No barcode of that product has that id."));
        }

        db.Barcodes.Remove(barcode);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<BarcodeView>>> FindBarcodeAsync(string? code, CancellationToken cancellationToken)
    {
        var wanted = code?.Trim() ?? string.Empty;
        if (wanted.Length == 0)
        {
            return Result.Failure<IReadOnlyList<BarcodeView>>(new Error("catalog.barcode_required", "Name the barcode to find (code)."));
        }

        if (!Barcodes.CanBeStored(wanted))
        {
            return Result.Success<IReadOnlyList<BarcodeView>>([]);
        }

        var found = await db.Barcodes
            .AsNoTracking()
            .Where(barcode => barcode.Code == wanted)
            .Select(barcode => new BarcodeView(barcode.Id.Value, barcode.ProductId.Value, barcode.Code, barcode.Kind))
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<BarcodeView>>(found);
    }

    public async Task<Result<IReadOnlyList<PriceListView>>> ListPriceListsAsync(CancellationToken cancellationToken)
    {
        var lists = await (await VisibleListsAsync(cancellationToken))
            .AsNoTracking()
            .OrderByDescending(list => list.IsDefault)
            .ThenBy(list => EF.Functions.Collate(list.Name, "C"))
            .Select(list => new PriceListView(list.Id.Value, list.Name, list.IsDefault, list.Currency, list.StandardKind))
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<PriceListView>>(lists);
    }

    public async Task<Result<PriceListView>> CreatePriceListAsync(
        PriceListInput input,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<PriceListView>(new Error("catalog.tenant_required", "A price list is created inside a company."));
        }

        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (profile is null)
        {
            return Result.Failure<PriceListView>(new Error("catalog.tenant_required", "The company profile is missing."));
        }

        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > 100)
        {
            return Result.Failure<PriceListView>(Field("catalog.price_list_invalid", "A price list name is 1 to 100 characters.", "/name"));
        }

        // PostgreSQL text cannot hold U+0000, and no control character belongs in a name.
        if (name.Any(char.IsControl))
        {
            return Result.Failure<PriceListView>(Field(
                "catalog.price_list_name_characters",
                "The price list name holds a character that cannot be saved. Delete the name and type it again.",
                "/name"));
        }

        // A price file names its columns by the price list, so a name that could mean another column makes the file unreadable.
        if (PriceFileReader.IsOwnColumn(name))
        {
            return Result.Failure<PriceListView>(Field(
                "catalog.price_list_name_reserved",
                $"A price list cannot be named {PriceFileReader.CodeColumn} or {PriceFileReader.NameColumn}: a price file has columns of these names.",
                "/name"));
        }

        var now = clock.UtcNow;

        // The price lock first, so two requests cannot both find the name free. Every list counts, the cost list too.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await PriceLock.TakeAsync(db, tenantId, cancellationToken);
        var names = await db.PriceLists.AsNoTracking().Select(existing => existing.Name).ToListAsync(cancellationToken);
        if (names.Any(existing => PriceFileReader.SameColumn(existing, name)))
        {
            return Result.Failure<PriceListView>(Field("catalog.price_list_name_taken", "Another price list already has this name.", "/name"));
        }

        if (input.IsDefault)
        {
            await ClearDefaultAsync(now, cancellationToken);
        }

        var list = PriceList.Create(tenantId, name, input.IsDefault, profile.BaseCurrency.Code, now);
        db.PriceLists.Add(list);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result.Success(new PriceListView(list.Id.Value, list.Name, list.IsDefault, list.Currency, list.StandardKind));
    }

    public async Task<Result<PriceItemView>> UpsertPriceItemAsync(
        Guid priceListId,
        PriceItemInput input,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<PriceItemView>(new Error("catalog.tenant_required", "A price is set inside a company."));
        }

        // The cost right and the company's time zone are read before the transaction: they open other connections, and the price lock must
        // not be held while they wait for one.
        var visible = await VisibleListsAsync(cancellationToken);
        var zone = (await profiles.GetCurrentAsync(cancellationToken))?.TimeZone ?? CompanyTime.Utc;

        // The company's price lock first: a post of a price document and a single price take it in turn, so the date rule below reads the
        // setting as it stands after any switch that was ahead of this request (GH #775).
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await PriceLock.TakeAsync(db, tenantId, cancellationToken);

        if (!await visible.AnyAsync(list => list.Id == new PriceListId(priceListId), cancellationToken))
        {
            return Result.Failure<PriceItemView>(NotFound);
        }

        if (!await db.Products.AnyAsync(product => product.Id == new ProductId(input.ProductId), cancellationToken))
        {
            return Result.Failure<PriceItemView>(Field("catalog.product_not_found", "No product has that id.", "/productId"));
        }

        if (!PriceValue.TryParse(input.UnitPrice, out var unitPrice))
        {
            return Result.Failure<PriceItemView>(Field(
                "catalog.price_invalid",
                "'unitPrice' is a decimal string from 0 to 99999999999999.9999 with at most 4 decimals.",
                "/unitPrice"));
        }

        // The company's day, read once after the wait for the lock, for the rule and for a price sent without a date (decision 223).
        var today = CompanyTime.Today(clock.UtcNow, zone);
        if (input.ValidFrom is { } requested && requested < today)
        {
            var allowed = (await db.PriceSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken))?.AllowPastDates ?? false;
            if (!allowed)
            {
                return Result.Failure<PriceItemView>(Field(
                    "catalog.price_date_past",
                    "A price cannot start before today unless the company allows past dates.",
                    "/validFrom"));
            }
        }

        var validFrom = input.ValidFrom ?? today;
        var list = new PriceListId(priceListId);
        var product = new ProductId(input.ProductId);
        var item = await db.PriceListItems.FirstOrDefaultAsync(
            entity => entity.PriceListId == list && entity.ProductId == product && entity.ValidFrom == validFrom,
            cancellationToken);

        // A price a posted document has set is not replaced from the card (decision 173): that document is unposted first.
        if (item?.SourceDocumentId is { } source)
        {
            return Result.Failure<PriceItemView>(await AlreadySetAsync(item, source, unitPrice, cancellationToken));
        }

        if (item is null)
        {
            item = PriceListItem.Create(tenantId, list, product, unitPrice, validFrom);
            db.PriceListItems.Add(item);
        }
        else
        {
            item.SetPrice(unitPrice);
        }

        // The row above is overwritten by the next price of the same day; the history keeps each one (decision 172).
        db.ProductCardPrices.Add(ProductCardPrice.Create(item, clock.UtcNow, tenant.UserId));

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (UniqueViolation(exception, PriceItemIndex))
        {
            // Another request set the first price for this product and date after this one looked for it.
            db.ChangeTracker.Clear();
            return Result.Failure<PriceItemView>(new Error(
                "catalog.write_contended",
                "Another price for this product and date was saved at the same time; try again."));
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success(View(item));
    }

    private async Task<Error> AlreadySetAsync(PriceListItem item, PriceSettingDocumentId source, decimal unitPrice, CancellationToken cancellationToken)
    {
        var product = await db.Products.AsNoTracking().FirstAsync(entity => entity.Id == item.ProductId, cancellationToken);
        var listName = await db.PriceLists.Where(entity => entity.Id == item.PriceListId).Select(entity => entity.Name).FirstAsync(cancellationToken);
        var number = await db.PriceSettingDocuments.Where(entity => entity.Id == source).Select(entity => entity.Number).FirstOrDefaultAsync(cancellationToken);
        return PriceFaults.Refusal(
        [
            PriceFaults.AlreadySet(
                new PriceFaultProduct(product.Id.Value, product.Code, product.Name),
                item.PriceListId.Value,
                listName,
                item.ValidFrom,
                PriceValue.Format(unitPrice),
                PriceValue.Format(item.UnitPrice),
                source.Value,
                number,
                "/unitPrice",
                "document"),
        ]);
    }

    public async Task<Result<PriceItemView>> PriceAsync(
        Guid priceListId,
        Guid productId,
        DateOnly on,
        CancellationToken cancellationToken)
    {
        var list = new PriceListId(priceListId);
        var product = new ProductId(productId);
        var visible = await VisibleListsAsync(cancellationToken);
        var item = await db.PriceListItems
            .AsNoTracking()
            .Where(entity => visible.Any(own => own.Id == entity.PriceListId))
            .Where(entity => entity.PriceListId == list && entity.ProductId == product && entity.ValidFrom <= on)
            .OrderByDescending(entity => entity.ValidFrom)
            .FirstOrDefaultAsync(cancellationToken);

        return item is null
            ? Result.Failure<PriceItemView>(PriceNotFound)
            : Result.Success(View(item));
    }

    /// <summary>The company's lists this caller may know about: without the cost permission the cost list does not exist.</summary>
    private async Task<IQueryable<PriceList>> VisibleListsAsync(CancellationToken cancellationToken) =>
        await cost.CanReadAsync(cancellationToken) ? db.PriceLists : db.PriceLists.WithoutCost();

    private async Task ClearDefaultAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var current = await db.PriceLists.FirstOrDefaultAsync(list => list.IsDefault, cancellationToken);
        current?.SetDefault(false, now);
    }

    private static PriceItemView View(PriceListItem item) =>
        new(
            item.Id.Value,
            item.PriceListId.Value,
            item.ProductId.Value,
            item.UnitPrice.ToString("0.####", CultureInfo.InvariantCulture),
            item.ValidFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    private static Error Field(string code, string message, string field) =>
        new(code, message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });

    private static bool UniqueViolation(DbUpdateException exception, string index) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: var constraint,
        } && string.Equals(constraint, index, StringComparison.Ordinal);
}

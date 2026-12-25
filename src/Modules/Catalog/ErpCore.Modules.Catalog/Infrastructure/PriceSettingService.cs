using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Numbering.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// The draft side of the price-setting document and the back-dating switch (GH #775, PR B1). A draft change, a delete and a post take
/// the header row first (<c>SELECT ... FOR UPDATE</c>) and look at the status again after the lock, so an edit racing a post is either
/// fully before it or refused with 409. A caller without the cost permission never sees the cost list: it is not in the lists, the
/// cells or the journal, and a save of that caller leaves its stored cells as they were.
/// </summary>
internal sealed class PriceSettingService(
    CatalogDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    ICostAccess cost,
    INumberSeriesService numbers,
    IEnumerable<IPriceDocumentDependants> dependants) : IPriceSettingService
{
    /// <summary>The most price lists and products a document holds; a fill answers with the same limits (<see cref="PriceFillService"/>).</summary>
    internal const int MaxLists = 20;

    internal const int MaxLines = 5_000;

    private const int MaxCells = 20_000;

    private static readonly Error NotFound = new("catalog.price_setting.not_found", "No price document has that id.");

    private static readonly Error NotDraft = new("catalog.price_setting.not_draft", "Only a draft can be changed or deleted.");

    private static readonly Error NotPosted = new("catalog.price_setting.not_posted", "Only a posted document can be unposted.");

    private static readonly Error CostForbidden = new(
        "catalog.price_setting.cost_forbidden",
        "A document with a cost list is posted or unposted only by someone who may read costs.");

    private static readonly Error Contended = new(
        "catalog.write_contended",
        "This document was changed at the same time; open it again.");

    public async Task<Result<IReadOnlyList<PriceSettingRow>>> ListAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var documents = db.PriceSettingDocuments.AsNoTracking().AsQueryable();
        if (from is { } start)
        {
            documents = documents.Where(document => document.DocumentDate >= start);
        }

        if (to is { } end)
        {
            documents = documents.Where(document => document.DocumentDate <= end);
        }

        var hiddenIds = (await HiddenListIdsAsync(cancellationToken)).Select(id => new PriceListId(id)).ToList();
        var rows = await documents
            .OrderByDescending(document => document.DocumentDate)
            .ThenByDescending(document => document.CreatedAt)
            .Select(document => new PriceSettingRow(
                document.Id.Value,
                document.Number,
                document.DocumentDate,
                document.Status,
                document.Comment,
                document.CreatedBy,
                db.PriceSettingLists.Count(list => list.DocumentId == document.Id && !hiddenIds.Contains(list.PriceListId)),
                db.PriceSettingLines.Count(line => line.DocumentId == document.Id)))
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<PriceSettingRow>>(rows);
    }

    public async Task<Result<PriceSettingView>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var document = await db.PriceSettingDocuments.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == new PriceSettingDocumentId(id), cancellationToken);
        return document is null
            ? Result.Failure<PriceSettingView>(NotFound)
            : Result.Success(await ViewAsync(document, cancellationToken));
    }

    public async Task<Result<PriceSettingView>> CreateAsync(PriceSettingInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<PriceSettingView>(new Error("catalog.tenant_required", "A price document is created inside a company."));
        }

        var date = input.DocumentDate ?? await profiles.TodayAsync(clock, cancellationToken);
        var document = PriceSettingDocument.CreateDraft(
            tenantId,
            date,
            (input.Comment ?? string.Empty).Trim(),
            input.ZeroPricesOff ?? true,
            clock.UtcNow,
            tenant.UserId);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.PriceSettingDocuments.Add(document);
        var applied = await ApplyAsync(tenantId, document, input, cancellationToken);
        if (applied is not null)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<PriceSettingView>(applied);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await GetAsync(document.Id.Value, cancellationToken);
    }

    public async Task<Result<PriceSettingView>> UpdateAsync(Guid id, PriceSettingInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<PriceSettingView>(new Error("catalog.tenant_required", "A price document is changed inside a company."));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var document = await LockedAsync(id, cancellationToken);
        if (document is null)
        {
            return Result.Failure<PriceSettingView>(NotFound);
        }

        if (document.Status != PriceSettingStatus.Draft)
        {
            return Result.Failure<PriceSettingView>(NotDraft);
        }

        if (input.Version is not { } version || version != document.Version)
        {
            return Result.Failure<PriceSettingView>(Contended);
        }

        document.ChangeDraft(
            input.DocumentDate ?? document.DocumentDate,
            (input.Comment ?? string.Empty).Trim(),
            input.ZeroPricesOff ?? document.ZeroPricesOff,
            clock.UtcNow);
        var applied = await ApplyAsync(tenantId, document, input, cancellationToken);
        if (applied is not null)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<PriceSettingView>(applied);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<PriceSettingView>(Contended);
        }

        await transaction.CommitAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var document = await LockedAsync(id, cancellationToken);
        if (document is null)
        {
            return Result.Failure(NotFound);
        }

        if (document.Status != PriceSettingStatus.Draft)
        {
            return Result.Failure(NotDraft);
        }

        // Cells, then lines, then lists, then the header: the guards of the child tables fail closed once the header is gone.
        var lines = await db.PriceSettingLines.Where(line => line.DocumentId == document.Id).ToListAsync(cancellationToken);
        var lineIds = lines.Select(line => line.Id).ToList();
        db.PriceSettingCells.RemoveRange(await db.PriceSettingCells.Where(cell => lineIds.Contains(cell.LineId)).ToListAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        db.PriceSettingLines.RemoveRange(lines);
        await db.SaveChangesAsync(cancellationToken);
        db.PriceSettingLists.RemoveRange(await db.PriceSettingLists.Where(list => list.DocumentId == document.Id).ToListAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        db.PriceSettingDocuments.Remove(document);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<PriceSettingView>> PostAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<PriceSettingView>(new Error("catalog.tenant_required", "A price document is posted inside a company."));
        }

        // What opens another connection is read before the transaction; the price lock is never held while a request waits for one.
        var hidden = await HiddenListIdsAsync(cancellationToken);
        var profile = await profiles.GetCurrentAsync(cancellationToken);

        // The company's price lock first, then the header row; after both the status is read again, so two posts of one draft are one
        // post and one 409, and the setting below is read as it stands after any switch that was ahead of this request.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await PriceLock.TakeAsync(db, tenantId, cancellationToken);
        var document = await LockedAsync(id, cancellationToken);
        if (document is null)
        {
            return Result.Failure<PriceSettingView>(NotFound);
        }

        if (document.Status != PriceSettingStatus.Draft)
        {
            return Result.Failure<PriceSettingView>(NotDraft);
        }

        // Compared under the row lock: a draft changed elsewhere since the caller read it is not posted unseen (decision 122).
        if (version is { } seen && seen != document.Version)
        {
            return Result.Failure<PriceSettingView>(Contended);
        }

        // One reading of the clock, after the waits, for the date rule, the number's year and the posting time: a post that queued
        // across midnight belongs to the new day in all three.
        var now = clock.UtcNow;
        var utc = now.UtcDateTime;
        var utcToday = new DateOnly(utc.Year, utc.Month, utc.Day);
        var lists = await db.PriceSettingLists.Where(list => list.DocumentId == document.Id).OrderBy(list => list.Position).ToListAsync(cancellationToken);
        var lines = await db.PriceSettingLines.Where(line => line.DocumentId == document.Id).OrderBy(line => line.RowNo).ToListAsync(cancellationToken);
        var lineIds = lines.Select(line => line.Id).ToList();
        var cells = await db.PriceSettingCells.Where(cell => lineIds.Contains(cell.LineId)).ToListAsync(cancellationToken);
        if (lists.Any(list => hidden.Contains(list.PriceListId.Value)) || cells.Any(cell => hidden.Contains(cell.PriceListId.Value)))
        {
            return Result.Failure<PriceSettingView>(CostForbidden);
        }

        if (lists.Count == 0 || !cells.Any(cell => Writes(document, cell)))
        {
            return Result.Failure<PriceSettingView>(Invalid("/", "A document needs at least one price list and one price to be posted."));
        }

        var checkedLists = await CheckListsAsync(lists, profile, cancellationToken);
        if (checkedLists is not null)
        {
            return Result.Failure<PriceSettingView>(checkedLists);
        }

        var productIds = lines.Select(line => line.ProductId).ToList();
        var products = (await db.Products.AsNoTracking().Where(product => productIds.Contains(product.Id)).ToListAsync(cancellationToken))
            .ToDictionary(product => product.Id);
        var cellsByLine = cells.ToLookup(cell => cell.LineId);
        var position = lists.ToDictionary(list => list.PriceListId, list => list.Position);
        var written = new List<(PriceSettingLine Line, PriceSettingCell Cell)>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (!products.TryGetValue(lines[i].ProductId, out var product) || product.DeletionMarked)
            {
                return Result.Failure<PriceSettingView>(Invalid($"/lines/{i}/productId", "The product no longer exists or is marked for deletion."));
            }

            var j = 0;
            foreach (var cell in cellsByLine[lines[i].Id].Where(cell => cell.NewUnitPrice is not null).OrderBy(cell => position.GetValueOrDefault(cell.PriceListId)))
            {
                var price = cell.NewUnitPrice!.Value;
                if (price < 0 || price > PriceValue.Max || decimal.Round(price, 4) != price)
                {
                    return Result.Failure<PriceSettingView>(Invalid(
                        $"/lines/{i}/cells/{j}/newUnitPrice",
                        "A price is from 0 to 99999999999999.9999 with at most 4 decimals."));
                }

                if (Writes(document, cell))
                {
                    written.Add((lines[i], cell));
                }

                j++;
            }
        }

        // The date rule is the UTC day, as on the card; the setting is read here, after the lock.
        if (document.DocumentDate < utcToday)
        {
            var allowed = (await db.PriceSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken))?.AllowPastDates ?? false;
            if (!allowed)
            {
                return Result.Failure<PriceSettingView>(new Error(
                    "catalog.price_date_past",
                    "A price cannot start before today unless the company allows past dates.",
                    new Dictionary<string, IReadOnlyList<string>> { ["/documentDate"] = ["A price cannot start before today unless the company allows past dates."] }));
            }
        }

        // Cells and their previous values are written while the header is still a draft: the child guards refuse them afterwards.
        var listIds = written.Select(pair => pair.Cell.PriceListId).Distinct().ToList();
        var writtenProducts = written.Select(pair => pair.Line.ProductId).Distinct().ToList();
        var existing = (await db.PriceListItems
                .Where(item => listIds.Contains(item.PriceListId) && writtenProducts.Contains(item.ProductId) && item.ValidFrom == document.DocumentDate)
                .ToListAsync(cancellationToken))
            .ToDictionary(item => (item.PriceListId, item.ProductId));
        foreach (var (line, cell) in written)
        {
            var price = cell.NewUnitPrice!.Value;
            if (existing.TryGetValue((cell.PriceListId, line.ProductId), out var item))
            {
                cell.RememberPrevious(item.UnitPrice, item.SourceDocumentId);
                item.SetPriceFromDocument(price, document.Id);
            }
            else
            {
                db.PriceListItems.Add(PriceListItem.Create(tenantId, cell.PriceListId, line.ProductId, price, document.DocumentDate, document.Id));
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        // The number comes last: a post refused above burns none.
        var number = await TakeNumberAsync(utc.Year, cancellationToken);
        if (number.IsFailure)
        {
            return Result.Failure<PriceSettingView>(number.Error!);
        }

        document.Post(number.Value, now, tenant.UserId);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<Result<PriceSettingView>> UnpostAsync(Guid id, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<PriceSettingView>(new Error("catalog.tenant_required", "A price document is unposted inside a company."));
        }

        var hidden = await HiddenListIdsAsync(cancellationToken);

        // What the caller may see of the dependants is settled before the lock: under it, no read waits for a second connection.
        var answerers = dependants.ToList();
        var access = new List<DependantsAccess>(answerers.Count);
        foreach (var answerer in answerers)
        {
            access.Add(await answerer.AccessAsync(cancellationToken));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await PriceLock.TakeAsync(db, tenantId, cancellationToken);
        var document = await LockedAsync(id, cancellationToken);
        if (document is null)
        {
            return Result.Failure<PriceSettingView>(NotFound);
        }

        if (document.Status != PriceSettingStatus.Posted)
        {
            return Result.Failure<PriceSettingView>(NotPosted);
        }

        var lines = await db.PriceSettingLines.AsNoTracking().Where(line => line.DocumentId == document.Id).OrderBy(line => line.RowNo).ToListAsync(cancellationToken);
        var lineIds = lines.Select(line => line.Id).ToList();
        var cells = await db.PriceSettingCells.AsNoTracking().Where(cell => lineIds.Contains(cell.LineId)).ToListAsync(cancellationToken);
        if (cells.Any(cell => hidden.Contains(cell.PriceListId.Value)))
        {
            return Result.Failure<PriceSettingView>(CostForbidden);
        }

        var written = new List<(int Row, PriceSettingLine Line, PriceSettingCell Cell)>();
        for (var i = 0; i < lines.Count; i++)
        {
            written.AddRange(cells.Where(cell => cell.LineId == lines[i].Id && Writes(document, cell)).Select(cell => (i, lines[i], cell)));
        }

        var listIds = written.Select(pair => pair.Cell.PriceListId).Distinct().ToList();
        var writtenProducts = written.Select(pair => pair.Line.ProductId).Distinct().ToList();
        var rows = (await db.PriceListItems
                .Where(item => listIds.Contains(item.PriceListId) && writtenProducts.Contains(item.ProductId) && item.ValidFrom == document.DocumentDate)
                .ToListAsync(cancellationToken))
            .ToDictionary(item => (item.PriceListId, item.ProductId));

        // A row another document or the card has replaced since is not this document's to take back: nothing is undone at all.
        var replaced = new List<(int Row, PriceSettingCell Cell, PriceSettingDocumentId? By, bool Gone)>();
        foreach (var (row, line, cell) in written)
        {
            if (!rows.TryGetValue((cell.PriceListId, line.ProductId), out var item))
            {
                replaced.Add((row, cell, null, true));
            }
            else if (item.SourceDocumentId != document.Id)
            {
                replaced.Add((row, cell, item.SourceDocumentId, false));
            }
        }

        if (replaced.Count > 0)
        {
            var byIds = replaced.Where(r => r.By is not null).Select(r => r.By!.Value).Distinct().ToList();
            var numbersById = await db.PriceSettingDocuments.AsNoTracking()
                .Where(other => byIds.Contains(other.Id))
                .ToDictionaryAsync(other => other.Id, other => other.Number, cancellationToken);
            var fields = new Dictionary<string, IReadOnlyList<string>>();
            foreach (var (row, cell, by, gone) in replaced)
            {
                var name = gone
                    ? "the row was removed"
                    : by is { } other ? $"replaced by document {numbersById.GetValueOrDefault(other) ?? other.Value.ToString()}" : "replaced by a price set on the product card";
                fields[$"/lines/{row}/cells/{cell.PriceListId.Value}"] = [name];
            }

            return Result.Failure<PriceSettingView>(new Error(
                "catalog.price_setting.price_changed_later",
                $"{replaced.Count} price(s) of this document were replaced afterwards; nothing was undone.",
                fields));
        }

        var total = 0;
        var named = new List<string>();
        var namedIds = new List<string>();
        var namedKinds = new List<string>();
        var dbTransaction = transaction.GetDbTransaction();
        for (var index = 0; index < answerers.Count; index++)
        {
            // At most ten are named over all answerers; each one is still asked, because the total needs its answer.
            var answer = await answerers[index].PostedAsync(document.Id.Value, 10 - named.Count, access[index], dbTransaction, cancellationToken);
            total += answer.Total;
            named.AddRange(answer.Items.Select(item => $"{item.Kind} {item.Number}, {item.Date:dd.MM.yyyy}"));
            // The same documents in the same order, beside the text, so the screen can link each one (decision 3 of the plan).
            namedIds.AddRange(answer.Items.Select(item => item.Id.ToString()));
            namedKinds.AddRange(answer.Items.Select(item => item.Kind));
        }

        if (total > 0)
        {
            return Result.Failure<PriceSettingView>(new Error(
                "catalog.price_setting.in_use",
                $"{total} posted document(s) stand on this document's prices.",
                new Dictionary<string, IReadOnlyList<string>>
                {
                    ["/documents"] = named,
                    ["/documentIds"] = namedIds,
                    ["/documentKinds"] = namedKinds,
                }));
        }

        foreach (var (_, line, cell) in written)
        {
            var item = rows[(cell.PriceListId, line.ProductId)];
            if (cell.HadPreviousRow)
            {
                item.Restore(cell.PreviousUnitPrice!.Value, cell.PreviousSourceDocumentId);
            }
            else
            {
                db.PriceListItems.Remove(item);
            }
        }

        document.Unpost(clock.UtcNow, tenant.UserId);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>A cell writes a price when it holds one, and a zero only when the document does not switch zero prices off.</summary>
    private static bool Writes(PriceSettingDocument document, PriceSettingCell cell) =>
        cell.NewUnitPrice is { } price && (price != 0 || !document.ZeroPricesOff);

    private async Task<Error?> CheckListsAsync(List<PriceSettingList> lists, TenantProfile? profile, CancellationToken cancellationToken)
    {
        var ids = lists.Select(list => list.PriceListId).ToList();
        var found = await db.PriceLists.AsNoTracking().Where(list => ids.Contains(list.Id)).ToDictionaryAsync(list => list.Id, cancellationToken);
        for (var i = 0; i < lists.Count; i++)
        {
            if (!found.TryGetValue(lists[i].PriceListId, out var list))
            {
                return Invalid($"/priceListIds/{i}", "No price list has that id.");
            }

            if (profile is not null && !string.Equals(list.Currency, profile.BaseCurrency.Code, StringComparison.Ordinal))
            {
                return Invalid($"/priceListIds/{i}", "A price list is in the company's base currency to take a price document.");
            }
        }

        return null;
    }

    /// <summary>The next PRS number of the posting day's UTC year, on this context's open transaction; the year's first post creates the series.</summary>
    private async Task<Result<string>> TakeNumberAsync(int year, CancellationToken cancellationToken)
    {
        var transaction = db.Database.CurrentTransaction?.GetDbTransaction()
            ?? throw new InvalidOperationException("A number is taken inside the posting's transaction.");
        var ensured = await numbers.EnsureAsync("PRS", "PRS", year, transaction, cancellationToken);
        return ensured.IsFailure
            ? Result.Failure<string>(ensured.Error!)
            : await numbers.NextAsync("PRS", year, transaction, cancellationToken);
    }

    public async Task<Result<PriceSettingsView>> GetSettingsAsync(CancellationToken cancellationToken)
    {
        var settings = await db.PriceSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        return Result.Success(new PriceSettingsView(settings?.AllowPastDates ?? false));
    }

    public async Task<Result<PriceSettingsView>> SetSettingsAsync(PriceSettingsInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<PriceSettingsView>(new Error("catalog.tenant_required", "The setting belongs to a company."));
        }

        if (input.AllowPastDates is not { } allow)
        {
            return Result.Failure<PriceSettingsView>(new Error(
                "catalog.price_setting.invalid",
                "'allowPastDates' is true or false.",
                new Dictionary<string, IReadOnlyList<string>> { ["/allowPastDates"] = ["'allowPastDates' is true or false."] }));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await PriceLock.TakeAsync(db, tenantId, cancellationToken);
        var settings = await db.PriceSettings.FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            db.PriceSettings.Add(PriceSettings.Create(tenantId, allow, clock.UtcNow, tenant.UserId));
        }
        else if (settings.AllowPastDates != allow)
        {
            settings.Change(allow, clock.UtcNow, tenant.UserId);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return Result.Failure<PriceSettingsView>(Contended);
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success(new PriceSettingsView(allow));
    }

    /// <summary>The header row, locked, read after the lock so the status is the committed one.</summary>
    private async Task<PriceSettingDocument?> LockedAsync(Guid id, CancellationToken cancellationToken) =>
        await db.PriceSettingDocuments
            .FromSql($"SELECT * FROM catalog.price_setting_documents WHERE id = {id} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

    private async Task<List<Guid>> HiddenListIdsAsync(CancellationToken cancellationToken) =>
        await cost.CanReadAsync(cancellationToken)
            ? []
            : await db.PriceLists.Where(list => list.StandardKind == StandardPriceKinds.Cost).Select(list => list.Id.Value).ToListAsync(cancellationToken);

    /// <summary>
    /// Brings the document's lists, lines and cells to what the request says. Returns the problem, or null. The cost list is outside
    /// the request for a caller without the permission: its column and cells stay as stored, and a removed line takes all its cells.
    /// </summary>
    private async Task<Error?> ApplyAsync(TenantId tenantId, PriceSettingDocument document, PriceSettingInput input, CancellationToken cancellationToken)
    {
        var requestedLists = input.PriceListIds ?? [];
        var requestedLines = input.Lines ?? [];
        if ((input.Comment ?? string.Empty).Trim().Length > PriceSettingDocument.CommentMaxLength)
        {
            return Invalid("/comment", "The comment is at most 1000 characters.");
        }

        if ((input.Comment ?? string.Empty).Contains('\0', StringComparison.Ordinal))
        {
            return Invalid("/comment", "The comment holds a character that is not text.");
        }

        if (requestedLines.Any(line => line is null))
        {
            return Invalid("/lines", "A row of the document is not empty.");
        }

        if (requestedLines.Any(line => line.Cells?.Any(cell => cell is null) == true))
        {
            return Invalid("/lines", "A price of a row is not empty.");
        }

        if (requestedLists.Count > MaxLists || requestedLines.Count > MaxLines)
        {
            return Invalid("/", "A document has at most 20 price lists and 5000 products.");
        }

        var hidden = await HiddenListIdsAsync(cancellationToken);
        var known = await db.PriceLists.Select(list => list.Id.Value).ToListAsync(cancellationToken);
        var visibleLists = known.Where(listId => !hidden.Contains(listId)).ToHashSet();
        for (var i = 0; i < requestedLists.Count; i++)
        {
            if (!visibleLists.Contains(requestedLists[i]))
            {
                return Invalid($"/priceListIds/{i}", "No price list has that id.");
            }

            if (requestedLists.Take(i).Contains(requestedLists[i]))
            {
                return Invalid($"/priceListIds/{i}", "A price list is chosen once.");
            }
        }

        var productIds = requestedLines.Select(line => new ProductId(line.ProductId)).Distinct().ToList();
        var existingProducts = (await db.Products.Where(product => productIds.Contains(product.Id)).Select(product => product.Id)
            .ToListAsync(cancellationToken)).Select(id => id.Value).ToHashSet();
        var cellCount = 0;
        var parsed = new List<List<(Guid List, decimal? Price)>>();
        for (var i = 0; i < requestedLines.Count; i++)
        {
            var line = requestedLines[i];
            if (!existingProducts.Contains(line.ProductId))
            {
                return Invalid($"/lines/{i}/productId", "No product has that id.");
            }

            if (requestedLines.Take(i).Any(other => other.ProductId == line.ProductId))
            {
                return Invalid($"/lines/{i}/productId", "A product is on one row of the document.");
            }

            var cells = new List<(Guid, decimal?)>();
            var seen = new HashSet<Guid>();
            var requestedCells = line.Cells ?? [];
            for (var j = 0; j < requestedCells.Count; j++)
            {
                var cell = requestedCells[j];
                if (!requestedLists.Contains(cell.PriceListId) || !seen.Add(cell.PriceListId))
                {
                    return Invalid($"/lines/{i}/cells/{j}/priceListId", "A cell belongs to one of the document's price lists, once.");
                }

                decimal? price = null;
                if (!string.IsNullOrWhiteSpace(cell.NewUnitPrice))
                {
                    if (!PriceValue.TryParse(cell.NewUnitPrice, out var value))
                    {
                        return Invalid(
                            $"/lines/{i}/cells/{j}/newUnitPrice",
                            "A price is a decimal string from 0 to 99999999999999.9999 with at most 4 decimals.");
                    }

                    price = value;
                    cellCount++;
                }

                cells.Add((cell.PriceListId, price));
            }

            parsed.Add(cells);
        }

        if (cellCount > MaxCells)
        {
            return Invalid("/", "A document has at most 20000 prices.");
        }

        // Lists: the columns the caller sees follow the request; a hidden column stays where it is.
        var storedLists = await db.PriceSettingLists.Where(list => list.DocumentId == document.Id).ToListAsync(cancellationToken);
        var position = 0;
        foreach (var listId in requestedLists)
        {
            position++;
            var stored = storedLists.FirstOrDefault(list => list.PriceListId.Value == listId);
            if (stored is null)
            {
                db.PriceSettingLists.Add(PriceSettingList.Create(tenantId, document.Id, new PriceListId(listId), position));
            }
            else
            {
                stored.MoveTo(position);
            }
        }

        foreach (var stored in storedLists.Where(list => !hidden.Contains(list.PriceListId.Value) && !requestedLists.Contains(list.PriceListId.Value)))
        {
            db.PriceSettingLists.Remove(stored);
        }

        foreach (var stored in storedLists.Where(list => hidden.Contains(list.PriceListId.Value)))
        {
            stored.MoveTo(++position);
        }

        if (position > MaxLists)
        {
            return Invalid("/priceListIds", "A document has at most 20 price lists.");
        }

        // Lines and cells: merged by (product, list), never deleted and re-inserted.
        var storedLines = await db.PriceSettingLines.Where(line => line.DocumentId == document.Id).ToListAsync(cancellationToken);
        var storedLineIds = storedLines.Select(line => line.Id).ToList();
        var storedCells = (await db.PriceSettingCells.Where(cell => storedLineIds.Contains(cell.LineId)).ToListAsync(cancellationToken)).ToLookup(cell => cell.LineId);
        var kept = new HashSet<PriceSettingLineId>();
        for (var i = 0; i < requestedLines.Count; i++)
        {
            var requested = requestedLines[i];
            var line = storedLines.FirstOrDefault(stored => stored.ProductId.Value == requested.ProductId);
            if (line is null)
            {
                line = PriceSettingLine.Create(tenantId, document.Id, new ProductId(requested.ProductId), i + 1);
                db.PriceSettingLines.Add(line);
            }
            else
            {
                line.Renumber(i + 1);
            }

            kept.Add(line.Id);
            var wanted = parsed[i].Where(cell => cell.Price is not null).ToDictionary(cell => cell.List, cell => cell.Price);
            foreach (var cell in storedCells[line.Id])
            {
                if (hidden.Contains(cell.PriceListId.Value))
                {
                    continue;
                }

                if (wanted.Remove(cell.PriceListId.Value, out var price))
                {
                    cell.SetNewPrice(price);
                }
                else
                {
                    db.PriceSettingCells.Remove(cell);
                }
            }

            foreach (var (listId, price) in wanted)
            {
                db.PriceSettingCells.Add(PriceSettingCell.Create(tenantId, line.Id, new PriceListId(listId), price));
            }
        }

        foreach (var line in storedLines.Where(line => !kept.Contains(line.Id)))
        {
            db.PriceSettingCells.RemoveRange(storedCells[line.Id]);
            db.PriceSettingLines.Remove(line);
        }

        return null;
    }

    private async Task<PriceSettingView> ViewAsync(PriceSettingDocument document, CancellationToken cancellationToken)
    {
        var hidden = await HiddenListIdsAsync(cancellationToken);
        var hiddenIds = hidden.Select(id => new PriceListId(id)).ToList();
        var lists = await (
            from list in db.PriceSettingLists.AsNoTracking()
            join priceList in db.PriceLists.AsNoTracking() on list.PriceListId equals priceList.Id
            where list.DocumentId == document.Id && !hiddenIds.Contains(priceList.Id)
            orderby list.Position
            select new PriceSettingListView(priceList.Id.Value, priceList.Name, list.Position)).ToListAsync(cancellationToken);
        var lines = await (
            from line in db.PriceSettingLines.AsNoTracking()
            join product in db.Products.AsNoTracking() on line.ProductId equals product.Id
            where line.DocumentId == document.Id
            orderby line.RowNo
            select new { line.Id, line.ProductId, product.Code, product.Name, product.UnitCode }).ToListAsync(cancellationToken);
        var lineIds = lines.Select(line => line.Id).ToList();
        var cells = await db.PriceSettingCells.AsNoTracking()
            .Where(cell => lineIds.Contains(cell.LineId) && cell.NewUnitPrice != null && !hiddenIds.Contains(cell.PriceListId))
            .ToListAsync(cancellationToken);
        var cellsByLine = cells.ToLookup(cell => cell.LineId);
        var views = lines.Select(line => new PriceSettingLineView(
            line.ProductId.Value,
            line.Code,
            line.Name,
            line.UnitCode,
            cellsByLine[line.Id]
                .Select(cell => new PriceSettingCellView(cell.PriceListId.Value, cell.NewUnitPrice is { } price ? PriceValue.Format(price) : null))
                .ToList())).ToList();
        return new PriceSettingView(
            document.Id.Value,
            document.Number,
            document.DocumentDate,
            document.Status,
            document.Comment,
            document.ZeroPricesOff,
            document.CreatedBy,
            document.CreatedAt,
            document.PostedAt,
            document.UnpostedAt,
            document.Version,
            lists,
            views);
    }

    private static Error Invalid(string path, string message) =>
        new("catalog.price_setting.invalid", message, new Dictionary<string, IReadOnlyList<string>> { [path] = [message] });
}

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

    internal const int MaxCells = 20_000;

    /// <summary>The most posted documents a refused unposting names; the total and the held rows are complete whatever their number.</summary>
    private const int MaxNamedDependants = 200;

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

    public async Task<Result<PriceCheckView>> CheckAsync(Guid id, CancellationToken cancellationToken)
    {
        var document = await db.PriceSettingDocuments.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == new PriceSettingDocumentId(id), cancellationToken);
        if (document is null)
        {
            return Result.Failure<PriceCheckView>(NotFound);
        }

        if (document.Status != PriceSettingStatus.Draft)
        {
            return Result.Failure<PriceCheckView>(NotDraft);
        }

        // Without the cost permission the cost list is not in the document at all, as everywhere else.
        var hidden = await HiddenListIdsAsync(cancellationToken);
        var stored = await PriceDocumentCheck.LoadAsync(db, document, cancellationToken);
        var content = stored with
        {
            Lists = [.. stored.Lists.Where(list => !hidden.Contains(list.PriceListId.Value))],
            Cells = [.. stored.Cells.Where(cell => !hidden.Contains(cell.PriceListId.Value))],
        };
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        var findings = await PriceDocumentCheck.FindAsync(db, content, profile, CompanyDay(clock.UtcNow, profile), cancellationToken);
        var (belowCost, aboveSale) = await PriceDocumentCheck.WarnAsync(db, content, await cost.CanReadAsync(cancellationToken), cancellationToken);
        return Result.Success(new PriceCheckView(findings.Faults, belowCost, aboveSale));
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
        // across midnight belongs to the new day in all three. The day is the company's, not the UTC one (decision 223).
        var now = clock.UtcNow;
        var today = CompanyDay(now, profile);
        var content = await PriceDocumentCheck.LoadAsync(db, document, cancellationToken);
        if (content.Lists.Any(list => hidden.Contains(list.PriceListId.Value)) || content.Cells.Any(cell => hidden.Contains(cell.PriceListId.Value)))
        {
            return Result.Failure<PriceSettingView>(CostForbidden);
        }

        if (content.Lists.Count == 0 || !content.Cells.Any(content.Writes))
        {
            return Result.Failure<PriceSettingView>(Invalid(
                "/",
                "The document has no price to post. Choose a price list and enter at least one price; a zero is not posted while zero prices are off."));
        }

        var (faults, written, existing) = await PriceDocumentCheck.FindAsync(db, content, profile, today, cancellationToken);
        if (faults.Count > 0)
        {
            return Result.Failure<PriceSettingView>(PriceFaults.Refusal(faults));
        }

        // Cells and their previous values are written while the header is still a draft: the child guards refuse them afterwards. A row
        // replaced here was set on the product card: one another document wrote is refused above (decision 173).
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
        var number = await TakeNumberAsync(today.Year, cancellationToken);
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

        var content = await PriceDocumentCheck.LoadAsync(db, document, cancellationToken);
        var (lines, cells) = (content.Lines, content.Cells);
        if (cells.Any(cell => hidden.Contains(cell.PriceListId.Value)))
        {
            return Result.Failure<PriceSettingView>(CostForbidden);
        }

        var written = new List<(int Row, PriceSettingLine Line, PriceSettingCell Cell)>();
        for (var i = 0; i < lines.Count; i++)
        {
            written.AddRange(cells.Where(cell => cell.LineId == lines[i].Id && content.Writes(cell)).Select(cell => (i, lines[i], cell)));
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
        var held = new HashSet<Guid>();
        var named = new List<PriceDocumentDependant>();
        var dbTransaction = transaction.GetDbTransaction();
        for (var index = 0; index < answerers.Count; index++)
        {
            // A bounded number is named over all answerers; each one is still asked, because the total needs its answer.
            var answer = await answerers[index]
                .PostedAsync(document.Id.Value, MaxNamedDependants - named.Count, access[index], dbTransaction, cancellationToken);
            total += answer.Total;
            held.UnionWith(answer.ProductIds);
            named.AddRange(answer.Items);
        }

        if (total > 0)
        {
            return Result.Failure<PriceSettingView>(await InUseAsync(lines, total, held, named, cancellationToken));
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

    /// <summary>
    /// The refusal of an unposting that posted documents stand on: how many, the rows of this document they took a price from, and
    /// the documents the caller may read, each with its rows. Rows are counted from 0, as they are stored.
    /// </summary>
    private async Task<Error> InUseAsync(
        IReadOnlyList<PriceSettingLine> lines,
        int total,
        HashSet<Guid> held,
        List<PriceDocumentDependant> named,
        CancellationToken cancellationToken)
    {
        var heldRows = lines.Select((line, index) => (line.ProductId, Index: index)).Where(row => held.Contains(row.ProductId.Value)).ToList();
        var productIds = heldRows.Select(row => row.ProductId).ToList();
        var products = await db.Products.AsNoTracking()
            .Where(product => productIds.Contains(product.Id))
            .ToDictionaryAsync(product => product.Id, cancellationToken);
        var rowOf = heldRows.ToDictionary(row => row.ProductId.Value, row => row.Index);
        return new Error(
            "catalog.price_setting.in_use",
            $"{total} posted document(s) stand on this document's prices.",
            // The same documents in the same order in the three lists and in `blockers`, so the screen can link each one.
            new Dictionary<string, IReadOnlyList<string>>
            {
                ["/documents"] = [.. named.Select(item => $"{item.Kind} {item.Number}, {item.Date:dd.MM.yyyy}")],
                ["/documentIds"] = [.. named.Select(item => item.Id.ToString())],
                ["/documentKinds"] = [.. named.Select(item => item.Kind)],
            },
            new Dictionary<string, object?>
            {
                ["total"] = total,
                ["rows"] = heldRows.Select(row => new
                {
                    line = row.Index,
                    productId = row.ProductId.Value,
                    productCode = products.GetValueOrDefault(row.ProductId)?.Code,
                    productName = products.GetValueOrDefault(row.ProductId)?.Name,
                }).ToList(),
                ["blockers"] = named.Select(item => new
                {
                    id = item.Id,
                    lines = item.ProductIds.Where(rowOf.ContainsKey).Select(product => rowOf[product]).Order().ToList(),
                }).ToList(),
            });
    }

    /// <summary>The company's calendar day at the instant, as every other dated rule reads it.</summary>
    private static DateOnly CompanyDay(DateTimeOffset instant, TenantProfile? profile) =>
        CompanyTime.Today(instant, profile?.TimeZone ?? CompanyTime.Utc);

    /// <summary>The next PRS number of the year the company posts in, on this context's open transaction; the year's first post creates the series.</summary>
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
        var productByLine = lines.ToDictionary(line => line.Id, line => line.ProductId);
        var next = document.Status != PriceSettingStatus.Posted ? null : await NextAsync(
            document,
            [.. cells.Where(cell => cell.NewUnitPrice != 0 || !document.ZeroPricesOff).Select(cell => (productByLine[cell.LineId], cell.PriceListId))],
            cancellationToken);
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
            views,
            next);
    }

    /// <summary>
    /// Worked out on every read, so nothing is written into a posted document. The later documents with one of the lists and one of the
    /// products come first, then their prices one document at a time up to the first match, mostly the first one: joining the prices of
    /// two documents of 20 000 in the database took over 20 seconds.
    /// </summary>
    private async Task<PriceSettingNextView?> NextAsync(
        PriceSettingDocument document,
        HashSet<(ProductId Product, PriceListId List)> written,
        CancellationToken cancellationToken)
    {
        var productIds = written.Select(price => price.Product).Distinct().ToList();
        var listIds = written.Select(price => price.List).Distinct().ToList();
        var later = await db.PriceSettingDocuments.AsNoTracking()
            .Where(other => other.Status == PriceSettingStatus.Posted && other.PostedAt > document.PostedAt)
            .Where(other => db.PriceSettingLists.Any(list => list.DocumentId == other.Id && listIds.Contains(list.PriceListId)))
            .Where(other => db.PriceSettingLines.Any(line => line.DocumentId == other.Id && productIds.Contains(line.ProductId)))
            .OrderBy(other => other.PostedAt)
            .ThenBy(other => other.Id)
            .Select(other => new { other.Id, other.Number, other.ZeroPricesOff })
            .ToListAsync(cancellationToken);
        foreach (var other in later)
        {
            var products = await db.PriceSettingLines.AsNoTracking()
                .Where(line => line.DocumentId == other.Id && productIds.Contains(line.ProductId))
                .ToDictionaryAsync(line => line.Id, line => line.ProductId, cancellationToken);
            var lineIds = products.Keys.ToList();
            var prices = await db.PriceSettingCells.AsNoTracking()
                .Where(cell => lineIds.Contains(cell.LineId)
                    && listIds.Contains(cell.PriceListId)
                    && cell.NewUnitPrice != null
                    && (cell.NewUnitPrice != 0 || !other.ZeroPricesOff))
                .Select(cell => new { cell.LineId, cell.PriceListId })
                .ToListAsync(cancellationToken);
            if (prices.Any(price => written.Contains((products[price.LineId], price.PriceListId))))
            {
                return new PriceSettingNextView(other.Id.Value, other.Number!);
            }
        }

        return null;
    }

    private static Error Invalid(string path, string message) =>
        new("catalog.price_setting.invalid", message, new Dictionary<string, IReadOnlyList<string>> { [path] = [message] });
}

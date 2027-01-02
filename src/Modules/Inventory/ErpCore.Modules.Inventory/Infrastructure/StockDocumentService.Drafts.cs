using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// Receipts and transfers that are saved and go on later (ERPCO-807). A draft moves no stock, has no number and is in no books. Saving
/// asks for little; posting keeps every check of a document posted in one step, and names every line that is not finished.
///
/// A draft belongs to its own warehouse only: the receiving side of a transfer does not see it before it is sent.
/// </summary>
internal sealed partial class StockDocumentService
{
    public async Task<Result<StockDraftList>> ListDraftsAsync(StockDraftFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var scope = await dataScope.GetAsync(cancellationToken);
        if (filter.Kind is { } wanted && !StockDraftKinds.Contains(wanted))
        {
            return Invalid<StockDraftList>("kind", "Only a receipt or a transfer is saved as a draft.");
        }

        var limit = filter.Limit ?? StockDocumentFilter.PageDefault;
        if (limit is < 1 or > StockDocumentFilter.PageMax)
        {
            return Invalid<StockDraftList>("limit", $"A page holds 1 to {StockDocumentFilter.PageMax} drafts.");
        }

        var query = db.Documents.IgnoreQueryFilters().AsNoTracking().Where(document => document.Status == StockDocumentStatus.Draft);
        if (scope.IsRestricted)
        {
            var own = scope.Warehouses();
            query = query.Where(document => own.Contains(document.WarehouseId));
        }

        if (filter.Kind is { } kind)
        {
            query = query.Where(document => document.Kind == kind);
        }

        if (filter.WarehouseId is { } warehouseId)
        {
            var warehouse = new WarehouseId(warehouseId);
            query = query.Where(document => document.WarehouseId == warehouse || document.TargetWarehouseId == warehouse);
        }

        if (filter.Cursor is { } cursor)
        {
            var before = new StockDocumentId(cursor);
            query = query.Where(document => document.Id < before);
        }

        // An id carries the time it was made, so this is newest first.
        var page = await query.OrderByDescending(document => document.Id).Take(limit + 1).ToListAsync(cancellationToken);
        var shown = page.Take(limit).ToList();
        var ids = shown.ConvertAll(document => document.Id);

        // The rounding of a posting: PostgreSQL rounds a numeric half away from zero, as StockCosting does.
        var sums = await db.DraftLines.AsNoTracking()
            .Where(line => ids.Contains(line.DocumentId))
            .GroupBy(line => line.DocumentId)
            .Select(lines => new
            {
                Id = lines.Key,
                Count = lines.Count(),
                Total = lines.Sum(line => Math.Round((line.Quantity ?? 0m) * (line.UnitCost ?? 0m), StockCosting.TotalDecimals)),
            })
            .ToDictionaryAsync(row => row.Id, cancellationToken);

        var company = await DraftCompanyAsync(cancellationToken);
        return Result.Success(new StockDraftList(
            [
                .. shown.Select(document => sums.TryGetValue(document.Id, out var sum)
                    ? Summary(document, sum.Count, sum.Total, company)
                    : Summary(document, 0, 0m, company)),
            ],
            page.Count > limit ? shown[^1].Id.Value : null));
    }

    public async Task<int> CountDraftsAsync(CancellationToken cancellationToken)
    {
        var scope = await dataScope.GetAsync(cancellationToken);
        var query = db.Documents.IgnoreQueryFilters().AsNoTracking()
            .Where(document => document.Status == StockDocumentStatus.Draft && !document.DeletionMarked);
        if (scope.IsRestricted)
        {
            var own = scope.Warehouses();
            query = query.Where(document => own.Contains(document.WarehouseId));
        }

        return await query.CountAsync(cancellationToken);
    }

    public async Task<Result<StockDraftView>> GetDraftAsync(Guid id, CancellationToken cancellationToken)
    {
        var draft = await FindDraftAsync(id, version: null, cancellationToken);
        if (draft.IsFailure)
        {
            return Result.Failure<StockDraftView>(draft.Error!);
        }

        return Result.Success(View(
            draft.Value,
            await DraftLinesAsync(draft.Value.Id, cancellationToken),
            await DraftCompanyAsync(cancellationToken)));
    }

    public async Task<Result<StockDraftView>> CreateDraftAsync(StockDraftInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<StockDraftView>(StockPostingService.TenantRequired);
        }

        // Asked first: another location's warehouse is refused before anything about it is said.
        if (!(await dataScope.GetAsync(cancellationToken)).Allows(input.WarehouseId))
        {
            return Result.Failure<StockDraftView>(InventoryScope.OutOfScope);
        }

        if (!StockDraftKinds.Contains(input.Kind))
        {
            return Invalid<StockDraftView>("kind", "Only a receipt or a transfer is saved as a draft.");
        }

        var company = await DraftCompanyAsync(cancellationToken);
        var header = await DraftHeaderAsync(input, input.Kind!, company, cancellationToken);
        if (header.IsFailure)
        {
            return Result.Failure<StockDraftView>(header.Error!);
        }

        // The draft and the answer to a keyed request commit together: a retry after a lost response replays this draft.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var draft = StockDocument.CreateDraft(tenantId, input.Kind!, header.Value, tenant.UserId, clock.UtcNow);
        db.Documents.Add(draft);
        var view = View(draft, AddDraftLines(draft, input.Lines, []), company);
        await idempotency.RecordAsync(db, view);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(view);
    }

    public async Task<Result<StockDraftView>> SaveDraftAsync(
        Guid id, StockDraftInput input, int? version, bool seesCost, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (version is not { } seen)
        {
            return VersionMissing<StockDraftView>();
        }

        // Asked without the lock first, so that a refusal of what was typed holds nobody up; asked again under it below.
        var found = await FindDraftAsync(id, seen, cancellationToken);
        if (found.IsFailure)
        {
            return Result.Failure<StockDraftView>(found.Error!);
        }

        if (!(await dataScope.GetAsync(cancellationToken)).Allows(input.WarehouseId))
        {
            return Result.Failure<StockDraftView>(InventoryScope.OutOfScope);
        }

        if (input.Kind is not null && input.Kind != found.Value.Kind)
        {
            return Invalid<StockDraftView>("kind", "A saved draft stays the kind of document it is.");
        }

        var company = await DraftCompanyAsync(cancellationToken);
        var header = await DraftHeaderAsync(input, found.Value.Kind, company, cancellationToken);
        if (header.IsFailure)
        {
            return Result.Failure<StockDraftView>(header.Error!);
        }

        // The row lock a posting takes too: of two saves of one version only the first is taken, and none changes a draft being posted.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var locked = await LockDraftAsync(id, seen, cancellationToken);
        if (locked.IsFailure)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<StockDraftView>(locked.Error!);
        }

        var draft = locked.Value;
        var before = await db.DraftLines.Where(line => line.DocumentId == draft.Id).ToListAsync(cancellationToken);
        db.DraftLines.RemoveRange(before);
        draft.Change(header.Value);

        // Who may not see costs was not shown the one that is there: it stays with its line until they type another.
        var kept = seesCost
            ? []
            : before.Where(line => line.UnitCost is not null).ToDictionary(line => (line.Id.Value, line.ProductId), line => line.UnitCost);
        var view = View(draft, AddDraftLines(draft, input.Lines, kept), company);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(view);
    }

    public async Task<Result<StockDraftView>> MarkDraftAsync(Guid id, bool marked, CancellationToken cancellationToken)
    {
        var company = await DraftCompanyAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var locked = await LockDraftAsync(id, version: null, cancellationToken);
        if (locked.IsFailure)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<StockDraftView>(locked.Error!);
        }

        locked.Value.SetDeletionMark(marked);
        await db.SaveChangesAsync(cancellationToken);
        var view = View(locked.Value, await DraftLinesAsync(locked.Value.Id, cancellationToken), company);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(view);
    }

    public async Task<Result<StockDocumentView>> PostDraftAsync(
        Guid id, int? version, Guid? employeeId, DateOnly? documentDate, CancellationToken cancellationToken)
    {
        if (version is not { } seen)
        {
            return VersionMissing<StockDocumentView>();
        }

        var found = await FindDraftAsync(id, seen, cancellationToken);
        if (found.IsFailure)
        {
            return Result.Failure<StockDocumentView>(found.Error!);
        }

        var draft = found.Value;
        if (draft.DeletionMarked)
        {
            return Result.Failure<StockDocumentView>(DraftMarked);
        }

        // Read without the lock: the version is asked again under it, and the lines change only with the version.
        var lines = await DraftLinesAsync(draft.Id, cancellationToken);
        if (await UnfinishedAsync(draft, lines, cancellationToken) is { } unfinished)
        {
            return Result.Failure<StockDocumentView>(unfinished);
        }

        var posting = new StockPosting(
            draft.Kind,
            draft.WarehouseId.Value,
            draft.TargetWarehouseId?.Value,
            [
                .. lines.Select(line => new StockPostingLine(
                    line.ProductId, line.Quantity!.Value, line.UnitCost, line.StateId, line.CharacteristicId)),
            ],
            SourceKey: null,
            documentDate,
            draft.SupplierId,
            draft.SupplierDocumentNumber,
            draft.Comment);
        return await PostDatedAsync(
            posting, employeeId, asOf: null, [.. lines.Select(line => line.Characteristic)], cancellationToken, (id, seen));
    }

    private static readonly Error DraftMarked = new(
        "inventory.draft_marked", "This draft is marked for deletion. Take the mark off to post it.");

    private static Result<T> VersionMissing<T>() =>
        Invalid<T>("version", "Send the version of the draft you opened, so that nobody else's change is lost.");

    private async Task<Result<StockDocument>> FindDraftAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        var key = new StockDocumentId(id);
        var document = await db.Documents.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(entity => entity.Id == key, cancellationToken);
        return Checked(document, version, await dataScope.GetAsync(cancellationToken));
    }

    /// <summary>The draft, tracked and locked until the transaction ends, or why it cannot be changed or posted.</summary>
    private async Task<Result<StockDocument>> LockDraftAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        var scope = await dataScope.GetAsync(cancellationToken);
        var document = await db.Documents
            .FromSql($"SELECT * FROM inventory.stock_documents WHERE id = {id} FOR UPDATE")
            .IgnoreQueryFilters()
            .SingleOrDefaultAsync(cancellationToken);
        return Checked(document, version, scope);
    }

    private static Result<StockDocument> Checked(StockDocument? document, int? version, DataScope scope)
    {
        // Another location's draft does not exist for this member, so nothing about its state is answered.
        if (document is null || !scope.Allows(document.WarehouseId.Value) || !StockDraftKinds.Contains(document.Kind))
        {
            return Result.Failure<StockDocument>(new Error("inventory.not_found", "No draft has that id."));
        }

        if (!document.IsDraft)
        {
            return Result.Failure<StockDocument>(new Error(
                "inventory.draft_posted",
                $"This draft was already posted as {document.Number}. Open that document instead.",
                Extensions: new Dictionary<string, object?> { ["number"] = document.Number, ["documentId"] = document.Id.Value }));
        }

        return version is { } seen && seen != document.Version
            ? Result.Failure<StockDocument>(new Error(
                "inventory.draft_stale",
                "This draft was changed after you opened it. Open it again to go on from there."))
            : Result.Success(document);
    }

    private Task<List<StockDocumentDraftLine>> DraftLinesAsync(StockDocumentId id, CancellationToken cancellationToken) =>
        db.DraftLines.AsNoTracking()
            .Where(line => line.DocumentId == id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);

    private List<StockDocumentDraftLine> AddDraftLines(
        StockDocument draft,
        IReadOnlyList<StockDraftLineInput> lines,
        Dictionary<(Guid Line, Guid Product), decimal?> kept)
    {
        var added = lines.Index()
            .Select(line => StockDocumentDraftLine.Create(
                draft.TenantId,
                draft.Id,
                line.Index + 1,
                line.Item.ProductId,
                line.Item.Quantity,
                line.Item.UnitCost ?? (line.Item.Id is { } id ? kept.GetValueOrDefault((id, line.Item.ProductId)) : null),
                line.Item.StateId,
                line.Item.CharacteristicId,
                line.Item.Characteristic))
            .ToList();
        db.DraftLines.AddRange(added);
        return added;
    }

    /// <summary>
    /// What was typed, checked for everything a draft cannot keep, and named: every fault at once (decision 174). A missing quantity,
    /// cost, supplier or receiving warehouse is no fault here.
    /// </summary>
    private async Task<Result<StockDraftHeader>> DraftHeaderAsync(
        StockDraftInput input, string kind, DraftCompany company, CancellationToken cancellationToken)
    {
        if (input.Lines.Count > StockLimits.Lines)
        {
            return Result.Failure<StockDraftHeader>(StockLimits.TooManyLines());
        }

        var faults = new List<DraftFault>();
        await CheckDraftHeaderAsync(input, kind, faults, cancellationToken);
        await CheckDraftDateAsync(input, kind, company.Today, faults, cancellationToken);
        await CheckDraftLinesAsync(input, kind, faults, cancellationToken);

        var supplier = await SupplierNameAsync(
            new StockPosting(kind, input.WarehouseId, input.TargetWarehouseId, [], SourceKey: null, SupplierId: input.SupplierId), cancellationToken);
        if (supplier.IsFailure)
        {
            faults.Add(new DraftFault("/supplierId", "supplier", supplier.Error!.Message, supplier.Error.Code));
        }

        if (faults.Count > 0)
        {
            return Result.Failure<StockDraftHeader>(Refused(faults));
        }

        // Last, and before any transaction: the own record is saved on Identity's connection.
        var employee = await EmployeeStamp.ResolveAsync(employees, input.EmployeeId, cancellationToken);
        return employee.IsFailure
            ? Result.Failure<StockDraftHeader>(employee.Error!)
            : Result.Success(new StockDraftHeader(
                input.DocumentDate ?? company.Today,
                new WarehouseId(input.WarehouseId),
                input.TargetWarehouseId is { } target ? new WarehouseId(target) : null,
                input.SupplierId,
                supplier.Value,
                input.SupplierDocumentNumber,
                input.Comment,
                employee.Value.Id,
                employee.Value.Name));
    }

    /// <summary>The date a draft is saved with, held to what a posting would take (ERPCO-1071, decision 94).</summary>
    private async Task CheckDraftDateAsync(
        StockDraftInput input, string kind, DateOnly today, List<DraftFault> faults, CancellationToken cancellationToken)
    {
        if (input.DocumentDate is not { } chosen)
        {
            return;
        }

        const string Field = "/documentDate";
        void Fault(Error error) => faults.Add(new DraftFault(Field, "date", error.Message, error.Code));

        if (kind != StockMovementKinds.Receipt)
        {
            faults.Add(new DraftFault(Field, "date", "Only a receipt takes a date."));
        }
        else if (StockPostingService.DateOutOfRange(chosen, today) is { } outside)
        {
            Fault(outside);
        }
        else if ((await dataScope.GetAsync(cancellationToken)).DateRefusal(chosen, today, "inventory.date_not_today", Field) is { } notToday)
        {
            Fault(notToday);
        }
    }

    private async Task CheckDraftHeaderAsync(
        StockDraftInput input, string kind, List<DraftFault> faults, CancellationToken cancellationToken)
    {
        var receipt = kind == StockMovementKinds.Receipt;
        void Fault(string field, string rule, string message) => faults.Add(new DraftFault(field, rule, message));

        async Task WarehouseAsync(Guid id, string field)
        {
            var warehouse = new WarehouseId(id);
            if (!await db.Warehouses.AnyAsync(entity => entity.Id == warehouse && entity.IsActive, cancellationToken))
            {
                var missing = StockPostingService.WarehouseNotFound(field);
                faults.Add(new DraftFault(field, "warehouse", missing.Message, missing.Code));
            }
        }

        await WarehouseAsync(input.WarehouseId, "/warehouseId");
        if (input.TargetWarehouseId is { } target)
        {
            if (receipt)
            {
                Fault("/targetWarehouseId", "target", "Only a transfer has a receiving warehouse.");
            }
            else if (target == input.WarehouseId)
            {
                Fault("/targetWarehouseId", "target", "A transfer cannot go to the warehouse it leaves. Choose another.");
            }
            else
            {
                await WarehouseAsync(target, "/targetWarehouseId");
            }
        }

        if (!receipt)
        {
            if (input.SupplierId is not null)
            {
                Fault("/supplierId", "supplier", "Only a receipt takes a supplier.");
            }

            if (input.SupplierDocumentNumber is not null)
            {
                Fault("/supplierDocumentNumber", "text", "Only a receipt takes the supplier's document number.");
            }

            if (input.Comment is not null)
            {
                Fault("/comment", "text", "A transfer takes no comment.");
            }

            return;
        }

        foreach (var (text, max, field) in new[]
        {
            (input.SupplierDocumentNumber, StockLimits.SupplierDocumentNumberLength, "/supplierDocumentNumber"),
            (input.Comment, StockLimits.CommentLength, "/comment"),
        })
        {
            if (TextFault(text, max) is { } message)
            {
                Fault(field, "text", message);
            }
        }
    }

    private static string? TextFault(string? text, int max) => text switch
    {
        null => null,
        _ when text.Length > max => $"The text is at most {max} characters.",
        _ when StockText.HasHidden(text) => "The text cannot hold control or invisible characters.",
        _ => null,
    };

    private async Task CheckDraftLinesAsync(
        StockDraftInput input, string kind, List<DraftFault> faults, CancellationToken cancellationToken)
    {
        var lines = input.Lines;
        var known = await ProductsAsync([.. lines.Select(line => line.ProductId)], cancellationToken);
        var valueIds = lines.Select(line => line.CharacteristicId).OfType<Guid>().Distinct().ToList();
        var values = valueIds.Count == 0
            ? new Dictionary<Guid, CharacteristicValue>()
            : await characteristics.GetAsync(valueIds, cancellationToken);
        var stateIds = lines.Select(line => line.StateId).OfType<Guid>().Distinct().Select(id => new StockStateId(id)).ToList();
        var states = stateIds.Count == 0
            ? []
            : await db.States.Where(state => stateIds.Contains(state.Id)).Select(state => state.Id).ToListAsync(cancellationToken);

        // A quantity too large by itself is named on its line; it also keeps the sum from overflowing.
        if (lines.All(line => line.Quantity is null or <= StockLimits.DraftAmount)
            && lines.Sum(line => Math.Max(line.Quantity ?? 0m, 0m)) > StockLimits.DraftAmount)
        {
            faults.Add(new DraftFault(
                "/lines",
                "quantity",
                $"The quantities of all lines together are more than {StockLimits.DraftAmountText}, the most a draft takes. Correct a quantity, or save the goods as two drafts."));
        }

        foreach (var (index, line) in lines.Index())
        {
            var product = known.GetValueOrDefault(line.ProductId);
            void Fault(string field, string rule, string message, string? code = null) =>
                faults.Add(DraftFault.OnLine(index, field, rule, product?.Name, message, code));

            ProductFault(product, Fault);
            if (AmountFault(line.Quantity) is { } quantityFault)
            {
                Fault("quantity", "quantity", $"the quantity {quantityFault}");
            }

            if (line.UnitCost is not null && kind != StockMovementKinds.Receipt)
            {
                Fault("unitCost", "cost", "a transfer takes no cost; the goods go at the cost they have in stock.");
            }
            else if (AmountFault(line.UnitCost) is { } costFault)
            {
                Fault("unitCost", "cost", $"the cost {costFault}");
            }

            if (line.StateId is { } stateId && (tenant.Current is not { } company || stateId != StockStateId.BuiltInNew(company).Value)
                && !states.Contains(new StockStateId(stateId)))
            {
                Fault("stateId", "state", "this state of goods was not found. Choose it again.", "inventory.state_not_found");
            }

            if (line.CharacteristicId is { } valueId
                && (values.GetValueOrDefault(valueId) is not { } value || value.ProductId != line.ProductId))
            {
                Fault(
                    "characteristicId", "characteristic", "this value is not one of the product's. Choose it again.", "inventory.characteristic_not_found");
            }

            if (line.Characteristic is null)
            {
                continue;
            }

            if (kind != StockMovementKinds.Receipt)
            {
                Fault("characteristic", "characteristic", "only goods that come in take a new value; name one that is in stock.");
            }
            else if (line.CharacteristicId is not null)
            {
                Fault("characteristic", "characteristic", "name the value by its id or by its text, not by both.");
            }
            else if (TextFault(line.Characteristic, StockLimits.CharacteristicLength) is { } textFault)
            {
                Fault("characteristic", "characteristic", textFault);
            }
        }
    }

    /// <summary>What a typed quantity or cost cannot be; a missing one is no fault of a draft.</summary>
    private static string? AmountFault(decimal? value) => value switch
    {
        null => null,
        < 0 => "cannot be negative.",
        > StockLimits.DraftAmount => $"is more than {StockLimits.DraftAmountText}, the most a draft takes.",
        { } amount when StockCosting.Round(amount, StockCosting.UnitDecimals) != amount => "has at most four decimal places.",
        _ => null,
    };

    private static void ProductFault(ProductInfo? product, Action<string, string, string, string?> fault)
    {
        if (product is null)
        {
            fault("productId", "product", "the product was not found. Choose it again.", "inventory.product_not_found");
        }
        else if (product.Kind == ProductKinds.Service)
        {
            fault("productId", "product", "a service has no stock. Take the line out.", null);
        }
    }

    private async Task<IReadOnlyDictionary<Guid, ProductInfo>> ProductsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? new Dictionary<Guid, ProductInfo>()
            : await products.GetManyAsync([.. ids.Distinct()], cancellationToken);

    /// <summary>Everything a draft still needs before it can be posted, every line of it named, or null when it is finished.</summary>
    private async Task<Error?> UnfinishedAsync(
        StockDocument draft, List<StockDocumentDraftLine> lines, CancellationToken cancellationToken)
    {
        var faults = new List<DraftFault>();
        if (draft.Kind == StockMovementKinds.Transfer && draft.TargetWarehouseId is null)
        {
            faults.Add(new DraftFault("/targetWarehouseId", "target", "Choose the warehouse the goods go to."));
        }

        if (lines.Count == 0)
        {
            faults.Add(new DraftFault("/lines", "lines", "Add at least one product."));
        }

        var known = await ProductsAsync([.. lines.Select(line => line.ProductId)], cancellationToken);
        foreach (var (index, line) in lines.Index())
        {
            var product = known.GetValueOrDefault(line.ProductId);
            void Fault(string field, string rule, string message, string? code = null) =>
                faults.Add(DraftFault.OnLine(index, field, rule, product?.Name, message, code));

            ProductFault(product, Fault);
            if (line.Quantity is null or 0m)
            {
                Fault("quantity", "quantity", "type the quantity.");
            }

            if (draft.Kind == StockMovementKinds.Receipt && line.UnitCost is null)
            {
                Fault("unitCost", "cost", "type the cost; 0 if the goods were free.");
            }
        }

        return faults.Count == 0 ? null : Refused(faults);
    }

    /// <summary>
    /// One refusal for all of them: a pointer and a text to each field, and in <c>faults</c> the row (from 1), the product and the rule,
    /// so a screen can say it in its own words. A single fault keeps its own code.
    /// </summary>
    private static Error Refused(List<DraftFault> faults)
    {
        var codes = faults.Select(fault => fault.Code ?? "inventory.posting_invalid").Distinct().ToList();
        return new Error(
            codes.Count == 1 ? codes[0] : "inventory.posting_invalid",
            faults.Count == 1
                ? faults[0].Message
                : string.Create(CultureInfo.InvariantCulture, $"{faults.Count} things have to be put right. First: {faults[0].Message}"),
            faults.GroupBy(fault => fault.Field)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)[.. group.Select(fault => fault.Message)]),
            new Dictionary<string, object?>
            {
                ["faults"] = faults.ConvertAll(fault => new Dictionary<string, object?>
                {
                    ["field"] = fault.Field,
                    ["line"] = fault.Line,
                    ["product"] = fault.Product,
                    ["rule"] = fault.Rule,
                }),
            });
    }

    private sealed record DraftFault(
        string Field, string Rule, string Message, string? Code = null, int? Line = null, string? Product = null)
    {
        public static DraftFault OnLine(int index, string field, string rule, string? product, string message, string? code)
        {
            var row = product is null ? $"Line {index + 1}" : $"Line {index + 1}, {product}";
            return new($"/lines/{index}/{field}", rule, $"{row}: {message}", code, index + 1, product);
        }
    }

    private sealed record DraftCompany(DateOnly Today, string TimeZone, Currency Currency);

    private async Task<DraftCompany> DraftCompanyAsync(CancellationToken cancellationToken)
    {
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        var zone = profile?.TimeZone ?? CompanyTime.Utc;
        return new(CompanyTime.Today(clock.UtcNow, zone), zone, profile?.BaseCurrency ?? new Currency("XXX"));
    }

    private static StockDraftSummary Summary(StockDocument draft, int lineCount, decimal total, DraftCompany company)
    {
        var age = Math.Max(0, company.Today.DayNumber - CompanyTime.Today(draft.CreatedAt, company.TimeZone).DayNumber);
        return new(
            draft.Id.Value,
            draft.Kind,
            draft.WarehouseId.Value,
            draft.TargetWarehouseId?.Value,
            draft.SupplierName,
            draft.DocumentDate,
            draft.CreatedAt,
            age,
            age > StockDraftKinds.OldAfterDays,
            draft.EmployeeId,
            draft.EmployeeName,
            draft.DeletionMarked,
            draft.Version,
            lineCount,
            draft.Kind == StockMovementKinds.Receipt ? new Money(total, company.Currency) : null);
    }

    private static StockDraftView View(StockDocument draft, List<StockDocumentDraftLine> lines, DraftCompany company) =>
        new(
            Summary(
                draft,
                lines.Count,
                lines.Sum(line => StockCosting.Round((line.Quantity ?? 0m) * (line.UnitCost ?? 0m), StockCosting.TotalDecimals)),
                company),
            draft.SupplierId,
            draft.SupplierDocumentNumber,
            draft.Comment,
            [
                .. lines.Select(line => new StockDraftLineView(
                    line.Id.Value,
                    line.LineNo,
                    line.ProductId,
                    line.Quantity,
                    line.UnitCost,
                    line.StateId,
                    line.CharacteristicId,
                    line.Characteristic)),
            ]);
}

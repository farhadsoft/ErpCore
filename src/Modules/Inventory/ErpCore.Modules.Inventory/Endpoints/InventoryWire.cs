using System.Text.Json.Serialization;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Endpoints;

/// <summary>
/// Inventory on the wire. Every quantity and cost travels as a decimal string, never as a JSON number: a number is a float to some
/// clients, and an amount must not lose its last digit. The in-process contracts stay <see cref="decimal"/>; this is where they meet
/// JSON, under the same rule the catalog's prices and the metadata API follow.
///
/// Every answer that can carry a cost takes <c>seesCost</c> with no default (ERPCO-398): without
/// <see cref="InventoryPermissions.CostRead"/> a cost, and anything that says something about one, is left out, never written as 0.
/// </summary>
internal static class InventoryWire
{
    /// <summary>
    /// The posting a public route asks for. A source key that starts like one Sales or this module stamps itself is refused: those
    /// forms are reserved (<see cref="MovementSources.SalesKeyPrefix"/>, <see cref="MovementSources.InventoryKeyPrefix"/>).
    /// </summary>
    public static Result<StockPosting> ToPosting(StockPostingBody body, string kind)
    {
        if (ReservedFor(body.SourceKey) is { } message)
        {
            return Result.Failure<StockPosting>(new Error(
                "inventory.source_key_reserved",
                message,
                new Dictionary<string, IReadOnlyList<string>> { ["/sourceKey"] = [message] }));
        }

        var lines = new List<StockPostingLine>();
        foreach (var (index, line) in (body.Lines ?? []).Index())
        {
            if (line is null)
            {
                return Result.Failure<StockPosting>(NoEntry($"/lines/{index}"));
            }

            if (Parse(line.Quantity, "quantity", $"/lines/{index}/quantity", out var quantity) is { } invalidQuantity)
            {
                return Result.Failure<StockPosting>(invalidQuantity);
            }

            // A receipt needs a unit cost and the posting says so; the other kinds ignore one, but a value that is there is still a decimal.
            decimal? unitCost = null;
            if (line.UnitCost is not null)
            {
                if (Parse(line.UnitCost, "unit cost", $"/lines/{index}/unitCost", out var cost) is { } invalidCost)
                {
                    return Result.Failure<StockPosting>(invalidCost);
                }

                unitCost = cost;
            }

            lines.Add(new StockPostingLine(line.ProductId, quantity, unitCost, line.StateId, line.CharacteristicId));
        }

        return Result.Success(new StockPosting(
            kind,
            body.WarehouseId,
            body.TargetWarehouseId,
            lines,
            body.SourceKey,
            body.DocumentDate,
            body.SupplierId,
            Text(body.SupplierDocumentNumber),
            Text(body.Comment)));
    }

    /// <summary>The values typed as text, line by line, an empty one being none. They are not part of the in-process posting.</summary>
    public static IReadOnlyList<string?> Typed(IReadOnlyList<PostingLineBody>? lines) =>
        [.. (lines ?? []).Select(line => Text(line?.Characteristic))];

    /// <summary>A typed text without the spaces around it; an empty one is none.</summary>
    private static string? Text(string? typed) => string.IsNullOrWhiteSpace(typed) ? null : typed.Trim();

    public static Result<CountInput> ToCount(CountBody body)
    {
        var lines = ToCountLines(body.Lines);
        return lines.IsFailure
            ? Result.Failure<CountInput>(lines.Error!)
            : Result.Success(new CountInput(body.WarehouseId, lines.Value));
    }

    /// <summary>The lines of a count; every quantity that is no decimal is named at once.</summary>
    public static Result<IReadOnlyList<CountLineInput>> ToCountLines(IReadOnlyList<CountLineBody>? body)
    {
        var faults = new Dictionary<string, IReadOnlyList<string>>();
        var lines = new List<CountLineInput>();
        foreach (var (index, line) in (body ?? []).Index())
        {
            if (line is null)
            {
                return Result.Failure<IReadOnlyList<CountLineInput>>(NoEntry($"/lines/{index}"));
            }

            if (!DecimalText.TryParse(line.CountedQuantity, out var counted))
            {
                faults[$"/lines/{index}/countedQuantity"] =
                    [$"Line {index + 1}: a counted quantity is a decimal string. Write it with digits and a dot."];
                continue;
            }

            lines.Add(new CountLineInput(line.ProductId, counted, line.Recounted, line.CharacteristicId, Text(line.Characteristic)));
        }

        return faults.Count > 0
            ? Result.Failure<IReadOnlyList<CountLineInput>>(
                new Error("inventory.posting_invalid", string.Join(" ", faults.Values.Select(said => said[0])), faults))
            : Result.Success<IReadOnlyList<CountLineInput>>(lines);
    }

    public static PostingResponse Posting(StockDocumentView posted, bool seesCost) =>
        new(
            posted.Posting.DocumentId,
            [.. posted.Posting.Movements.Select(movement => Movement(movement, seesCost))],
            posted.Number,
            posted.DocumentDate,
            posted.Status,
            // Both warnings say that a cost is 0.
            seesCost ? posted.Warnings : [],
            posted.EmployeeId,
            posted.EmployeeName);

    /// <summary>What was typed so far; every text that is no decimal is named at once.</summary>
    public static Result<StockDraftInput> ToDraft(StockDraftBody body)
    {
        var faults = new Dictionary<string, IReadOnlyList<string>>();
        decimal? Typed(string? text, string what, int index, string field)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            if (DecimalText.TryParse(text, out var value))
            {
                return value;
            }

            faults[$"/lines/{index}/{field}"] = [$"Line {index + 1}: a {what} is a decimal string."];
            return null;
        }

        var lines = new List<StockDraftLineInput>();
        foreach (var (index, line) in (body.Lines ?? []).Index())
        {
            if (line is null)
            {
                return Result.Failure<StockDraftInput>(NoEntry($"/lines/{index}"));
            }

            lines.Add(new StockDraftLineInput(
                line.Id,
                line.ProductId,
                Typed(line.Quantity, "quantity", index, "quantity"),
                Typed(line.UnitCost, "unit cost", index, "unitCost"),
                line.StateId,
                line.CharacteristicId,
                Text(line.Characteristic)));
        }

        return faults.Count > 0
            ? Result.Failure<StockDraftInput>(new Error("inventory.posting_invalid", faults.Values.First()[0], faults))
            : Result.Success(new StockDraftInput(
                body.Kind,
                body.WarehouseId,
                body.TargetWarehouseId,
                body.SupplierId,
                Text(body.SupplierDocumentNumber),
                Text(body.Comment),
                body.EmployeeId,
                lines,
                body.DocumentDate));
    }

    public static StockDraftRowResponse DraftRow(StockDraftSummary draft, bool seesCost) =>
        new(
            draft.Id,
            draft.Kind,
            draft.WarehouseId,
            draft.TargetWarehouseId,
            draft.SupplierName,
            draft.SavedOn,
            draft.CreatedAt,
            draft.AgeDays,
            draft.Old,
            draft.EmployeeId,
            draft.EmployeeName,
            draft.DeletionMarked,
            draft.Version,
            draft.LineCount,
            seesCost && draft.TotalCost is { } cost ? new MoneyResponse(DecimalText.Amount(cost.Amount), cost.Currency.Code) : null);

    /// <summary>A draft. Without the cost right a line says only that a cost is typed, never which.</summary>
    public static StockDraftResponse Draft(StockDraftView draft, bool seesCost) =>
        new(DraftRow(draft.Summary, seesCost))
        {
            SupplierId = draft.SupplierId,
            SupplierDocumentNumber = draft.SupplierDocumentNumber,
            Comment = draft.Comment,
            Lines =
            [
                .. draft.Lines.Select(line => new StockDraftLineResponse(
                    line.Id,
                    line.LineNo,
                    line.ProductId,
                    line.Quantity is { } quantity ? DecimalText.Format(quantity) : null,
                    seesCost && line.UnitCost is { } cost ? DecimalText.Format(cost) : null,
                    line.UnitCost is not null,
                    line.StateId,
                    line.CharacteristicId,
                    line.Characteristic)),
            ],
        };

    private static string? ReservedFor(string? sourceKey) => sourceKey switch
    {
        not null when sourceKey.StartsWith(MovementSources.SalesKeyPrefix, StringComparison.Ordinal) =>
            "A source key that starts with 'sales:' is reserved for sales documents.",
        not null when sourceKey.StartsWith(MovementSources.InventoryKeyPrefix, StringComparison.Ordinal) =>
            "A source key that starts with 'inventory:' is reserved for stock documents the system posts itself.",
        _ => null,
    };

    /// <summary>A row of the document journal. <c>hasZeroCost</c> says something about cost, like the fields of <see cref="Cost"/>.</summary>
    public static DocumentRowResponse DocumentRow(StockDocumentRow row, bool seesCost) =>
        new(
            row.Header.Id,
            row.Header.Kind,
            row.Header.Number,
            row.Header.DocumentDate,
            row.Header.Status,
            row.Header.WarehouseId,
            row.Header.TargetWarehouseId,
            row.Header.Comment,
            row.Header.CancelledAt,
            row.Header.CancelledBy,
            row.Header.ReversalDocumentId,
            row.LineCount,
            seesCost ? row.HasZeroCost : null,
            row.Header.EmployeeId,
            row.Header.EmployeeName,
            row.Header.TransitState,
            row.Transit?.Received,
            row.Transit?.Differed,
            row.Transit is null ? null : [.. row.Transit.Open.Select(line => new OpenLineResponse(
                line.ProductId, DecimalText.Format(line.Quantity), DecimalText.Format(line.GoingBack)))],
            row.Header.SupplierName,
            seesCost && row.TotalCost is { } cost ? new MoneyResponse(DecimalText.Amount(cost.Amount), cost.Currency.Code) : null);

    public static DocumentResponse Document(StockDocumentDetail document, bool seesCost) =>
        new(
            document.Header.Id,
            document.Header.Kind,
            document.Header.Number,
            document.Header.DocumentDate,
            document.Header.Status,
            document.Header.WarehouseId,
            document.Header.TargetWarehouseId,
            document.Header.Comment,
            document.Header.CancelledAt,
            document.Header.CancelledBy,
            document.Header.ReversalDocumentId,
            [.. document.Lines.Select(line => DocumentLine(line, seesCost))],
            document.ReversalLines.Count == 0 ? null : [.. document.ReversalLines.Select(line => DocumentLine(line, seesCost))],
            document.Header.EmployeeId,
            document.Header.EmployeeName,
            document.Header.CancelledEmployeeId,
            document.Header.CancelledEmployeeName,
            document.Header.SupplierName,
            document.Header.SupplierDocumentNumber,
            document.Header.TransitState,
            document.Header.TransitState is null ? null : [.. document.Receipts.Select(receipt => Receipt(receipt, seesCost))],
            document.SalesOrder is { } order ? new DocumentOrderResponse(order.Id, order.Number) : null,
            document.Header.CancelReason);

    private static DocumentLineResponse DocumentLine(StockDocumentLineView line, bool seesCost)
    {
        var (unitCost, totalCost) = Cost(line.UnitCost, line.TotalCost, seesCost);
        return new(
            line.LineNo,
            line.ProductId,
            DecimalText.Format(line.Quantity),
            unitCost,
            totalCost,
            line.StateId,
            line.Open is { } open ? DecimalText.Format(open) : null,
            line.GoingBack is { } goingBack ? DecimalText.Format(goingBack) : null,
            line.CharacteristicId);
    }

    /// <summary>A page of the report. Without the cost right no cost, total or currency is written at all.</summary>
    public static TransferDifferencesResponse Differences(TransferDifferenceList list, bool seesCost)
    {
        MoneyResponse? Cost(decimal? amount) =>
            seesCost && amount is { } value ? new MoneyResponse(DecimalText.Amount(value), list.Currency.Code) : null;

        static string? Quantity(decimal? quantity) => quantity is { } value ? DecimalText.Format(value) : null;

        static DifferenceActionResponse Action(TransferDifferenceAction action) =>
            new(action.Action, action.Date, action.At, action.By);

        return new TransferDifferencesResponse(
            [.. list.Items.Select(row =>
            {
                var difference = row.Difference;
                var figures = difference.Figures;
                return new TransferDifferenceResponse(
                    difference.RowId,
                    row.DocumentId,
                    row.Number,
                    row.SentDate,
                    row.FromWarehouseId,
                    row.ToWarehouseId,
                    difference.LineNo,
                    difference.ProductId,
                    difference.Reasons,
                    difference.Note,
                    Quantity(figures?.Short),
                    Quantity(figures?.Damaged),
                    Quantity(figures?.TakenIn),
                    Quantity(figures?.SentBack),
                    Quantity(figures?.NeverArrived),
                    Quantity(figures?.WrittenOff),
                    difference.WrittenOffOn,
                    Quantity(figures?.StillOpen),
                    Quantity(figures?.GoingBack),
                    Cost(figures?.TakenInCost),
                    Cost(figures?.SentBackCost),
                    Cost(figures?.WrittenOffCost),
                    Cost(figures?.StillOpenCost),
                    Action(difference.Recorded),
                    difference.Last is { } last ? Action(last) : null);
            })],
            list.NextCursor,
            list.Count,
            seesCost ? list.Currency.Code : null,
            Cost(list.WrittenOffCost),
            Cost(list.StillOpenCost));
    }

    private static TransferReceiptResponse Receipt(StockTransferReceiptView receipt, bool seesCost) =>
        new(
            receipt.Id,
            receipt.Kind,
            receipt.Date,
            receipt.RecordedBy,
            receipt.RecordedAt,
            receipt.EmployeeId,
            receipt.EmployeeName,
            receipt.Note,
            [.. receipt.Lines.Select(line => new TransferReceiptLineResponse(
                line.LineNo,
                line.ProductId,
                line.Outcome,
                DecimalText.Format(line.Quantity),
                seesCost ? new MoneyResponse(DecimalText.Amount(line.Cost.Amount), line.Cost.Currency.Code) : null,
                line.Reason,
                line.Note))]);

    /// <summary>What came back, or never arrived. Every listed line names its quantity.</summary>
    public static Result<TransferReturnInput> ToReturn(TransferReturnBody body)
    {
        var lines = new List<TransferReturnLineInput>();
        foreach (var (index, line) in (body.Lines ?? []).Index())
        {
            if (line is null)
            {
                return Result.Failure<TransferReturnInput>(NoEntry($"/lines/{index}"));
            }

            if (Parse(line.Quantity, "quantity", $"/lines/{index}/quantity", out var quantity) is { } invalid)
            {
                return Result.Failure<TransferReturnInput>(invalid);
            }

            lines.Add(new TransferReturnLineInput(line.LineNo, quantity));
        }

        return Result.Success(new TransferReturnInput(lines, body.Note));
    }

    /// <summary>What is written off. A quantity left out is 0, so nothing is written off that was not entered.</summary>
    public static Result<TransferWriteOffInput> ToWriteOff(TransferWriteOffBody body)
    {
        var lines = new List<TransferWriteOffLineInput>();
        foreach (var (index, line) in (body.Lines ?? []).Index())
        {
            if (line is null)
            {
                return Result.Failure<TransferWriteOffInput>(NoEntry($"/lines/{index}"));
            }

            var neverArrived = 0m;
            if (line.NeverArrived is not null && Parse(line.NeverArrived, "quantity", $"/lines/{index}/neverArrived", out neverArrived) is { } invalidNever)
            {
                return Result.Failure<TransferWriteOffInput>(invalidNever);
            }

            var goingBack = 0m;
            if (line.GoingBack is not null && Parse(line.GoingBack, "quantity", $"/lines/{index}/goingBack", out goingBack) is { } invalidBack)
            {
                return Result.Failure<TransferWriteOffInput>(invalidBack);
            }

            lines.Add(new TransferWriteOffLineInput(line.LineNo, neverArrived, goingBack));
        }

        return Result.Success(new TransferWriteOffInput(lines, body.Note));
    }

    /// <summary>
    /// What arrived of a transfer. The good quantity of every line must be written, 0 included: left out, a line would be recorded
    /// as not arrived. The other quantities are 0 when left out.
    /// </summary>
    public static Result<TransferReceiptInput> ToReceipt(TransferReceiptBody body)
    {
        var lines = new List<TransferReceiptLineInput>();
        foreach (var (index, line) in (body.Lines ?? []).Index())
        {
            if (line is null)
            {
                return Result.Failure<TransferReceiptInput>(NoEntry($"/lines/{index}"));
            }

            // What arrives is what was sent: the series is the sent line's.
            if (line.CharacteristicId is not null)
            {
                const string message = "A transfer receipt takes the series from the sent line; it names none.";
                return Result.Failure<TransferReceiptInput>(new Error(
                    "inventory.request_invalid",
                    message,
                    new Dictionary<string, IReadOnlyList<string>> { [$"/lines/{index}/characteristicId"] = [message] }));
            }

            if (Parse(line.Good, "good quantity", $"/lines/{index}/good", out var good) is { } invalidGood)
            {
                return Result.Failure<TransferReceiptInput>(invalidGood);
            }

            var damagedIn = 0m;
            if (line.DamagedIn is not null && Parse(line.DamagedIn, "damaged quantity", $"/lines/{index}/damagedIn", out damagedIn) is { } invalidIn)
            {
                return Result.Failure<TransferReceiptInput>(invalidIn);
            }

            var damagedBack = 0m;
            if (line.DamagedBack is not null && Parse(line.DamagedBack, "damaged quantity", $"/lines/{index}/damagedBack", out damagedBack) is { } invalidBack)
            {
                return Result.Failure<TransferReceiptInput>(invalidBack);
            }

            var extra = 0m;
            if (line.Extra is not null && Parse(line.Extra, "extra quantity", $"/lines/{index}/extra", out extra) is { } invalidExtra)
            {
                return Result.Failure<TransferReceiptInput>(invalidExtra);
            }

            lines.Add(new TransferReceiptLineInput(line.LineNo, good, damagedIn, damagedBack, extra, line.Reason, line.Note));
        }

        var wrongItems = new List<TransferWrongItemInput>();
        foreach (var (index, item) in (body.WrongItems ?? []).Index())
        {
            if (item is null)
            {
                return Result.Failure<TransferReceiptInput>(NoEntry($"/wrongItems/{index}"));
            }

            if (Parse(item.Quantity, "quantity", $"/wrongItems/{index}/quantity", out var quantity) is { } invalid)
            {
                return Result.Failure<TransferReceiptInput>(invalid);
            }

            wrongItems.Add(new TransferWrongItemInput(item.ProductId, quantity, item.Note));
        }

        return Result.Success(new TransferReceiptInput(lines, wrongItems, body.Note));
    }

    /// <summary>The one place that writes the cost of a movement or a document line.</summary>
    private static (string? UnitCost, MoneyResponse? TotalCost) Cost(decimal unitCost, Money totalCost, bool seesCost) =>
        seesCost
            ? (DecimalText.Format(unitCost), new MoneyResponse(DecimalText.Amount(totalCost.Amount), totalCost.Currency.Code))
            : (null, null);

    public static MovementResponse Movement(
        StockMovementDto movement, bool seesCost, string? warehouseName = null, MoveDocument? document = null)
    {
        var (unitCost, totalCost) = Cost(movement.UnitCost, movement.TotalCost, seesCost);
        return new(
            movement.Id,
            movement.DocumentId,
            movement.LineNo,
            movement.Kind,
            movement.WarehouseId,
            movement.ProductId,
            DecimalText.Format(movement.Quantity),
            unitCost,
            totalCost,
            movement.OccurredAt,
            movement.DocumentDate,
            warehouseName,
            movement.StateId,
            movement.CharacteristicId,
            document);
    }

    public static BalanceResponse Balance(StockBalanceDto balance, bool seesCost) =>
        new(
            DecimalText.Format(balance.Quantity),
            seesCost ? DecimalText.Amount(balance.TotalCost.Amount) : null,
            seesCost ? DecimalText.Format(balance.AverageCost.Amount) : null,
            balance.TotalCost.Currency.Code);

    public static StockQuantityResponse StockQuantity(StockQuantityView stock) =>
        new(
            stock.ProductId,
            stock.WarehouseId,
            DecimalText.Format(stock.Quantity),
            stock.Parts is null ? null : [.. stock.Parts.Select(StockPart)],
            stock.SellableQuantity is { } sellable ? DecimalText.Format(sellable) : null);

    public static WarehouseGoodsResponse WarehouseGoods(WarehouseGoodsView goods)
    {
        var stock = StockQuantity(goods.Stock);
        return new(
            stock.ProductId,
            goods.Product.Code,
            goods.Product.Name,
            goods.Product.UnitCode,
            stock.Quantity,
            stock.Parts,
            stock.SellableQuantity);
    }

    private static StockPartResponse StockPart(StockPart part) =>
        new(part.CharacteristicId, part.Characteristic, part.StateId, part.State, part.CanBeSold, DecimalText.Format(part.Quantity));

    public static CharacteristicStockResponse CharacteristicStock(CharacteristicStockView stock) =>
        new(
            stock.ProductId,
            stock.WarehouseId,
            stock.CharacteristicId,
            stock.Characteristic,
            stock.IsActive,
            DecimalText.Format(stock.Quantity));

    public static CountResponse Count(StockCountView count) =>
        new(
            count.Id,
            count.WarehouseId,
            count.Status,
            count.DocumentId,
            count.Number,
            count.DocumentDate,
            [.. count.Lines.Select(line => new CountLineResponse(
                line.Id,
                line.ProductId,
                DecimalText.Format(line.CountedQuantity),
                line.ExpectedQuantity is { } expected ? DecimalText.Format(expected) : null,
                line.ExpectedQuantity is { } known ? DecimalText.Format(line.CountedQuantity - known) : null,
                line.CharacteristicId))],
            count.EmployeeId,
            count.EmployeeName,
            count.Version,
            count.OpenTransfers is { } open ? [.. open.Select(OpenTransfer)] : null);

    public static OpenTransferResponse OpenTransfer(OpenTransferView row) =>
        new(
            row.DocumentId,
            row.Number,
            row.Direction,
            row.OtherWarehouseId,
            row.ProductId,
            DecimalText.Format(row.Quantity),
            DecimalText.Format(row.GoingBack));

    public static UnpostedSalesResponse UnpostedSales(UnpostedSalesInfo unposted) =>
        new(
            unposted.Total,
            [.. unposted.Documents.Select(document => new UnpostedSalesDocumentResponse(
                document.Id,
                document.Kind,
                document.IssueDate,
                document.CustomerId,
                [.. document.Goods.Select(goods => new UnpostedSalesGoodsResponse(goods.ProductId, DecimalText.Format(goods.Quantity)))]))]);

    public static CountSummaryResponse CountSummary(StockCountSummary count) =>
        new(count.Id, count.WarehouseId, count.Status, count.DocumentId, count.CreatedAt, count.PostedAt, count.LineCount, count.Number, count.DocumentDate, count.EmployeeId, count.EmployeeName);

    private static Error NoEntry(string field) =>
        new("inventory.request_invalid", "An entry of a list cannot be null.", new Dictionary<string, IReadOnlyList<string>> { [field] = ["An entry of a list cannot be null."] });

    private static Error? Parse(string? text, string what, string field, out decimal value) =>
        DecimalText.TryParse(text, out value)
            ? null
            : new Error(
                "inventory.posting_invalid",
                $"A {what} is a decimal string.",
                new Dictionary<string, IReadOnlyList<string>> { [field] = [$"A {what} is a decimal string."] });
}

/// <summary>The body of a posting; the kind comes from the route. A quantity and a unit cost are decimal strings.</summary>
internal sealed record StockPostingBody(
    Guid WarehouseId,
    Guid? TargetWarehouseId,
    IReadOnlyList<PostingLineBody>? Lines,
    string? SourceKey,
    Guid? EmployeeId = null,
    DateOnly? DocumentDate = null,
    Guid? SupplierId = null,
    string? SupplierDocumentNumber = null,
    string? Comment = null);

/// <summary>What is about to be counted, asked before the count is posted (decision 148).</summary>
internal sealed record UnpostedSalesBody(Guid WarehouseId, IReadOnlyList<Guid>? ProductIds = null);

internal sealed record UnpostedSalesResponse(int Total, IReadOnlyList<UnpostedSalesDocumentResponse> Documents);

internal sealed record UnpostedSalesDocumentResponse(
    Guid Id, string Kind, DateOnly IssueDate, Guid CustomerId, IReadOnlyList<UnpostedSalesGoodsResponse> Goods);

internal sealed record UnpostedSalesGoodsResponse(Guid ProductId, string Quantity);

/// <summary>
/// The optional body of a count posting: the employee who counted (without one, the signed-in user's own), and the version of the
/// count the caller saw.
/// </summary>
internal sealed record CountPostBody(Guid? EmployeeId, int? Version = null);

/// <summary>
/// One line: <c>characteristicId</c> names a value the product has; a receipt or opening stock may type it as <c>characteristic</c>
/// instead, which adds it when the product does not have it yet.
/// </summary>
internal sealed record PostingLineBody(
    Guid ProductId,
    string? Quantity,
    string? UnitCost,
    Guid? StateId = null,
    Guid? CharacteristicId = null,
    string? Characteristic = null);

/// <summary>
/// A receipt or a transfer saved to go on later. <c>kind</c> is needed on a new one; <c>version</c>, the one the caller opened, on every
/// save after it.
/// </summary>
internal sealed record StockDraftBody(
    string? Kind,
    Guid WarehouseId,
    Guid? TargetWarehouseId = null,
    Guid? SupplierId = null,
    string? SupplierDocumentNumber = null,
    string? Comment = null,
    Guid? EmployeeId = null,
    IReadOnlyList<StockDraftLineBody>? Lines = null,
    int? Version = null,
    DateOnly? DocumentDate = null);

/// <summary>One typed line; <c>id</c> is the line's own as it was read, so that a cost its sender may not see stays.</summary>
internal sealed record StockDraftLineBody(
    Guid ProductId,
    string? Quantity = null,
    string? UnitCost = null,
    Guid? Id = null,
    Guid? StateId = null,
    Guid? CharacteristicId = null,
    string? Characteristic = null);

/// <summary>Posting a draft: the version the caller opened, who does it, and for a receipt its date when it is not today.</summary>
internal sealed record StockDraftPostBody(int? Version, Guid? EmployeeId = null, DateOnly? DocumentDate = null);

internal record StockDraftRowResponse(
    Guid Id,
    string Kind,
    Guid WarehouseId,
    Guid? TargetWarehouseId,
    string? SupplierName,
    DateOnly SavedOn,
    DateTimeOffset CreatedAt,
    int AgeDays,
    bool Old,
    Guid? EmployeeId,
    string? EmployeeName,
    bool DeletionMarked,
    int Version,
    int LineCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MoneyResponse? TotalCost);

/// <summary>The draft itself: what the list shows of it, and the rest.</summary>
internal sealed record StockDraftResponse : StockDraftRowResponse
{
    public StockDraftResponse(StockDraftRowResponse row)
        : base(row)
    {
    }

    public Guid? SupplierId { get; init; }

    public string? SupplierDocumentNumber { get; init; }

    public string? Comment { get; init; }

    public required IReadOnlyList<StockDraftLineResponse> Lines { get; init; }
}

internal sealed record StockDraftLineResponse(
    Guid Id,
    int LineNo,
    Guid ProductId,
    string? Quantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UnitCost,
    bool CostTyped,
    Guid? StateId,
    Guid? CharacteristicId,
    string? Characteristic);

/// <summary>The body of opening stock. Only this body has a date: a receipt, issue or transfer is dated when it is posted.</summary>
internal sealed record OpeningStockBody(Guid WarehouseId, DateOnly? AsOf, IReadOnlyList<PostingLineBody>? Lines, string? SourceKey, Guid? EmployeeId = null);

internal sealed record OpeningCancelBody(Guid? EmployeeId);

/// <summary>The body of a receipt's cancel: why it is cancelled, 1 to 500 characters.</summary>
internal sealed record ReceiptCancelBody(string? Reason);

/// <summary>
/// What arrived of a transfer: every line of the document once, by its <c>lineNo</c>, and the products that were not sent. The
/// employee who received is optional; without one, the signed-in user's own.
/// </summary>
internal sealed record TransferReceiptBody(
    IReadOnlyList<TransferReceiptLineBody>? Lines,
    IReadOnlyList<TransferWrongItemBody>? WrongItems = null,
    string? Note = null,
    Guid? EmployeeId = null);

internal sealed record TransferReceiptLineBody(
    int LineNo,
    string? Good,
    string? DamagedIn = null,
    string? DamagedBack = null,
    string? Extra = null,
    string? Reason = null,
    string? Note = null,
    Guid? CharacteristicId = null);

internal sealed record TransferWrongItemBody(Guid ProductId, string? Quantity, string? Note = null);

/// <summary>
/// The lines of a transfer that came back, or never arrived, each by its <c>lineNo</c>. The employee is optional; without one, the
/// signed-in user's own.
/// </summary>
internal sealed record TransferReturnBody(IReadOnlyList<TransferReturnLineBody>? Lines, string? Note = null, Guid? EmployeeId = null);

internal sealed record TransferReturnLineBody(int LineNo, string? Quantity);

/// <summary>What of a transfer is written off: per line what never arrived and what is going back.</summary>
internal sealed record TransferWriteOffBody(IReadOnlyList<TransferWriteOffLineBody>? Lines, string? Note = null, Guid? EmployeeId = null);

internal sealed record TransferWriteOffLineBody(int LineNo, string? NeverArrived = null, string? GoingBack = null);

/// <summary>The body of a count creation: <c>{"warehouseId":"…","lines":[{"productId":"…","countedQuantity":"7"}]}</c>.</summary>
internal sealed record CountBody(Guid WarehouseId, IReadOnlyList<CountLineBody>? Lines);

internal sealed record CountLineBody(
    Guid ProductId, string? CountedQuantity, bool Recounted = false, Guid? CharacteristicId = null, string? Characteristic = null);

/// <summary>A posted document: its movements, number, date (UTC) and warnings, which are empty when there is nothing to say.</summary>
internal sealed record PostingResponse(
    Guid DocumentId,
    IReadOnlyList<MovementResponse> Movements,
    string Number,
    DateOnly DocumentDate,
    string Status,
    IReadOnlyList<string> Warnings,
    Guid? EmployeeId = null,
    string? EmployeeName = null);

internal sealed record MovementResponse(
    Guid Id,
    Guid DocumentId,
    int LineNo,
    string Kind,
    Guid WarehouseId,
    Guid ProductId,
    string Quantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UnitCost,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MoneyResponse? TotalCost,
    DateTimeOffset OccurredAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? DocumentDate,
    string? WarehouseName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? StateId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CharacteristicId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MoveDocument? Document = null);

/// <summary>A stock document in the journal; <c>number</c> is null on a document older than the numbering.</summary>
internal sealed record DocumentRowResponse(
    Guid Id,
    string Kind,
    string? Number,
    DateOnly DocumentDate,
    string Status,
    Guid WarehouseId,
    Guid? TargetWarehouseId,
    string? Comment,
    DateTimeOffset? CancelledAt,
    Guid? CancelledBy,
    Guid? ReversalDocumentId,
    int LineCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? HasZeroCost,
    Guid? EmployeeId = null,
    string? EmployeeName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TransitState = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Received = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Differed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<OpenLineResponse>? Open = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SupplierName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MoneyResponse? TotalCost = null);

/// <summary>A sent line of a journal row that is still open: what is on the way, and how much of it is going back.</summary>
internal sealed record OpenLineResponse(Guid ProductId, string Quantity, string GoingBack);

/// <summary>
/// One stock document. A receipt names its supplier to everyone who may read it (decision 51), by name only: the id would lead to the
/// contact, which has a right of its own.
/// </summary>
internal sealed record DocumentResponse(
    Guid Id,
    string Kind,
    string? Number,
    DateOnly DocumentDate,
    string Status,
    Guid WarehouseId,
    Guid? TargetWarehouseId,
    string? Comment,
    DateTimeOffset? CancelledAt,
    Guid? CancelledBy,
    Guid? ReversalDocumentId,
    IReadOnlyList<DocumentLineResponse> Lines,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<DocumentLineResponse>? ReversalLines,
    Guid? EmployeeId = null,
    string? EmployeeName = null,
    Guid? CancelledEmployeeId = null,
    string? CancelledEmployeeName = null,
    string? SupplierName = null,
    string? SupplierDocumentNumber = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TransitState = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TransferReceiptResponse>? Receipts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DocumentOrderResponse? SalesOrder = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CancelReason = null);

internal sealed record DocumentOrderResponse(Guid Id, string? Number);

internal sealed record TransferReceiptResponse(
    Guid Id,
    string Kind,
    DateOnly Date,
    Guid? RecordedBy,
    DateTimeOffset RecordedAt,
    Guid EmployeeId,
    string EmployeeName,
    string? Note,
    IReadOnlyList<TransferReceiptLineResponse> Lines);

internal sealed record TransferReceiptLineResponse(
    int? LineNo,
    Guid ProductId,
    string Outcome,
    string Quantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MoneyResponse? Cost,
    string? Reason,
    string? Note);

internal sealed record DocumentLineResponse(
    int LineNo,
    Guid ProductId,
    string Quantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UnitCost,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MoneyResponse? TotalCost,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? StateId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Open = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? GoingBack = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CharacteristicId = null);

/// <summary>A money value on the wire: the amount as a decimal string, then its currency code.</summary>
internal sealed record MoneyResponse(string Amount, string Currency);

internal sealed record BalanceResponse(
    string Quantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TotalCost,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AverageCost,
    string Currency);

/// <summary>One product's quantity in one warehouse; every member with inventory.read sees it, so it never carries a cost.</summary>
internal sealed record StockQuantityResponse(
    Guid ProductId,
    Guid WarehouseId,
    string Quantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<StockPartResponse>? Parts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SellableQuantity);

/// <summary>One product that lies in the asked warehouse; no cost, as <see cref="StockQuantityResponse"/>.</summary>
internal sealed record WarehouseGoodsResponse(
    Guid ProductId,
    string Code,
    string Name,
    string Unit,
    string Quantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<StockPartResponse>? Parts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SellableQuantity);

internal sealed record StockPartResponse(
    Guid? CharacteristicId,
    string? Characteristic,
    Guid? StateId,
    string State,
    bool CanBeSold,
    string Quantity);

internal sealed record CharacteristicStockResponse(
    Guid ProductId,
    Guid WarehouseId,
    Guid CharacteristicId,
    string Characteristic,
    bool IsActive,
    string Quantity);

internal sealed record CountResponse(
    Guid Id,
    Guid WarehouseId,
    string Status,
    Guid? DocumentId,
    string? Number,
    DateOnly? DocumentDate,
    IReadOnlyList<CountLineResponse> Lines,
    Guid? EmployeeId = null,
    string? EmployeeName = null,
    int Version = 1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<OpenTransferResponse>? OpenTransfers = null);

/// <summary>Goods of one product on the way on one transfer; see the open transfers route.</summary>
internal sealed record OpenTransferResponse(
    Guid DocumentId,
    string? Number,
    string Direction,
    Guid OtherWarehouseId,
    Guid ProductId,
    string Quantity,
    string GoingBack);

/// <summary><c>Count</c> and the two totals are of every row the filters leave, not of this page.</summary>
internal sealed record TransferDifferencesResponse(
    IReadOnlyList<TransferDifferenceResponse> Items,
    Guid? NextCursor,
    int Count,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Currency,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MoneyResponse? WrittenOffCost,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MoneyResponse? StillOpenCost);

/// <summary>One row of the report. A row of goods noted as extra has no quantities.</summary>
internal sealed record TransferDifferenceResponse(
    Guid Id,
    Guid DocumentId,
    string Number,
    DateOnly SentDate,
    Guid FromWarehouseId,
    Guid ToWarehouseId,
    int? LineNo,
    Guid ProductId,
    IReadOnlyList<string> Reasons,
    string? Note,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Short,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Damaged,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TakenIn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SentBack,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NeverArrived,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? WrittenOff,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? WrittenOffOn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StillOpen,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? GoingBack,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MoneyResponse? TakenInCost,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MoneyResponse? SentBackCost,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MoneyResponse? WrittenOffCost,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MoneyResponse? StillOpenCost,
    DifferenceActionResponse Recorded,
    DifferenceActionResponse? Last);

internal sealed record DifferenceActionResponse(string Action, DateOnly Date, DateTimeOffset At, string By);

/// <summary>One counted line. The expected quantity and the difference (counted minus expected) are shown once the count is posted.</summary>
internal sealed record CountLineResponse(
    Guid Id,
    Guid ProductId,
    string CountedQuantity,
    string? ExpectedQuantity,
    string? Difference,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CharacteristicId = null);

internal sealed record CountSummaryResponse(
    Guid Id,
    Guid WarehouseId,
    string Status,
    Guid? DocumentId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PostedAt,
    int LineCount,
    string? Number,
    DateOnly? DocumentDate,
    Guid? EmployeeId = null,
    string? EmployeeName = null);

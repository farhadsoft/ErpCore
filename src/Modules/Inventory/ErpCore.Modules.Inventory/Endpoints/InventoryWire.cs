using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Endpoints;

/// <summary>
/// Inventory on the wire. Every quantity and cost travels as a decimal string, never as a JSON number: a number is a float to some
/// clients, and an amount must not lose its last digit. The in-process contracts stay <see cref="decimal"/>; this is where they meet
/// JSON, under the same rule the catalog's prices and the metadata API follow.
/// </summary>
internal static class InventoryWire
{
    /// <summary>
    /// The posting a public route asks for. A source key that starts like Sales' own is refused: that form is reserved
    /// (<see cref="MovementSources.SalesKeyPrefix"/>).
    /// </summary>
    public static Result<StockPosting> ToPosting(StockPostingBody body, string kind)
    {
        if (body.SourceKey?.StartsWith(MovementSources.SalesKeyPrefix, StringComparison.Ordinal) == true)
        {
            const string message = "A source key that starts with 'sales:' is reserved for sales documents.";
            return Result.Failure<StockPosting>(new Error(
                "inventory.source_key_reserved",
                message,
                new Dictionary<string, IReadOnlyList<string>> { ["/sourceKey"] = [message] }));
        }

        var lines = new List<StockPostingLine>();
        foreach (var (index, line) in (body.Lines ?? []).Index())
        {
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

            lines.Add(new StockPostingLine(line.ProductId, quantity, unitCost));
        }

        return Result.Success(new StockPosting(kind, body.WarehouseId, body.TargetWarehouseId, lines, body.SourceKey));
    }

    public static Result<CountInput> ToCount(CountBody body)
    {
        var lines = ToCountLines(body.Lines);
        return lines.IsFailure
            ? Result.Failure<CountInput>(lines.Error!)
            : Result.Success(new CountInput(body.WarehouseId, lines.Value));
    }

    public static Result<IReadOnlyList<CountLineInput>> ToCountLines(IReadOnlyList<CountLineBody>? body)
    {
        var lines = new List<CountLineInput>();
        foreach (var (index, line) in (body ?? []).Index())
        {
            if (Parse(line.CountedQuantity, "counted quantity", $"/lines/{index}/countedQuantity", out var counted) is { } invalid)
            {
                return Result.Failure<IReadOnlyList<CountLineInput>>(invalid);
            }

            lines.Add(new CountLineInput(line.ProductId, counted));
        }

        return Result.Success<IReadOnlyList<CountLineInput>>(lines);
    }

    public static PostingResponse Posting(StockPostingResult posted) =>
        new(posted.DocumentId, [.. posted.Movements.Select(movement => Movement(movement))]);

    public static MovementResponse Movement(StockMovementDto movement, string? warehouseName = null) =>
        new(
            movement.Id,
            movement.DocumentId,
            movement.LineNo,
            movement.Kind,
            movement.WarehouseId,
            movement.ProductId,
            DecimalText.Format(movement.Quantity),
            DecimalText.Format(movement.UnitCost),
            new MoneyResponse(DecimalText.Amount(movement.TotalCost.Amount), movement.TotalCost.Currency.Code),
            movement.OccurredAt,
            warehouseName);

    public static BalanceResponse Balance(StockBalanceDto balance) =>
        new(
            DecimalText.Format(balance.Quantity),
            DecimalText.Amount(balance.TotalCost.Amount),
            DecimalText.Format(balance.AverageCost.Amount),
            balance.TotalCost.Currency.Code);

    public static CountResponse Count(StockCountView count) =>
        new(
            count.Id,
            count.WarehouseId,
            count.Status,
            count.DocumentId,
            [.. count.Lines.Select(line => new CountLineResponse(
                line.Id,
                line.ProductId,
                DecimalText.Format(line.CountedQuantity),
                line.ExpectedQuantity is { } expected ? DecimalText.Format(expected) : null,
                line.ExpectedQuantity is { } known ? DecimalText.Format(line.CountedQuantity - known) : null))]);

    public static CountSummaryResponse CountSummary(StockCountSummary count) =>
        new(count.Id, count.WarehouseId, count.Status, count.DocumentId, count.CreatedAt, count.PostedAt, count.LineCount);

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
    string? SourceKey);

internal sealed record PostingLineBody(Guid ProductId, string? Quantity, string? UnitCost);

/// <summary>The body of a count creation: <c>{"warehouseId":"…","lines":[{"productId":"…","countedQuantity":"7"}]}</c>.</summary>
internal sealed record CountBody(Guid WarehouseId, IReadOnlyList<CountLineBody>? Lines);

internal sealed record CountLineBody(Guid ProductId, string? CountedQuantity);

/// <summary>A posted document: its movements, with the events left to the in-process caller.</summary>
internal sealed record PostingResponse(Guid DocumentId, IReadOnlyList<MovementResponse> Movements);

internal sealed record MovementResponse(
    Guid Id,
    Guid DocumentId,
    int LineNo,
    string Kind,
    Guid WarehouseId,
    Guid ProductId,
    string Quantity,
    string UnitCost,
    MoneyResponse TotalCost,
    DateTimeOffset OccurredAt,
    string? WarehouseName = null);

/// <summary>A money value on the wire: the amount as a decimal string, then its currency code.</summary>
internal sealed record MoneyResponse(string Amount, string Currency);

internal sealed record BalanceResponse(string Quantity, string TotalCost, string AverageCost, string Currency);

internal sealed record CountResponse(
    Guid Id,
    Guid WarehouseId,
    string Status,
    Guid? DocumentId,
    IReadOnlyList<CountLineResponse> Lines);

/// <summary>One counted line. The expected quantity and the difference (counted minus expected) are known once the count is posted.</summary>
internal sealed record CountLineResponse(Guid Id, Guid ProductId, string CountedQuantity, string? ExpectedQuantity, string? Difference);

internal sealed record CountSummaryResponse(
    Guid Id,
    Guid WarehouseId,
    string Status,
    Guid? DocumentId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PostedAt,
    int LineCount);

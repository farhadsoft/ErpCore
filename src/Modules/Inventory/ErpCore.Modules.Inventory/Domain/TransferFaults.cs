using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>
/// The faults of one action on a transfer, gathered so that it is refused with all of them at once (decision 174). The refusal takes
/// the first fault's code, every fault's words and every faulty field.
/// </summary>
internal sealed class TransferFaults
{
    private readonly List<(Error Error, string Sentence)> _faults = [];

    /// <summary>A line as the message names it: its number in the document and, when the caller gave it, the product.</summary>
    public static string At(int lineNo, SentLine line) => line.Product is { } product ? $"Line {lineNo}, {product}" : $"Line {lineNo}";

    public static Error NoSuchLine(int lineNo, int count, string field) =>
        TransferReceiving.Invalid($"The transfer has no line {lineNo}: its lines are numbered from 1 to {count}.", field);

    /// <summary>Adds a fault, if there is one. <paramref name="at"/> goes in front of words that do not say where they are.</summary>
    public void Add(Error? fault, string? at = null)
    {
        if (fault is not null)
        {
            _faults.Add((fault, at is null || fault.Message.StartsWith(at, StringComparison.Ordinal) ? fault.Message : $"{at}: {fault.Message}"));
        }
    }

    public Error? Refusal()
    {
        if (_faults.Count == 0)
        {
            return null;
        }

        var fields = _faults
            .SelectMany(fault => fault.Error.Fields ?? new Dictionary<string, IReadOnlyList<string>>())
            .GroupBy(field => field.Key)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)[.. group.SelectMany(field => field.Value)]);
        return _faults[0].Error with
        {
            Message = string.Join(" ", _faults.Select(fault => fault.Sentence)),
            Fields = fields,
        };
    }
}

using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>
/// The wrong lines of one save of old debts, answered together (decision 174). The answer reads as its first line's refusal does alone,
/// with that line's `line` (from 1); `errors` points at every wrong field. With more than one fault `lineFaults` also says the line, the
/// field and the code of each, so a form words them in the user's language.
/// </summary>
internal sealed class LineFaults
{
    /// <summary>The most lines an endpoint says it cannot read: a save takes no more anyway.</summary>
    public const int MostUnread = 100;

    private readonly List<(int Index, string Field, string Code, string Message, string? CustomerName)> found = [];

    public bool Any => found.Count > 0;

    public int Count => found.Count;

    public void Add(int index, string field, string code, string message, string? customerName = null) =>
        found.Add((index, field, code, message, customerName));

    public Error Refusal()
    {
        // A stable order: the faults of one line stay as they were found.
        var ordered = found.OrderBy(fault => fault.Index).ToList();
        var first = ordered[0];
        var fields = ordered
            .GroupBy(fault => $"/lines/{fault.Index}/{fault.Field}")
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)[.. group.Select(fault => fault.Message)]);
        var extensions = new Dictionary<string, object?> { ["line"] = first.Index + 1 };
        if (first.CustomerName is not null)
        {
            extensions["customerName"] = first.CustomerName;
        }

        if (ordered.Count > 1)
        {
            extensions["lineFaults"] = ordered
                .Select(fault => new { line = fault.Index + 1, field = fault.Field, code = fault.Code, customerName = fault.CustomerName })
                .ToList();
        }

        return new Error(first.Code, first.Message, fields, extensions);
    }
}

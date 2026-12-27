using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Application;

/// <summary>Tells two faults in one answer (decision 174).</summary>
internal static class RefusalMerge
{
    /// <summary>One refusal for two faults of the same payment: the code of the first, and what both say.</summary>
    public static Error Together(Error first, Error second) =>
        first with
        {
            Message = $"{first.Message} {second.Message}",
            Fields = Merged(first.Fields, second.Fields),
            Extensions = Merged(first.Extensions, second.Extensions),
        };

    private static Dictionary<string, TValue> Merged<TValue>(IReadOnlyDictionary<string, TValue>? first, IReadOnlyDictionary<string, TValue>? second) =>
        new((first ?? new Dictionary<string, TValue>()).Concat(second ?? new Dictionary<string, TValue>()));
}

using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Domain;

internal readonly record struct JournalEntryId(Guid Value) : IStronglyTypedId
{
    public static JournalEntryId New() => new(Guid.CreateVersion7());
}

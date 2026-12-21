using ErpCore.SharedKernel;

namespace ErpCore.Contracts.V1;

public sealed record JournalPostingContext(TenantId TenantId, Guid EntryId, DateOnly Date);

/// <summary>Hook invoked when a journal entry is posted.</summary>
public interface IAccountingExtension
{
    string Id { get; }

    Task OnJournalPostingAsync(JournalPostingContext context, CancellationToken cancellationToken);
}

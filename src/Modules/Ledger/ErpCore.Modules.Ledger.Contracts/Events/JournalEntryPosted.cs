using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Contracts;

/// <summary>
/// Published after a journal entry has been posted. <paramref name="ActorUserId"/> is the user whose document the entry derives from,
/// so the trail names a person rather than "the system" wherever one exists.
/// </summary>
public sealed record JournalEntryPosted(Guid EntryId, TenantId TenantId, Guid? ActorUserId) : ICompanyEvent;

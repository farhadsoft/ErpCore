using ErpCore.SharedKernel;

namespace ErpCore.Modules.Parties.Contracts;

/// <summary>Published after a party (customer or supplier) has been created.</summary>
public sealed record PartyCreated(Guid PartyId, TenantId TenantId, bool IsCustomer, bool IsSupplier, Guid? ActorUserId) : ICompanyEvent;

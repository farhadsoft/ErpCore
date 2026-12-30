using System.Data.Common;

namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// What a module must write together with a new company, or not at all: a value that only the sign-up knows and that nothing can
/// repair later. Called by sign-up inside its transaction, with the new company current; the module writes on that transaction's
/// connection. A failure fails the sign-up and leaves nothing behind. What can be done again later belongs in
/// <see cref="ICompanyCreatedHandler"/>.
/// </summary>
public interface ICompanyCreating
{
    Task CreatingAsync(NewCompany company, DbTransaction transaction, CancellationToken cancellationToken);
}

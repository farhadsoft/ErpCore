using System.Data.Common;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// Records "not a VAT payer" for a new company that says so at sign-up (decision 181), from the first day any document can carry, so
/// no document of it gets VAT. A payer needs no row. The row is written in the sign-up's own transaction: the answer is stored
/// nowhere else, and a company without it counts as a payer.
/// </summary>
internal sealed class VatStatusAtSignUp(DbContextOptions<SalesDbContext> options, IClock clock) : ICompanyCreating
{
    /// <summary>The "from the beginning" date of the VAT status dialog.</summary>
    private static readonly DateOnly FromTheBeginning = new(2000, 1, 1);

    public async Task CreatingAsync(NewCompany company, DbTransaction transaction, CancellationToken cancellationToken)
    {
        if (company.IsVatPayer != false)
        {
            return;
        }

        var connection = transaction.Connection ?? throw new ArgumentException("The transaction is not attached to a connection.", nameof(transaction));
        await using var db = new SalesDbContext(options);
        db.Database.SetDbConnection(connection, contextOwnsConnection: false);
        _ = await db.Database.UseTransactionAsync(transaction, cancellationToken)
            ?? throw new ArgumentException("The transaction could not be joined.", nameof(transaction));

        db.VatStatuses.Add(VatStatus.Create(company.Id, FromTheBeginning, isVatPayer: false, clock.UtcNow, recordedBy: null));
        await db.SaveChangesAsync(cancellationToken);
    }
}

using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Sales.Application;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// Records "not a VAT payer" for a new company that says so at sign-up (decision 181), from the first day any document can carry, so
/// no document of it gets VAT. A payer needs no row. Runs in a scope of its own with the new company set before a connection opens.
/// If it fails, the company records its status on the Tax tab of Settings, Company.
/// </summary>
internal sealed class VatStatusAtSignUp(IServiceScopeFactory scopes) : ICompanyCreatedHandler
{
    /// <summary>The "from the beginning" date of the VAT status dialog.</summary>
    private static readonly DateOnly FromTheBeginning = new(2000, 1, 1);

    public async Task HandleAsync(NewCompany company, CancellationToken cancellationToken)
    {
        if (company.IsVatPayer != false)
        {
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = company.Id;
        var recorded = await scope.ServiceProvider.GetRequiredService<IVatStatusService>()
            .RecordAsync(FromTheBeginning, isVatPayer: false, cancellationToken);
        if (recorded.IsFailure)
        {
            throw new InvalidOperationException($"The VAT status was refused: {recorded.Error!.Code}.");
        }
    }
}

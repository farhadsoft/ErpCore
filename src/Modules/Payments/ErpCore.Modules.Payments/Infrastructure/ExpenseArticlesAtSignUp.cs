using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// A new company starts with its five expense articles, those a shop pays from its till already open to shops. A company made
/// earlier keeps what it has: this runs only at sign-up. If it fails, the five are added at the first use, closed to shops, and
/// an administrator opens them.
/// </summary>
internal sealed class ExpenseArticlesAtSignUp(IServiceScopeFactory scopes) : ICompanyCreatedHandler
{
    public async Task HandleAsync(NewCompany company, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = company.Id;
        await scope.ServiceProvider.GetRequiredService<ExpenseArticleService>().AddForNewCompanyAsync(cancellationToken);
    }
}

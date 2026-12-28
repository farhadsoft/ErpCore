using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// Runs <see cref="StandardPriceTypes"/> for one company outside a request of that company, in a scope of its own. The company is set
/// before anything opens a connection, because the connection publishes it to row-level security when it opens. The scope has no user, so
/// the audit rows name the system, and the caller's own company and user are never touched.
/// </summary>
internal sealed class StandardPriceTypesRunner(IServiceScopeFactory scopes) : ICompanyCreatedHandler
{
    public async Task RunAsync(TenantId company, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = company;
        await scope.ServiceProvider.GetRequiredService<StandardPriceTypes>().EnsureAsync(company, cancellationToken);
    }

    /// <summary>A new company gets its price types right after sign-up.</summary>
    public Task HandleAsync(NewCompany company, CancellationToken cancellationToken) => RunAsync(company.Id, cancellationToken);
}

/// <summary>
/// Gives the companies that already existed their standard price types at every start, after the migrations. It also repairs a company
/// whose sign-up step failed. A company that fails is logged and the next one is tried; nothing here stops the application.
/// </summary>
internal sealed partial class StandardPriceTypesStartup(
    IServiceScopeFactory scopes,
    StandardPriceTypesRunner runner,
    ILogger<StandardPriceTypesStartup> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<TenantId> companies;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            companies = await scope.ServiceProvider.GetRequiredService<ITenantDirectory>().ListAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ListFailed(logger, exception);
            return;
        }

        foreach (var company in companies)
        {
            try
            {
                await runner.RunAsync(company, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                CompanyFailed(logger, exception, company.Value);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Error, Message = "The companies could not be listed, so none was checked for the standard price types; the next start tries again.")]
    private static partial void ListFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "The standard price types of company {Company} could not be created; the next start tries again.")]
    private static partial void CompanyFailed(ILogger logger, Exception exception, Guid company);
}

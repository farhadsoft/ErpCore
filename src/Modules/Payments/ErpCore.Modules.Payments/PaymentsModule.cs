using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Endpoints;
using ErpCore.Modules.Payments.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Payments;

public sealed class PaymentsModule : IModule
{
    public string Name => "Payments";

    public void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<PaymentsDbContext>(config);
        services.AddIdempotency<PaymentsDbContext>(config, "payments", "payments");
        services.AddPermissions(PaymentsPermissions.All);
        services.AddScoped<TillReader>();
        services.AddScoped<TillCover>();
        services.AddScoped<AdvanceRegister>();
        services.AddScoped<IPaymentsService, PaymentsService>();
        services.AddScoped<OrderMoneyQuery>();
        services.AddScoped<IOrderMoneyQuery>(provider => provider.GetRequiredService<OrderMoneyQuery>());
        services.AddScoped<IAdvanceApplier, AdvanceApplier>();
        services.AddScoped<IPaymentRecording, PaymentRecording>();
        services.AddScoped<IAdvanceService, AdvanceService>();
        services.AddScoped<IExpenseService, ExpenseService>();
        services.AddScoped<IMoneyMoveService, MoneyMoveService>();
        services.AddScoped<SupplierDebtReader>();
        services.AddScoped<ISupplierDebtQuery>(provider => provider.GetRequiredService<SupplierDebtReader>());
        services.AddScoped<ISupplierPaymentService, SupplierPaymentService>();
        services.AddScoped<ISupplierOpeningDebtService, SupplierOpeningDebtService>();
        services.AddScoped<ExpenseArticleService>();
        services.AddScoped<IExpenseArticleService>(provider => provider.GetRequiredService<ExpenseArticleService>());
        services.AddSingleton<ICompanyCreatedHandler, ExpenseArticlesAtSignUp>();
        services.AddScoped<ReceivableQuery>();
        services.AddScoped<IReceivableQuery>(provider => provider.GetRequiredService<ReceivableQuery>());
        services.AddScoped<IUnpaidRetailQuery, UnpaidRetailQuery>();
        services.AddScoped<ICustomerDebtService, CustomerDebtService>();
        services.AddScoped<IShopDayQuery, ShopDayQuery>();
        services.AddScoped<IMoneySearchQuery, MoneySearchQuery>();
        services.AddScoped<IMoneyStartQuery, MoneyStartQuery>();
        services.AddScoped<IMoneyDayQuery, MoneyDayQuery>();
        services.AddScoped<StartDates>();
        services.AddScoped<IOpeningService, OpeningService>();
        services.AddScoped<IOpeningDebtService, OpeningDebtService>();
        services.AddScoped<ITillService, TillService>();
        services.AddScoped<IJournalDueQuery, PaymentsJournalDue>();
    }

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/payments").MapPayments().MapPaymentsExports().MapExpenses().MapExpenseArticles().MapAdvances().MapTills().MapShopDay().MapMoneyMoves().MapSupplierPayments().MapOpeningDebts().MapCustomerDebts();
}

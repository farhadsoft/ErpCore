using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Import;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Application.DebtFile;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.Modules.Payments.Endpoints;
using ErpCore.Modules.Payments.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
        // The screen of these debts needs the right to see costs, so the audit log asks for it too (ERPCO-816).
        services.AddSingleton(new AuditFieldMask(nameof(SupplierOpeningDebt), [nameof(SupplierOpeningDebt.Amount)], InventoryPermissions.CostRead));
        // A paid receipt's amount divided by its quantity is the cost, and an expense may be a salary: as in their lists (ERPCO-925).
        services.AddSingleton(new AuditFieldMask(nameof(MoneyOut), [nameof(MoneyOut.Amount)], PaymentsPermissions.Out));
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
        services.AddScoped<OpeningAdvanceGiveBacks>();
        services.AddScoped<IOpeningAdvanceGiveBacks>(provider => provider.GetRequiredService<OpeningAdvanceGiveBacks>());
        services.AddScoped<OpeningAdvanceUses>();
        services.AddScoped<IOpeningAdvanceUses>(provider => provider.GetRequiredService<OpeningAdvanceUses>());
        services.AddScoped<IOpeningAdvanceService, OpeningAdvanceService>();
        services.AddScoped<IOpeningDebtImport, OpeningDebtImportService>();
        services.TryAddSingleton<ImportLock>();
        services.TryAddSingleton<ImportSlot>();
        services.AddScoped<ITillService, TillService>();
        services.AddScoped<ITillCountService, TillCountService>();
        services.AddScoped<IMonthEndMoneyQuery, MonthEndMoneyQuery>();
        // What a till held and how much was missing: as the tills themselves (decision 208).
        services.AddSingleton(new AuditFieldMask(nameof(TillCount), [nameof(TillCount.Counted), nameof(TillCount.Expected)], PaymentsPermissions.Out));
        services.AddScoped<IJournalDueQuery, PaymentsJournalDue>();
    }

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/payments").MapPayments().MapPaymentsExports().MapExpenses().MapExpenseArticles().MapAdvances().MapTills().MapTillCounts().MapShopDay().MapMoneyMoves().MapSupplierPayments().MapOpeningDebts().MapOpeningDebtImport().MapOpeningAdvances().MapCustomerDebts().MapMonthEnd();
}

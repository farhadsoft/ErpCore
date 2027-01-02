using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>payments</c>.</summary>
internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options)
    : ModuleDbContext(options, "payments"), IIdempotencyDbContext
{
    // Written out, because migrations read the checks below: a sixth built-in article needs a migration of its own.
    private const string BuiltInCodes = "('rent', 'salary', 'transport', 'utilities', 'other')";

    private const string OriginalRow = " IS NULL AND amount > 0 AND reason IS NULL";

    // The control characters are written out because the answer of [[:cntrl:]] for U+0080 to U+009F depends on the database's locale.
    private const string ReasonLine =
        @"reason IS NOT NULL AND char_length(btrim(reason)) BETWEEN 1 AND 500 AND reason !~ '[\x01-\x1f\x7f-\x9f]'";

    private const string UndoRow = " IS NOT NULL AND amount < 0 AND " + ReasonLine;

    /// <summary>A payment row is negative exactly when it takes another one back, and then it says why on one line.</summary>
    internal const string ReversalCheck = "(reverses_payment_id" + OriginalRow + ") OR (reverses_payment_id" + UndoRow + ")";

    /// <summary>The same rule for a refund row.</summary>
    internal const string RefundReversalCheck = "(reverses_refund_id" + OriginalRow + ") OR (reverses_refund_id" + UndoRow + ")";

    /// <summary>The same rule for an opening debt to a supplier.</summary>
    internal const string SupplierDebtReversalCheck = "(reverses_debt_id" + OriginalRow + ") OR (reverses_debt_id" + UndoRow + ")";

    /// <summary>The same rule for a row of money paid out.</summary>
    internal const string MoneyOutReversalCheck = "(reverses_id" + OriginalRow + ") OR (reverses_id" + UndoRow + ")";

    /// <summary>Money taken on an order says no reason, money given back does, and an undo of either is negative and does.</summary>
    internal const string AdvanceReversalCheck =
        "(reverses_id IS NULL AND amount > 0 AND ((kind = '" + AdvanceKinds.Received + "' AND reason IS NULL) OR (kind = '" + AdvanceKinds.Refund
        + "' AND " + ReasonLine + "))) OR (reverses_id" + UndoRow + ")";

    /// <summary>The rule of a payment row, for advance money used on an invoice.</summary>
    internal const string ApplicationReversalCheck = "(reverses_id" + OriginalRow + ") OR (reverses_id" + UndoRow + ")";

    /// <summary>An opening figure may be zero, and so may the row that takes it back.</summary>
    internal const string OpeningReversalCheck =
        "(reverses_id IS NULL AND amount >= 0 AND reason IS NULL) OR (reverses_id IS NOT NULL AND amount <= 0 AND " + ReasonLine + ")";

    /// <summary>The same rule for a row of an old debt.</summary>
    internal const string DebtReversalCheck = "(reverses_debt_id" + OriginalRow + ") OR (reverses_debt_id" + UndoRow + ")";

    /// <summary>The old number goes into journal texts and files: one line, nothing around it.</summary>
    internal const string DebtNumberCheck =
        @"char_length(old_number) BETWEEN 1 AND 64 AND old_number = btrim(old_number) AND old_number !~ '[\x01-\x1f\x7f-\x9f]'";

    /// <summary>The same rule for an old advance; its number obeys <see cref="DebtNumberCheck"/>.</summary>
    internal const string OpeningAdvanceReversalCheck = "(reverses_id" + OriginalRow + ") OR (reverses_id" + UndoRow + ")";

    internal const string DebtDatesCheck = "document_date < entry_date AND (due_date IS NULL OR due_date >= document_date)";

    /// <summary>The bank belongs to no shop; a till's shop is stored with its name.</summary>
    internal const string OpeningShopCheck =
        "(warehouse_id IS NULL) = (warehouse_name IS NULL) AND (method = '" + PaymentMethods.Cash + "' OR warehouse_id IS NULL)";

    internal const string AdvanceKindCheck = "kind IN ('" + AdvanceKinds.Received + "', '" + AdvanceKinds.Refund + "')";

    /// <summary>The expense rule as <c>AddMoneyOut</c> wrote it. Only that migration, and the way back to it, read this text: never edit it.</summary>
    internal const string ExpenseCheck =
        "kind <> 'expense' OR (category IS NOT NULL AND category IN ('rent', 'salary', 'transport', 'utilities', 'other') "
        + "AND target_warehouse_id IS NULL AND supplier_id IS NULL AND (method = 'cash' OR warehouse_id IS NULL))";

    /// <summary>
    /// An expense names an article, with the article's name unless it is one of the five every company has, and neither a receiving shop
    /// nor a supplier; the bank pays for no single shop. The foreign key says which articles there are.
    /// </summary>
    internal const string ExpenseArticleCheck =
        "kind <> 'expense' OR (category IS NOT NULL AND (category IN " + BuiltInCodes + ") = (category_name IS NULL) "
        + "AND target_warehouse_id IS NULL AND supplier_id IS NULL AND (method = '" + PaymentMethods.Cash + "' OR warehouse_id IS NULL))";

    /// <summary>
    /// Only a transfer has a receiving side, and it is another place than the one the money left: two tills, or a till and the bank. The
    /// bank belongs to no shop on either side.
    /// </summary>
    internal const string MoneyOutTransferCheck =
        "(kind = '" + MoneyOutKinds.Transfer + "') = (target_method IS NOT NULL) "
        + "AND (target_method IS NOT NULL OR target_warehouse_id IS NULL) "
        + "AND (target_method IS NULL OR (target_method IN ('" + PaymentMethods.Cash + "', '" + PaymentMethods.Bank + "') "
        + "AND (target_method = '" + PaymentMethods.Cash + "' OR target_warehouse_id IS NULL) "
        + "AND NOT (method = target_method AND warehouse_id IS NOT DISTINCT FROM target_warehouse_id)))";

    /// <summary>Only an expense names an article and only a payment to a supplier names a supplier; the bank belongs to no shop.</summary>
    internal const string MoneyOutMoveCheck =
        "kind = '" + MoneyOutKinds.Expense + "' OR (category IS NULL AND category_name IS NULL AND (kind = '" + MoneyOutKinds.Supplier + "') = (supplier_id IS NOT NULL) "
        + "AND (method = '" + PaymentMethods.Cash + "' OR warehouse_id IS NULL))";

    internal const string MoneyOutKindCheck =
        "kind IN ('" + MoneyOutKinds.Expense + "', '" + MoneyOutKinds.Transfer + "', '" + MoneyOutKinds.OwnerIn + "', '" + MoneyOutKinds.OwnerOut
        + "', '" + MoneyOutKinds.Supplier + "')";

    /// <summary>One of the five articles has no name of its own; every other article has one, on one line.</summary>
    internal const string ArticleNameCheck =
        "(code IN " + BuiltInCodes + " AND name IS NULL) OR (code NOT IN " + BuiltInCodes
        + @" AND name IS NOT NULL AND char_length(btrim(name)) BETWEEN 1 AND 100 AND name !~ '[\x01-\x1f\x7f-\x9f]')";

    /// <summary>What salaries are paid is never the shops' business.</summary>
    internal const string ArticleForShopsCheck = "NOT (for_shops AND code = 'salary')";

    /// <summary>One name once per company, in any case, retired articles included. On <c>lower(name)</c>, so the migration makes it.</summary>
    internal const string ArticleNameIndex = "ux_expense_articles_name";

    /// <summary>A shop and a supplier are stored with their names or not at all.</summary>
    internal const string MoneyOutNamesCheck =
        "(warehouse_id IS NULL) = (warehouse_name IS NULL) AND (target_warehouse_id IS NULL) = (target_warehouse_name IS NULL) "
        + "AND (supplier_id IS NULL) = (supplier_name IS NULL)";

    /// <summary>A comment is one line with something on it.</summary>
    internal const string CommentCheck =
        @"comment IS NULL OR (char_length(btrim(comment)) BETWEEN 1 AND 500 AND comment !~ '[\x01-\x1f\x7f-\x9f]')";

    /// <summary>An employee is stored with the name or not at all; a row recorded before employees existed has neither.</summary>
    internal const string EmployeeCheck = "(employee_id IS NULL) = (employee_name IS NULL)";

    /// <summary>A payment names the invoice it pays or the old debt it pays, never both and never neither.</summary>
    internal const string PaymentTargetCheck = "num_nonnulls(invoice_id, opening_debt_id) = 1";

    public DbSet<IdempotencyEntry> IdempotencyKeys => Set<IdempotencyEntry>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<Refund> Refunds => Set<Refund>();

    public DbSet<MoneyOut> MoneyOut => Set<MoneyOut>();

    public DbSet<OrderAdvance> OrderAdvances => Set<OrderAdvance>();

    public DbSet<AdvanceApplication> AdvanceApplications => Set<AdvanceApplication>();

    public DbSet<MoneyOpening> MoneyOpenings => Set<MoneyOpening>();

    public DbSet<SupplierOpeningDebt> SupplierOpeningDebts => Set<SupplierOpeningDebt>();

    public DbSet<CustomerOpeningDebt> CustomerOpeningDebts => Set<CustomerOpeningDebt>();

    public DbSet<CustomerOpeningAdvance> CustomerOpeningAdvances => Set<CustomerOpeningAdvance>();

    public DbSet<CompanyMoneyStart> MoneyStarts => Set<CompanyMoneyStart>();

    public DbSet<TillCount> TillCounts => Set<TillCount>();

    public DbSet<TillCountReason> TillCountReasons => Set<TillCountReason>();

    public DbSet<ExpenseArticle> ExpenseArticles => Set<ExpenseArticle>();

    /// <summary>A method added to the list changes this check, so it cannot come without its migration.</summary>
    private static string MethodCheck(IReadOnlyList<string> methods) => $"method IN ('{string.Join("', '", methods)}')";

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Payment>(payment =>
        {
            payment.ToTable("payments", table =>
            {
                table.HasCheckConstraint("ck_payments_reversal", ReversalCheck);
                table.HasCheckConstraint("ck_payments_employee", EmployeeCheck);
                table.HasCheckConstraint("ck_payments_target", PaymentTargetCheck);
            });
            payment.HasKey(entity => entity.Id);
            payment.Property(entity => entity.Method).HasMaxLength(8).IsRequired();
            payment.Property(entity => entity.Amount).HasPrecision(18, 2);
            payment.Property(entity => entity.Currency).HasColumnType("character(3)");
            payment.Property(entity => entity.CreatedAt).IsRequired();
            payment.HasIndex(entity => new { entity.TenantId, entity.InvoiceId })
                .HasDatabaseName("ix_payments_tenant_invoice");
            payment.Property(entity => entity.Reason).HasMaxLength(500);
            payment.Property(entity => entity.EmployeeName).HasMaxLength(100);
            payment.HasIndex(entity => new { entity.TenantId, entity.OpeningDebtId })
                .HasDatabaseName("ix_payments_tenant_debt");
            // The payment list is read newest first, one page at a time.
            payment.HasIndex(entity => new { entity.TenantId, entity.PaymentDate, entity.CreatedAt })
                .HasDatabaseName("ix_payments_tenant_date");

            // ux_payments_link, which an undo is held to, is on generated columns the model does not map: see AddDebtPayments.
            payment.HasIndex(entity => new { entity.TenantId, entity.ReversesPaymentId })
                .IsUnique()
                .HasDatabaseName("ux_payments_one_reversal");
        });
        modelBuilder.Entity<Refund>(refund =>
        {
            refund.ToTable("refunds", table =>
            {
                table.HasCheckConstraint("ck_refunds_reversal", RefundReversalCheck);
                table.HasCheckConstraint("ck_refunds_method", MethodCheck(PaymentMethods.All));
                table.HasCheckConstraint("ck_refunds_employee", EmployeeCheck);
            });
            refund.HasKey(entity => entity.Id);
            refund.Property(entity => entity.Method).HasMaxLength(8).IsRequired();
            refund.Property(entity => entity.Amount).HasPrecision(18, 2);
            refund.Property(entity => entity.Currency).HasColumnType("character(3)");
            refund.Property(entity => entity.CreatedAt).IsRequired();
            refund.HasIndex(entity => new { entity.TenantId, entity.InvoiceId })
                .HasDatabaseName("ix_refunds_tenant_invoice");
            refund.HasIndex(entity => new { entity.TenantId, entity.RefundDate })
                .HasDatabaseName("ix_refunds_tenant_date");
            refund.HasIndex(entity => new { entity.TenantId, entity.Id })
                .IsUnique()
                .HasDatabaseName("ux_refunds_tenant_id");
            refund.Property(entity => entity.Reason).HasMaxLength(500);
            refund.Property(entity => entity.EmployeeName).HasMaxLength(100);
            refund.HasIndex(entity => new { entity.TenantId, entity.Id, entity.InvoiceId, entity.Currency, entity.Method, entity.Amount })
                .IsUnique()
                .HasDatabaseName("ux_refunds_link");
            refund.HasIndex(entity => new { entity.TenantId, entity.ReversesRefundId })
                .IsUnique()
                .HasDatabaseName("ux_refunds_one_reversal");
        });
        modelBuilder.Entity<MoneyOut>(money =>
        {
            money.ToTable("money_out", table =>
            {
                table.HasCheckConstraint("ck_money_out_kind", MoneyOutKindCheck);
                table.HasCheckConstraint("ck_money_out_method", MethodCheck(PaymentMethods.OfExpenses));
                table.HasCheckConstraint("ck_money_out_reversal", MoneyOutReversalCheck);
                table.HasCheckConstraint("ck_money_out_expense", ExpenseArticleCheck);
                table.HasCheckConstraint("ck_money_out_transfer", MoneyOutTransferCheck);
                table.HasCheckConstraint("ck_money_out_move", MoneyOutMoveCheck);
                table.HasCheckConstraint("ck_money_out_names", MoneyOutNamesCheck);
                table.HasCheckConstraint("ck_money_out_comment", CommentCheck);
            });
            money.HasKey(entity => entity.Id);
            money.Property(entity => entity.Kind).HasMaxLength(16).IsRequired();
            money.Property(entity => entity.Category).HasMaxLength(16);
            money.Property(entity => entity.CategoryName).HasMaxLength(100);
            money.HasOne<ExpenseArticle>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.Category })
                .HasPrincipalKey(article => new { article.TenantId, article.Code })
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_money_out_article");
            money.HasIndex(entity => new { entity.TenantId, entity.Category })
                .HasDatabaseName("ix_money_out_tenant_category");
            money.Property(entity => entity.Number).HasMaxLength(64).IsRequired();
            money.Property(entity => entity.Method).HasMaxLength(8).IsRequired();
            money.Property(entity => entity.Amount).HasPrecision(18, 2);
            money.Property(entity => entity.Currency).HasColumnType("character(3)");
            money.Property(entity => entity.WarehouseName).HasMaxLength(200);
            money.Property(entity => entity.TargetMethod).HasMaxLength(8);
            money.Property(entity => entity.TargetWarehouseName).HasMaxLength(200);
            money.Property(entity => entity.SupplierName).HasMaxLength(200);
            money.Property(entity => entity.EmployeeName).HasMaxLength(100).IsRequired();
            money.Property(entity => entity.Comment).HasMaxLength(500);
            money.Property(entity => entity.Reason).HasMaxLength(500);
            money.HasIndex(entity => new { entity.TenantId, entity.Kind, entity.Date })
                .HasDatabaseName("ix_money_out_tenant_kind_date");
            money.HasIndex(entity => new { entity.TenantId, entity.SupplierId })
                .HasFilter("supplier_id IS NOT NULL")
                .HasDatabaseName("ix_money_out_tenant_supplier");
            money.HasIndex(entity => new { entity.TenantId, entity.Id, entity.SupplierId })
                .IsUnique()
                .HasDatabaseName("ux_money_out_supplier_link");
            money.HasIndex(entity => new { entity.TenantId, entity.Number })
                .IsUnique()
                .HasFilter("reverses_id IS NULL")
                .HasDatabaseName("ux_money_out_number");
            money.HasIndex(entity => new { entity.TenantId, entity.Id, entity.Kind, entity.Number, entity.Currency, entity.Method, entity.Amount })
                .IsUnique()
                .HasDatabaseName("ux_money_out_link");
            money.HasIndex(entity => new { entity.TenantId, entity.ReversesId })
                .IsUnique()
                .HasDatabaseName("ux_money_out_one_reversal");
        });
        modelBuilder.Entity<ExpenseArticle>(article =>
        {
            article.ToTable("expense_articles", table =>
            {
                table.HasCheckConstraint("ck_expense_articles_name", ArticleNameCheck);
                table.HasCheckConstraint("ck_expense_articles_for_shops", ArticleForShopsCheck);
            });
            article.HasKey(entity => entity.Id);
            article.HasAlternateKey(entity => new { entity.TenantId, entity.Code }).HasName("uq_expense_articles_code");
            article.Ignore(entity => entity.IsBuiltIn);
            article.Property(entity => entity.Code).HasMaxLength(16).IsRequired();
            article.Property(entity => entity.Name).HasMaxLength(100);
        });
        modelBuilder.Entity<OrderAdvance>(advance =>
        {
            advance.ToTable("order_advances", table =>
            {
                table.HasCheckConstraint("ck_order_advances_kind", AdvanceKindCheck);
                table.HasCheckConstraint("ck_order_advances_method", MethodCheck(PaymentMethods.All));
                table.HasCheckConstraint("ck_order_advances_reversal", AdvanceReversalCheck);
                table.HasCheckConstraint("ck_order_advances_source", "num_nonnulls(order_id, opening_advance_id) = 1");
                table.HasCheckConstraint("ck_order_advances_shop", "(order_warehouse_id IS NULL) = (opening_advance_id IS NOT NULL)");
                table.HasCheckConstraint("ck_order_advances_opening_kind", "opening_advance_id IS NULL OR kind = 'refund'");
            });
            advance.HasKey(entity => entity.Id);
            advance.Property(entity => entity.Kind).HasMaxLength(8).IsRequired();
            advance.Property(entity => entity.Method).HasMaxLength(8).IsRequired();
            advance.Property(entity => entity.Amount).HasPrecision(18, 2);
            advance.Property(entity => entity.Currency).HasColumnType("character(3)");
            advance.Property(entity => entity.Reason).HasMaxLength(500);
            advance.Property(entity => entity.EmployeeName).HasMaxLength(100).IsRequired();
            advance.HasIndex(entity => new { entity.TenantId, entity.OrderId })
                .HasDatabaseName("ix_order_advances_tenant_order");
            advance.HasIndex(entity => new { entity.TenantId, entity.OpeningAdvanceId })
                .HasDatabaseName("ix_order_advances_tenant_opening_advance");
            advance.HasIndex(entity => new { entity.TenantId, entity.Date })
                .HasDatabaseName("ix_order_advances_tenant_date");
            advance.HasIndex(entity => new { entity.TenantId, entity.Id, entity.OrderId, entity.Kind, entity.Currency, entity.Method, entity.Amount })
                .IsUnique()
                .HasDatabaseName("ux_order_advances_link");
            advance.HasIndex(entity => new { entity.TenantId, entity.Id, entity.OpeningAdvanceId, entity.CustomerId, entity.Kind, entity.Currency, entity.Method, entity.Amount })
                .IsUnique()
                .HasDatabaseName("ux_order_advances_opening_link");
            advance.HasIndex(entity => new { entity.TenantId, entity.ReversesId })
                .IsUnique()
                .HasDatabaseName("ux_order_advances_one_reversal");
        });
        modelBuilder.Entity<AdvanceApplication>(application =>
        {
            application.ToTable("advance_applications", table =>
            {
                table.HasCheckConstraint("ck_advance_applications_reversal", ApplicationReversalCheck);
                table.HasCheckConstraint("ck_advance_applications_source", "num_nonnulls(order_id, opening_advance_id) = 1");
                table.HasCheckConstraint("ck_advance_applications_customer", "(customer_id IS NULL) = (opening_advance_id IS NULL)");
            });
            application.HasKey(entity => entity.Id);
            application.Property(entity => entity.Amount).HasPrecision(18, 2);
            application.Property(entity => entity.Currency).HasColumnType("character(3)");
            application.Property(entity => entity.Reason).HasMaxLength(500);
            application.HasIndex(entity => new { entity.TenantId, entity.OrderId })
                .HasDatabaseName("ix_advance_applications_tenant_order");
            application.HasIndex(entity => new { entity.TenantId, entity.OpeningAdvanceId })
                .HasDatabaseName("ix_advance_applications_tenant_opening_advance");

            // An invoice uses its order's money once, at posting. It may use several old advances: what they hold is the limit there.
            application.HasIndex(entity => new { entity.TenantId, entity.InvoiceId })
                .IsUnique()
                .HasFilter("reverses_id IS NULL AND order_id IS NOT NULL")
                .HasDatabaseName("ux_advance_applications_invoice");
            application.HasIndex(entity => new { entity.TenantId, entity.Id, entity.OrderId, entity.InvoiceId, entity.Currency, entity.Amount })
                .IsUnique()
                .HasDatabaseName("ux_advance_applications_link");
            application.HasIndex(entity => new { entity.TenantId, entity.Id, entity.OpeningAdvanceId, entity.CustomerId, entity.InvoiceId, entity.Currency, entity.Amount })
                .IsUnique()
                .HasDatabaseName("ux_advance_applications_opening_link");
            application.HasIndex(entity => new { entity.TenantId, entity.ReversesId })
                .IsUnique()
                .HasDatabaseName("ux_advance_applications_one_reversal");
        });
        modelBuilder.Entity<MoneyOpening>(opening =>
        {
            opening.ToTable("money_openings", table =>
            {
                table.HasCheckConstraint("ck_money_openings_method", MethodCheck(PaymentMethods.OfOpenings));
                table.HasCheckConstraint("ck_money_openings_reversal", OpeningReversalCheck);
                table.HasCheckConstraint("ck_money_openings_shop", OpeningShopCheck);
            });
            opening.HasKey(entity => entity.Id);
            opening.Property(entity => entity.Method).HasMaxLength(8).IsRequired();
            opening.Property(entity => entity.WarehouseName).HasMaxLength(200);
            opening.Property(entity => entity.Amount).HasPrecision(18, 2);
            opening.Property(entity => entity.Currency).HasColumnType("character(3)");
            opening.Property(entity => entity.Reason).HasMaxLength(500);
            opening.HasIndex(entity => new { entity.TenantId, entity.Id, entity.Method, entity.Date, entity.Currency, entity.Amount })
                .IsUnique()
                .HasDatabaseName("ux_money_openings_link");
            opening.HasIndex(entity => new { entity.TenantId, entity.ReversesId })
                .IsUnique()
                .HasDatabaseName("ux_money_openings_one_reversal");
        });
        modelBuilder.Entity<SupplierOpeningDebt>(debt =>
        {
            debt.ToTable("supplier_opening_debts", table =>
                table.HasCheckConstraint("ck_supplier_opening_debts_reversal", SupplierDebtReversalCheck));
            debt.HasKey(entity => entity.Id);
            debt.Property(entity => entity.Amount).HasPrecision(18, 2);
            debt.Property(entity => entity.Currency).HasColumnType("character(3)");
            debt.Property(entity => entity.Reason).HasMaxLength(500);
            debt.HasIndex(entity => new { entity.TenantId, entity.SupplierId })
                .HasDatabaseName("ix_supplier_opening_debts_tenant_supplier");
            debt.HasIndex(entity => new { entity.TenantId, entity.Id, entity.SupplierId, entity.EntryDate, entity.Currency, entity.Amount })
                .IsUnique()
                .HasDatabaseName("ux_supplier_opening_debts_link");
            debt.HasIndex(entity => new { entity.TenantId, entity.ReversesDebtId })
                .IsUnique()
                .HasDatabaseName("ux_supplier_opening_debts_one_reversal");
        });
        modelBuilder.Entity<CustomerOpeningDebt>(debt =>
        {
            debt.ToTable("customer_opening_debts", table =>
            {
                table.HasCheckConstraint("ck_customer_opening_debts_reversal", DebtReversalCheck);
                table.HasCheckConstraint("ck_customer_opening_debts_number", DebtNumberCheck);
                table.HasCheckConstraint("ck_customer_opening_debts_dates", DebtDatesCheck);
            });
            debt.HasKey(entity => entity.Id);
            debt.Property(entity => entity.OldNumber).HasMaxLength(64).IsRequired();
            debt.Property(entity => entity.Amount).HasPrecision(18, 2);
            debt.Property(entity => entity.Currency).HasColumnType("character(3)");
            debt.Property(entity => entity.Reason).HasMaxLength(500);
            debt.HasIndex(entity => new { entity.TenantId, entity.CustomerId })
                .HasDatabaseName("ix_customer_opening_debts_tenant_customer");
            debt.HasIndex(entity => new { entity.TenantId, entity.Id, entity.CustomerId, entity.EntryDate, entity.Currency, entity.Amount })
                .IsUnique()
                .HasDatabaseName("ux_customer_opening_debts_link");
            debt.HasIndex(entity => new { entity.TenantId, entity.Id })
                .IsUnique()
                .HasDatabaseName("ux_customer_opening_debts_tenant_id");
            debt.HasIndex(entity => new { entity.TenantId, entity.ReversesDebtId })
                .IsUnique()
                .HasDatabaseName("ux_customer_opening_debts_one_reversal");
        });
        modelBuilder.Entity<CustomerOpeningAdvance>(advance =>
        {
            advance.ToTable("customer_opening_advances", table =>
            {
                table.HasCheckConstraint("ck_customer_opening_advances_reversal", OpeningAdvanceReversalCheck);
                table.HasCheckConstraint("ck_customer_opening_advances_number", DebtNumberCheck);
                table.HasCheckConstraint("ck_customer_opening_advances_dates", "document_date < entry_date");
            });
            advance.HasKey(entity => entity.Id);
            advance.Property(entity => entity.OldNumber).HasMaxLength(64).IsRequired();
            advance.Property(entity => entity.Amount).HasPrecision(18, 2);
            advance.Property(entity => entity.Currency).HasColumnType("character(3)");
            advance.Property(entity => entity.Reason).HasMaxLength(500);
            advance.HasIndex(entity => new { entity.TenantId, entity.CustomerId })
                .HasDatabaseName("ix_customer_opening_advances_tenant_customer");
            advance.HasIndex(entity => new { entity.TenantId, entity.Id, entity.CustomerId, entity.EntryDate, entity.Currency, entity.Amount })
                .IsUnique()
                .HasDatabaseName("ux_customer_opening_advances_link");
            advance.HasIndex(entity => new { entity.TenantId, entity.Id, entity.CustomerId, entity.Currency })
                .IsUnique()
                .HasDatabaseName("ux_customer_opening_advances_use");
            advance.HasIndex(entity => new { entity.TenantId, entity.ReversesId })
                .IsUnique()
                .HasDatabaseName("ux_customer_opening_advances_one_reversal");
        });
        modelBuilder.Entity<CompanyMoneyStart>(start =>
        {
            start.ToTable("money_starts");
            start.HasKey(entity => entity.Id);
            start.HasIndex(entity => entity.TenantId).IsUnique().HasDatabaseName("ux_money_starts_tenant");
        });
        modelBuilder.Entity<TillCount>(count =>
        {
            count.ToTable("till_counts", table =>
            {
                table.HasCheckConstraint("ck_till_counts_counted", "counted >= 0");
                table.HasCheckConstraint("ck_till_counts_shop", "(warehouse_id IS NULL) = (warehouse_name IS NULL)");
            });
            count.HasKey(entity => entity.Id);
            count.Property(entity => entity.WarehouseName).HasMaxLength(200);
            count.Property(entity => entity.Counted).HasPrecision(18, 2);
            count.Property(entity => entity.Expected).HasPrecision(18, 2);
            count.Property(entity => entity.Currency).HasColumnType("character(3)").IsRequired();
            count.HasIndex(entity => new { entity.TenantId, entity.WarehouseId, entity.Date, entity.CreatedAt })
                .HasDatabaseName("ix_till_counts_tenant_till_date");
            count.HasIndex(entity => new { entity.TenantId, entity.Id })
                .IsUnique()
                .HasDatabaseName("ux_till_counts_tenant_id");
        });
        modelBuilder.Entity<TillCountReason>(reason =>
        {
            // Its link to the count is in the migration, as the links of the money tables are.
            reason.ToTable("till_count_reasons", table => table.HasCheckConstraint("ck_till_count_reasons_reason", ReasonLine));
            reason.HasKey(entity => entity.Id);
            reason.Property(entity => entity.Reason).HasMaxLength(500).IsRequired();
            reason.HasIndex(entity => new { entity.TenantId, entity.CountId })
                .IsUnique()
                .HasDatabaseName("ux_till_count_reasons_one_per_count");
        });
        modelBuilder.MapIdempotencyKeys("idempotency_keys");
    }
}

/// <summary>The context the migration command builds at design time, without a running host.</summary>
internal sealed class PaymentsDesignTimeFactory : ModuleDesignTimeFactory<PaymentsDbContext>;

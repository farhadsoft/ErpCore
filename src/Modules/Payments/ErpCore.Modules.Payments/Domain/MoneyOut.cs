using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Payments.Domain;

/// <summary>The strongly typed id of one row of money paid out (rule 6).</summary>
internal readonly record struct MoneyOutId(Guid Value) : IStronglyTypedId, IComparable<MoneyOutId>
{
    public static MoneyOutId New() => new(Guid.CreateVersion7());

    public int CompareTo(MoneyOutId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}

/// <summary>What a row of <c>payments.money_out</c> is. The table is made for supplier payments, opening balances and transfers as well.</summary>
internal static class MoneyOutKinds
{
    public const string Expense = "expense";
}

/// <summary>
/// Money the company paid out from a till or the bank. It is a financial record, so the table is append-only: a mistake is taken back by a
/// second row that names this one, repeats its number and carries the amount negative.
/// </summary>
internal sealed class MoneyOut : ITenantOwned
{
    private MoneyOut()
    {
    }

    public MoneyOutId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    /// <summary>One of <see cref="MoneyOutKinds"/>.</summary>
    public string Kind { get; private set; } = string.Empty;

    /// <summary>What an expense was for: the code of an <see cref="ExpenseArticle"/>; null on every other kind.</summary>
    public string? Category { get; private set; }

    /// <summary>The article's name as it was then: a rename later never changes it. Null for the five every company has.</summary>
    public string? CategoryName { get; private set; }

    /// <summary>The document number. The row that takes this one back repeats it, so only the numbers of originals are unique.</summary>
    public string Number { get; private set; } = string.Empty;

    public DateOnly Date { get; private set; }

    /// <summary><c>cash</c> from a till, or <c>bank</c>.</summary>
    public string Method { get; private set; } = string.Empty;

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>The shop whose till paid. Null for the bank, and for a company without a warehouse.</summary>
    public Guid? WarehouseId { get; private set; }

    public string? WarehouseName { get; private set; }

    /// <summary>The shop that received a transfer; null on an expense.</summary>
    public Guid? TargetWarehouseId { get; private set; }

    public string? TargetWarehouseName { get; private set; }

    /// <summary>The supplier who was paid; null on an expense.</summary>
    public Guid? SupplierId { get; private set; }

    [PersonalData]
    public string? SupplierName { get; private set; }

    /// <summary>The employee the row is stamped with. A label: a day total counts the signed-in user.</summary>
    public Guid EmployeeId { get; private set; }

    /// <summary>The employee's name as it was then: a rename later never changes it.</summary>
    [PersonalData]
    public string EmployeeName { get; private set; } = string.Empty;

    /// <summary>What the user noted. Free text that may name a person, so the audit trail stores no copy of it.</summary>
    [Sensitive]
    public string? Comment { get; private set; }

    /// <summary>The row this one takes back; null on an original.</summary>
    public MoneyOutId? ReversesId { get; private set; }

    /// <summary>Why the row was taken back. Free text that may name a person, so the audit trail stores no copy of it.</summary>
    [Sensitive]
    public string? Reason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public static MoneyOut Expense(
        TenantId tenantId,
        ExpenseArticle article,
        string number,
        DateOnly date,
        string method,
        Money amount,
        (Guid Id, string Name)? shop,
        (Guid Id, string Name) employee,
        string? comment,
        DateTimeOffset now,
        Guid createdBy) => new()
    {
        Id = MoneyOutId.New(),
        TenantId = tenantId,
        Kind = MoneyOutKinds.Expense,
        Category = article.Code,
        CategoryName = article.Name,
        Number = number,
        Date = date,
        Method = method,
        Amount = amount.Amount,
        Currency = amount.Currency.Code,
        WarehouseId = shop?.Id,
        WarehouseName = shop?.Name,
        EmployeeId = employee.Id,
        EmployeeName = employee.Name,
        Comment = comment,
        CreatedAt = now,
        CreatedBy = createdBy,
    };

    /// <summary>The row that takes this one back: everything it says about the money, with exactly the opposite amount.</summary>
    public MoneyOut Reverse(DateOnly date, string reason, DateTimeOffset now, Guid reversedBy) => new()
    {
        Id = MoneyOutId.New(),
        TenantId = TenantId,
        Kind = Kind,
        Category = Category,
        CategoryName = CategoryName,
        Number = Number,
        Date = date,
        Method = Method,
        Amount = -Amount,
        Currency = Currency,
        WarehouseId = WarehouseId,
        WarehouseName = WarehouseName,
        TargetWarehouseId = TargetWarehouseId,
        TargetWarehouseName = TargetWarehouseName,
        SupplierId = SupplierId,
        SupplierName = SupplierName,
        EmployeeId = EmployeeId,
        EmployeeName = EmployeeName,
        ReversesId = Id,
        Reason = reason,
        CreatedAt = now,
        CreatedBy = reversedBy,
    };
}

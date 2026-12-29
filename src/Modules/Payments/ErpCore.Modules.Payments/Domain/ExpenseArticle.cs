using System.Security.Cryptography;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Domain;

/// <summary>The strongly typed id of an expense article (rule 6).</summary>
internal readonly record struct ExpenseArticleId(Guid Value) : IStronglyTypedId, IComparable<ExpenseArticleId>
{
    public static ExpenseArticleId New() => new(Guid.CreateVersion7());

    public int CompareTo(ExpenseArticleId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}

/// <summary>
/// What an expense can be for. Every company has the five of <see cref="ExpenseCategories"/> and adds its own. An article is retired,
/// never deleted: the expenses recorded on it name its <see cref="Code"/>.
/// </summary>
internal sealed class ExpenseArticle : ITenantOwned
{
    private ExpenseArticle()
    {
    }

    public ExpenseArticleId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    /// <summary>What an expense stores as its category: one of the five, or 16 random characters. It never changes.</summary>
    public string Code { get; private set; } = string.Empty;

    /// <summary>The name the company typed; null for the five, whose names the screen translates.</summary>
    public string? Name { get; private set; }

    /// <summary>False for a retired article: old expenses keep it, new ones cannot take it.</summary>
    public bool Active { get; private set; }

    /// <summary>The administrator lets a shop's own staff record expenses on it. Never true for salaries.</summary>
    public bool ForShops { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Who added it; null for the five.</summary>
    public Guid? CreatedBy { get; private set; }

    public bool IsBuiltIn => ExpenseCategories.All.Contains(Code);

    /// <summary>
    /// The ones of the five a shop pays from its till, open to shops from a new company's first day. Rent and salaries are the
    /// office's to pay and to see, so they stay closed.
    /// </summary>
    public static bool IsOpenInANewCompany(string code) =>
        code is ExpenseCategories.Transport or ExpenseCategories.Utilities or ExpenseCategories.Other;

    public static ExpenseArticle BuiltIn(TenantId tenantId, string code, DateTimeOffset now, bool forShops = false) => new()
    {
        Id = ExpenseArticleId.New(),
        TenantId = tenantId,
        Code = code,
        Active = true,
        ForShops = forShops,
        CreatedAt = now,
    };

    public static ExpenseArticle Own(TenantId tenantId, string name, bool forShops, DateTimeOffset now, Guid createdBy) => new()
    {
        Id = ExpenseArticleId.New(),
        TenantId = tenantId,
        Code = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)),
        Name = name,
        Active = true,
        ForShops = forShops,
        CreatedAt = now,
        CreatedBy = createdBy,
    };

    public void Change(string? name, bool active, bool forShops)
    {
        Name = name;
        Active = active;
        ForShops = forShops;
    }
}

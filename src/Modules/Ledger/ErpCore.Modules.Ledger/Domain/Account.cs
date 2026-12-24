using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Domain;

/// <summary>One account of the chart of accounts: its code is how a document names it, and a company may rename it, never renumber it.</summary>
internal sealed class Account : ITenantOwned
{
    private Account()
    {
        Code = string.Empty;
        Name = string.Empty;
        Type = string.Empty;
    }

    public AccountId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    /// <summary>One of <see cref="AccountTypes"/>.</summary>
    public string Type { get; private set; }

    /// <summary>The parent account's code, where the country's chart is a hierarchy; null for a top-level account.</summary>
    public string? ParentCode { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>
    /// True when the name is no longer the ledger's to change: it was chosen at creation or by a rename, or the one-time rename to
    /// the country's language has passed over it. False only on rows older than the column (or written without it).
    /// </summary>
    public bool NameSettled { get; private set; }

    public static Account Create(TenantId tenantId, string code, string name, string type, string? parentCode, bool isActive) =>
        new()
        {
            Id = AccountId.New(),
            TenantId = tenantId,
            Code = code,
            Name = name,
            Type = type,
            ParentCode = parentCode,
            IsActive = isActive,
            NameSettled = true,
        };

    /// <summary>Sending the same name, as switching an account off or on does, is no choice of a name.</summary>
    public void Rename(string name)
    {
        if (!string.Equals(Name, name, StringComparison.Ordinal))
        {
            Name = name;
            NameSettled = true;
        }
    }

    /// <summary>The one-time rename: an account still carrying the template's English name takes the local one.</summary>
    public void Settle(string english, string local)
    {
        if (string.Equals(Name, english, StringComparison.Ordinal))
        {
            Name = local;
        }

        NameSettled = true;
    }

    public void Activate(bool isActive) => IsActive = isActive;
}

/// <summary>The account types a chart uses.</summary>
internal static class AccountTypes
{
    public const string Asset = "asset";

    public const string Liability = "liability";

    public const string Equity = "equity";

    public const string Revenue = "revenue";

    public const string Expense = "expense";

    public static IReadOnlyList<string> All { get; } = [Asset, Liability, Equity, Revenue, Expense];
}

/// <summary>
/// The account one posting role resolves to for one company. The chart template seeds them; a company overrides a role here, and the
/// optional <c>.<vatRateCode></c> suffix maps one rate to its own account (German 19 % and 7 % VAT, for example).
/// </summary>
internal sealed class AccountRole : ITenantOwned
{
    private AccountRole()
    {
        Role = string.Empty;
        AccountCode = string.Empty;
    }

    public AccountRoleId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string Role { get; private set; }

    public string AccountCode { get; private set; }

    public static AccountRole Create(TenantId tenantId, string role, string accountCode) =>
        new()
        {
            Id = AccountRoleId.New(),
            TenantId = tenantId,
            Role = role,
            AccountCode = accountCode,
        };

    public void MapTo(string accountCode) => AccountCode = accountCode;
}

/// <summary>
/// A posting the ledger refused for a business reason (an unmapped role, an unknown account). The message completes instead of
/// retrying, because a retry cannot fix a mapping; the row is what the accountant fixes the chart from and then retries by hand.
/// </summary>
internal sealed class PostingFailure : ITenantOwned
{
    private PostingFailure()
    {
        SourceType = string.Empty;
        Payload = "{}";
        ErrorCode = string.Empty;
        ErrorMessage = string.Empty;
    }

    public PostingFailureId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string SourceType { get; private set; }

    public Guid SourceEventId { get; private set; }

    /// <summary>The event as it arrived, so a retry can post the same thing after the chart was fixed.</summary>
    public string Payload { get; private set; }

    public string ErrorCode { get; private set; }

    public string ErrorMessage { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public static PostingFailure Create(
        TenantId tenantId,
        string sourceType,
        Guid sourceEventId,
        string payload,
        string errorCode,
        string errorMessage,
        DateTimeOffset occurredAt) =>
        new()
        {
            Id = PostingFailureId.New(),
            TenantId = tenantId,
            SourceType = sourceType,
            SourceEventId = sourceEventId,
            Payload = payload,
            ErrorCode = errorCode,
            ErrorMessage = errorMessage,
            OccurredAt = occurredAt,
        };

    public void Rewrite(string errorCode, string errorMessage) => (ErrorCode, ErrorMessage) = (errorCode, errorMessage);

    public void Resolve(DateTimeOffset now) => ResolvedAt = now;
}

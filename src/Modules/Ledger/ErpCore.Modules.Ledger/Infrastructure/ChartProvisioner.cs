using System.Reflection;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// Brings a company its chart of accounts with its first journal entry: the template of its country, embedded in this assembly, with
/// the roles the posting rules resolve. Until a company has an entry, what the template has and the company lacks is added to what the
/// company already made; nothing it made is changed. It runs inside the posting transaction, so the accounts appear with the entry
/// that needed them and a rollback leaves the chart exactly as it was. An Azerbaijani company's accounts carry the Azerbaijani
/// names; one created before they did is renamed once, at its next posting, where the name is still the template's English.
/// </summary>
internal sealed class ChartProvisioner(LedgerDbContext db, ITenantContext tenant)
{
    public const string InventoryRole = "inventory";

    public const string OpeningBalanceRole = PostingRules.OpeningBalance;

    /// <summary>The code the templates give the opening balances account; it is our code, not one of a ministry's chart.</summary>
    public const string OpeningBalanceCode = "000";

    /// <summary>Tenant country → embedded template file.</summary>
    private static readonly Dictionary<string, string> Templates = new(StringComparer.Ordinal)
    {
        ["PL"] = "pl",
        ["UA"] = "ua",
        ["AZ"] = "az",
        ["DE"] = "de-skr03",
    };

    /// <summary>
    /// Tenant country → the language its accounts are named in. The other templates' names are not checked against an official list,
    /// so those charts stay in English.
    /// </summary>
    private static readonly Dictionary<string, string> Languages = new(StringComparer.Ordinal)
    {
        ["AZ"] = "az",
    };

    /// <summary>
    /// The chart as the rules see it: role → code, and the codes that are active accounts. A company that already has an entry gets each
    /// of <paramref name="requiredRoles"/> it has not mapped, with the template's account, if that account's code is still free.
    /// </summary>
    public async Task<Result<Chart>> LoadAsync(
        string countryCode,
        IReadOnlyList<string> requiredRoles,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<Chart>(new Error("ledger.tenant_required", "The ledger posts inside a company."));
        }

        // Two postings of a fresh company would both add the same accounts, and an account or role written by hand meanwhile would
        // change what the merge has to add. The lock is transaction-scoped, and the posting runs in a transaction.
        await db.LockChartAsync(tenantId, cancellationToken);

        if (!await db.JournalEntries.AnyAsync(cancellationToken))
        {
            if (await MergeAsync(tenantId, countryCode, cancellationToken) is { IsFailure: true } failure)
            {
                return Result.Failure<Chart>(failure.Error!);
            }
        }
        else
        {
            await TopUpAsync(tenantId, countryCode, requiredRoles, cancellationToken);
        }

        await NameOnceAsync(countryCode, cancellationToken);

        var accounts = await db.Accounts.AsNoTracking()
            .Select(account => new { account.Code, account.IsActive })
            .ToListAsync(cancellationToken);
        var roles = await db.AccountRoles.AsNoTracking()
            .Select(role => new { role.Role, role.AccountCode })
            .ToListAsync(cancellationToken);

        return Result.Success(new Chart(
            roles.ToDictionary(role => role.Role, role => role.AccountCode, StringComparer.Ordinal),
            accounts.Where(account => account.IsActive).Select(account => account.Code).ToHashSet(StringComparer.Ordinal),
            Language(countryCode)));
    }

    /// <summary>Adds what <see cref="PlanTopUpAsync"/> finds missing. The caller holds the company's advisory lock.</summary>
    private async Task TopUpAsync(
        TenantId tenantId,
        string countryCode,
        IReadOnlyList<string> requiredRoles,
        CancellationToken cancellationToken)
    {
        var plan = await PlanTopUpAsync(countryCode, requiredRoles, cancellationToken);
        if (plan.Roles.Count == 0)
        {
            return;
        }

        Add(tenantId, plan);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// What a later template version added to a chart already imported. Writes nothing. It only adds: a role the company mapped keeps
    /// its account, and an account that already has the template's code is the company's own, so nothing is mapped to it and the posting
    /// reports the role as unmapped.
    /// </summary>
    public async Task<ChartAdditions> PlanTopUpAsync(
        string countryCode,
        IReadOnlyList<string> requiredRoles,
        CancellationToken cancellationToken)
    {
        if (requiredRoles.Count == 0 || !Templates.TryGetValue(countryCode, out var file))
        {
            return new ChartAdditions([], []);
        }

        var mapped = await db.AccountRoles.AsNoTracking()
            .Where(role => requiredRoles.Contains(role.Role))
            .Select(role => role.Role)
            .ToListAsync(cancellationToken);
        var missing = requiredRoles.Except(mapped, StringComparer.Ordinal).ToList();
        if (missing.Count == 0)
        {
            return new ChartAdditions([], []);
        }

        var template = Template.Read(file, Language(countryCode));
        var accounts = new List<TemplateAccount>();
        var roles = new List<(string Role, string Code)>();
        foreach (var role in missing)
        {
            if (!template.Roles.TryGetValue(role, out var code)
                || await db.Accounts.AnyAsync(account => account.Code == code, cancellationToken))
            {
                continue;
            }

            accounts.Add(template.Accounts.Single(account => account.Code == code));
            roles.Add((role, code));
        }

        return new ChartAdditions(accounts, roles);
    }

    private void Add(TenantId tenantId, ChartAdditions additions)
    {
        foreach (var account in additions.Accounts)
        {
            db.Accounts.Add(Account.Create(tenantId, account.Code, account.Name, account.Type, account.Parent, isActive: true));
        }

        foreach (var (role, code) in additions.Roles)
        {
            db.AccountRoles.Add(AccountRole.Create(tenantId, role, code));
        }
    }

    /// <summary>
    /// Adds what <see cref="PlanMergeAsync"/> finds missing. The caller holds the company's advisory lock.
    /// </summary>
    private async Task<Result> MergeAsync(TenantId tenantId, string countryCode, CancellationToken cancellationToken)
    {
        var plan = await PlanMergeAsync(countryCode, cancellationToken);
        if (plan.IsFailure)
        {
            return Result.Failure(plan.Error!);
        }

        Add(tenantId, plan.Value);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// The template accounts whose code the company has not got, and the template roles it has not mapped. Writes nothing. A role is
    /// mapped only to an account that clearly is the template's: one the merge adds, or one with the template's type and one of its
    /// names.
    /// </summary>
    public async Task<Result<ChartAdditions>> PlanMergeAsync(string countryCode, CancellationToken cancellationToken)
    {
        var existing = await db.Accounts.AsNoTracking()
            .Select(account => new { account.Code, account.Name, account.Type })
            .ToDictionaryAsync(account => account.Code, StringComparer.Ordinal, cancellationToken);
        if (!Templates.TryGetValue(countryCode, out var file))
        {
            // A chart the company made by hand is used as it is; without one there is nothing to post to.
            return existing.Count > 0
                ? Result.Success(new ChartAdditions([], []))
                : Result.Failure<ChartAdditions>(new Error(
                    "ledger.no_chart_template",
                    $"No chart-of-accounts template exists for the country '{countryCode}'."));
        }

        var mapped = await db.AccountRoles.AsNoTracking()
            .Select(role => role.Role)
            .ToListAsync(cancellationToken);

        var template = Template.Read(file, Language(countryCode));
        var added = template.Accounts.Where(account => !existing.ContainsKey(account.Code)).ToList();
        var addedCodes = added.Select(account => account.Code).ToHashSet(StringComparer.Ordinal);

        var clearlyTheTemplates = template.Accounts
            .Where(account => addedCodes.Contains(account.Code)
                || (existing.TryGetValue(account.Code, out var own)
                    && string.Equals(own.Type, account.Type, StringComparison.Ordinal)
                    && account.Names.Contains(own.Name, StringComparer.Ordinal)))
            .Select(account => account.Code)
            .ToHashSet(StringComparer.Ordinal);

        var roles = new List<(string Role, string Code)>();
        foreach (var (role, code) in template.Roles)
        {
            // A rate role ("vat_output.19") wins over its general role, so it would silently undo a company's own general mapping.
            var general = role.Split('.')[0];
            if (mapped.Contains(role, StringComparer.Ordinal)
                || mapped.Contains(general, StringComparer.Ordinal)
                || !clearlyTheTemplates.Contains(code))
            {
                continue;
            }

            roles.Add((role, code));
        }

        return Result.Success(new ChartAdditions(added, roles));
    }

    /// <summary>
    /// Gives the template's local name, once, to each of its accounts not settled yet whose name is still the template's English.
    /// The rows are tracked, so the audit trail shows the change, and the save is part of the posting's transaction.
    /// </summary>
    private async Task NameOnceAsync(string countryCode, CancellationToken cancellationToken)
    {
        if (!Languages.ContainsKey(countryCode) || !Templates.TryGetValue(countryCode, out var file))
        {
            return;
        }

        var template = Template.Read(file, Language(countryCode)).Accounts
            .ToDictionary(account => account.Code, StringComparer.Ordinal);
        var codes = template.Keys.ToList();
        var unsettled = await db.Accounts
            .Where(account => !account.NameSettled && codes.Contains(account.Code))
            .ToListAsync(cancellationToken);
        if (unsettled.Count == 0)
        {
            return;
        }

        foreach (var account in unsettled)
        {
            account.Settle(template[account.Code].English, template[account.Code].Name);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The language of a company's book, by its country; also the language of its new entry texts.</summary>
    internal static string Language(string countryCode) => Languages.GetValueOrDefault(countryCode, "en");

    /// <summary>One embedded template, read as the JSON it is: the ledger needs the codes, the names and the role map.</summary>
    private sealed record Template(IReadOnlyList<TemplateAccount> Accounts, IReadOnlyDictionary<string, string> Roles)
    {
        private static readonly Assembly Assembly = typeof(Template).Assembly;

        public static Template Read(string file, string language)
        {
            using var stream = Assembly.GetManifestResourceStream($"charts/{file}.json")
                ?? throw new InvalidOperationException($"Embedded resource 'charts/{file}.json' is missing from {Assembly.GetName().Name}.");
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;

            var accounts = root.GetProperty("accounts").EnumerateArray()
                .Select(account => new TemplateAccount(
                    account.GetProperty("code").GetString()!,
                    account.GetProperty("name").GetProperty(language).GetString()!,
                    account.GetProperty("name").GetProperty("en").GetString()!,
                    [.. account.GetProperty("name").EnumerateObject().Select(name => name.Value.GetString()!)],
                    account.GetProperty("type").GetString()!,
                    account.TryGetProperty("parent", out var parent) ? parent.GetString() : null))
                .ToList();

            var roles = root.GetProperty("roles").EnumerateObject()
                .ToDictionary(role => role.Name, role => role.Value.GetString()!, StringComparer.Ordinal);

            return new Template(accounts, roles);
        }
    }

    /// <summary>
    /// <c>Name</c> is what the account is created with, in the company's language; <c>Names</c> are all the template knows it by.
    /// </summary>
    public sealed record TemplateAccount(string Code, string Name, string English, IReadOnlyList<string> Names, string Type, string? Parent);

    public sealed record ChartAdditions(IReadOnlyList<TemplateAccount> Accounts, IReadOnlyList<(string Role, string Code)> Roles);
}

using System.Reflection;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// Brings a company its chart of accounts the first time it posts: the template of its country, embedded in this assembly, with the
/// roles the posting rules resolve. It runs inside the posting transaction, so the chart appears with the entry that needed it and a
/// rollback leaves the company without a chart — exactly as it was.
/// </summary>
internal sealed class ChartProvisioner(LedgerDbContext db, ITenantContext tenant)
{
    /// <summary>Tenant country → embedded template file.</summary>
    private static readonly Dictionary<string, string> Templates = new(StringComparer.Ordinal)
    {
        ["PL"] = "pl",
        ["UA"] = "ua",
        ["AZ"] = "az",
        ["DE"] = "de-skr03",
    };

    /// <summary>The chart as the rules see it: role → code, and the codes that are active accounts.</summary>
    public async Task<Result<Chart>> LoadAsync(string countryCode, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<Chart>(new Error("ledger.tenant_required", "The ledger posts inside a company."));
        }

        // Serialise the first posting of a company: two handlers that both see an empty chart would import it twice, and the loser
        // cannot recover inside the aborted transaction its unique violation leaves behind. The lock is transaction-scoped,
        // and the posting runs in a transaction.
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({tenantId.Value.ToString()}))",
            cancellationToken);

        if (!await db.Accounts.AnyAsync(cancellationToken))
        {
            if (await ImportAsync(tenantId, countryCode, cancellationToken) is { IsFailure: true } failure)
            {
                return Result.Failure<Chart>(failure.Error!);
            }
        }

        var accounts = await db.Accounts.AsNoTracking()
            .Select(account => new { account.Code, account.IsActive })
            .ToListAsync(cancellationToken);
        var roles = await db.AccountRoles.AsNoTracking()
            .Select(role => new { role.Role, role.AccountCode })
            .ToListAsync(cancellationToken);

        return Result.Success(new Chart(
            roles.ToDictionary(role => role.Role, role => role.AccountCode, StringComparer.Ordinal),
            accounts.Where(account => account.IsActive).Select(account => account.Code).ToHashSet(StringComparer.Ordinal)));
    }

    private async Task<Result> ImportAsync(TenantId tenantId, string countryCode, CancellationToken cancellationToken)
    {
        if (!Templates.TryGetValue(countryCode, out var file))
        {
            return Result.Failure(new Error(
                "ledger.no_chart_template",
                $"No chart-of-accounts template exists for the country '{countryCode}'."));
        }

        var template = Template.Read(file);
        foreach (var account in template.Accounts)
        {
            db.Accounts.Add(Account.Create(tenantId, account.Code, account.Name, account.Type, account.Parent, isActive: true));
        }

        foreach (var (role, code) in template.Roles)
        {
            db.AccountRoles.Add(AccountRole.Create(tenantId, role, code));
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two postings of a fresh company raced: the other one imported the chart, and that chart is the one to use.
            db.ChangeTracker.Clear();
            return Result.Success();
        }
    }

    /// <summary>One embedded template, read as the JSON it is: the ledger needs the codes, the names and the role map.</summary>
    private sealed record Template(IReadOnlyList<TemplateAccount> Accounts, IReadOnlyDictionary<string, string> Roles)
    {
        private static readonly Assembly Assembly = typeof(Template).Assembly;

        public static Template Read(string file)
        {
            using var stream = Assembly.GetManifestResourceStream($"charts/{file}.json")
                ?? throw new InvalidOperationException($"Embedded resource 'charts/{file}.json' is missing from {Assembly.GetName().Name}.");
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;

            var accounts = root.GetProperty("accounts").EnumerateArray()
                .Select(account => new TemplateAccount(
                    account.GetProperty("code").GetString()!,
                    account.GetProperty("name").GetProperty("en").GetString()!,
                    account.GetProperty("type").GetString()!,
                    account.TryGetProperty("parent", out var parent) ? parent.GetString() : null))
                .ToList();

            var roles = root.GetProperty("roles").EnumerateObject()
                .ToDictionary(role => role.Name, role => role.Value.GetString()!, StringComparer.Ordinal);

            return new Template(accounts, roles);
        }
    }

    private sealed record TemplateAccount(string Code, string Name, string Type, string? Parent);
}

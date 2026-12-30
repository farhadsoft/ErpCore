using System.Globalization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// Gives a company the standard price types it lacks (GH #775): cost, sale and wholesale, named in the language of its book
/// (<see cref="StandardPriceKinds"/>). Safe to run any number of times and at once: the work runs under one lock per company, and
/// everything is read after the lock is held. It never clears or moves a default the company chose, and never gives a new list the name
/// of another one (GH #1269).
/// </summary>
internal sealed class StandardPriceTypes(CatalogDbContext db, ITenantContext tenant, IClock clock, ITenantProfileQuery profiles)
{
    /// <summary>The prefix of the per-company lock key, separate from the VAT settings and the product tree.</summary>
    internal const string LockPrefix = "catalog.prices:";

    private const string DefaultPriceListIndex = "ux_price_lists_tenant_default";

    private const int Attempts = 3;

    public async Task EnsureAsync(TenantId company, CancellationToken cancellationToken)
    {
        if (tenant.Current != company)
        {
            throw new InvalidOperationException("The standard price types are created inside the company they are for.");
        }

        // The usual start finds all three, and takes no lock for that.
        if (await db.PriceLists.CountAsync(list => list.StandardKind != null, cancellationToken) == StandardPriceKinds.All.Count)
        {
            return;
        }

        var profile = await profiles.GetCurrentAsync(cancellationToken)
            ?? throw new InvalidOperationException("The company profile is missing.");

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await AddMissingAsync(company, profile.CountryCode, profile.BaseCurrency.Code, cancellationToken);
                return;
            }
            catch (DbUpdateException exception) when (attempt < Attempts && DefaultTaken(exception))
            {
                // A default list was written meanwhile without this lock; read again, and leave theirs alone.
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task AddMissingAsync(TenantId company, string countryCode, string currency, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({LockPrefix + company.Value}))", cancellationToken);

        var lists = await db.PriceLists.Where(list => list.TenantId == company).ToListAsync(cancellationToken);
        var now = clock.UtcNow;
        foreach (var kind in StandardPriceKinds.All)
        {
            if (lists.Any(list => list.StandardKind == kind.Code))
            {
                continue;
            }

            if (Adoptable(lists, kind, countryCode) is { } own)
            {
                own.BecomeStandard(kind.Code, now);
                continue;
            }

            var isDefault = kind.Code == StandardPriceKinds.Sale && !lists.Any(list => list.IsDefault);
            var list = PriceList.CreateStandard(company, kind.Code, FreeName(lists, kind.NameFor(countryCode)), isDefault, currency, now);
            db.PriceLists.Add(list);
            lists.Add(list);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// The list the company already has under the standard name: its default one, else the oldest. A default list is never taken as the
    /// cost list, because that would hide it from the people who sell by it.
    /// </summary>
    private static PriceList? Adoptable(List<PriceList> lists, StandardPriceKind kind, string countryCode) =>
        lists
            .Where(list => list.StandardKind is null && kind.IsNamed(list.Name, countryCode))
            .Where(list => kind.Code != StandardPriceKinds.Cost || !list.IsDefault)
            .OrderByDescending(list => list.IsDefault)
            .ThenBy(list => list.CreatedAt)
            .ThenBy(list => list.Id.Value)
            .FirstOrDefault();

    /// <summary>
    /// The standard name, or with the first free number after it when another list has it already (a default list named as the cost
    /// list, or the same name in other letters): the price file finds a column by its name, so two lists never share one.
    /// </summary>
    private static string FreeName(List<PriceList> lists, string standard)
    {
        var name = standard;
        for (var number = 2; lists.Any(list => PriceFileReader.SameColumn(list.Name, name)); number++)
        {
            name = $"{standard} {number.ToString(CultureInfo.InvariantCulture)}";
        }

        return name;
    }

    private static bool DefaultTaken(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: DefaultPriceListIndex,
        };
}

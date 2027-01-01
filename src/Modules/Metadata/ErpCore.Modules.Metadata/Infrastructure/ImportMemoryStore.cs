using ErpCore.Infrastructure.Import;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Metadata.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ErpCore.Modules.Metadata.Infrastructure;

/// <summary>The <c>metadata.import_choices</c> table behind every load that asks what a column is.</summary>
internal sealed class ImportMemoryStore(MetadataDbContext db, ITenantContext tenant, IClock clock) : IImportMemory
{
    /// <summary>How many choices of one kind are read, the newest first: far more than the files of a company's old programs hold.</summary>
    private const int MaxRead = 2_000;

    public async Task<ImportMemory> ReadAsync(string kind, CancellationToken cancellationToken) =>
        new(await db.ImportChoices.AsNoTracking()
            .Where(choice => choice.Kind == kind)
            .OrderByDescending(choice => choice.UpdatedAt)
            .ThenBy(choice => choice.Id)
            .Take(MaxRead)
            .Select(choice => new ImportRemembered(choice.Field, choice.Text, choice.Value))
            .ToListAsync(cancellationToken));

    public async Task SaveAsync(string kind, IReadOnlyList<ImportRemembered> choices, CancellationToken cancellationToken)
    {
        if (choices.Count == 0)
        {
            return;
        }

        var tenantId = tenant.Current
            ?? throw new InvalidOperationException("A choice is remembered for a company; the tenant context is empty.");
        var texts = choices.Select(choice => choice.Mark).Distinct().ToArray();
        var known = await db.ImportChoices
            .Where(choice => choice.Kind == kind && texts.Contains(choice.Text))
            .ToListAsync(cancellationToken);
        foreach (var choice in choices)
        {
            if (known.Find(row => row.Field == choice.Field && row.Text == choice.Mark) is { } row)
            {
                row.Change(choice.Value, clock.UtcNow);
            }
            else
            {
                db.ImportChoices.Add(new RememberedImportChoice(tenantId, kind, choice.Field, choice.Mark, choice.Value, clock.UtcNow));
            }
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A colleague matched the same columns at the same moment. Theirs are kept, and this file is read by what came with it.
            db.ChangeTracker.Clear();
        }
    }
}

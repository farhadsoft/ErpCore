using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Ledger.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>ledger</c>: the chart, the append-only journal and the postings the ledger refused.</summary>
internal sealed class LedgerDbContext(DbContextOptions<LedgerDbContext> options) : ModuleDbContext(options, "ledger")
{
    public DbSet<Account> Accounts => Set<Account>();

    public DbSet<AccountRole> AccountRoles => Set<AccountRole>();

    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();

    public DbSet<JournalLineRow> JournalLines => Set<JournalLineRow>();

    public DbSet<AccountDay> AccountDays => Set<AccountDay>();

    public DbSet<SourceDay> SourceDays => Set<SourceDay>();

    public DbSet<PostingFailure> PostingFailures => Set<PostingFailure>();

    /// <summary>
    /// The company's chart lock, held to the end of the current transaction. Everything that writes an account or a role takes it
    /// before it reads: the posting that merges the template and the three chart writes of the API, so none of them decides on rows
    /// another is about to change. Everything that writes the journal holds it too, because the day totals are shared rows.
    /// </summary>
    public Task LockChartAsync(TenantId tenantId, CancellationToken cancellationToken) =>
        Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({tenantId.Value.ToString()}))", cancellationToken);

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Account>(account =>
        {
            account.ToTable("accounts");
            account.HasKey(entity => entity.Id);
            account.Property(entity => entity.Code).HasMaxLength(20).IsRequired();
            account.Property(entity => entity.Name).HasMaxLength(200).IsRequired();
            account.Property(entity => entity.Type).HasMaxLength(16).IsRequired();
            account.Property(entity => entity.ParentCode).HasMaxLength(20);
            account.HasIndex(entity => new { entity.TenantId, entity.Code }).IsUnique().HasDatabaseName("ux_accounts_tenant_code");
        });

        modelBuilder.Entity<AccountRole>(role =>
        {
            role.ToTable("account_roles");
            role.HasKey(entity => entity.Id);
            role.Property(entity => entity.Role).HasMaxLength(40).IsRequired();
            role.Property(entity => entity.AccountCode).HasMaxLength(20).IsRequired();
            role.HasIndex(entity => new { entity.TenantId, entity.Role }).IsUnique().HasDatabaseName("ux_account_roles_tenant_role");
        });

        modelBuilder.Entity<JournalEntry>(entry =>
        {
            entry.ToTable("journal_entries");
            entry.HasKey(entity => entity.Id);
            // The lines are rows of their own (journal_lines); the immutable record is the shape the posting service builds.
            entry.Ignore(entity => entity.Lines);
            entry.Property(entity => entity.Description).HasMaxLength(200).IsRequired();
            entry.Property(entity => entity.SourceType).HasMaxLength(40).IsRequired();

            // A redelivered event finds its entry instead of posting a second one; the service answers success on a conflict.
            entry.HasIndex(entity => new { entity.TenantId, entity.SourceType, entity.SourceEventId })
                .IsUnique()
                .HasDatabaseName("ux_journal_entries_source");

            // "Was this entry reversed?" is asked while a receipt is cancelled: without the index it reads the whole journal.
            entry.HasIndex(entity => new { entity.TenantId, entity.ReversesEntryId })
                .HasFilter("reverses_entry_id IS NOT NULL")
                .HasDatabaseName("ix_journal_entries_reverses");
        });

        modelBuilder.Entity<JournalLineRow>(line =>
        {
            line.ToTable("journal_lines");
            line.HasKey(entity => entity.Id);
            line.Property(entity => entity.AccountCode).HasMaxLength(20).IsRequired();
            line.Property(entity => entity.Debit).HasPrecision(18, 2);
            line.Property(entity => entity.Credit).HasPrecision(18, 2);
            line.Property(entity => entity.Currency).HasColumnType("character(3)").IsRequired();
            line.HasOne<JournalEntry>().WithMany().HasForeignKey(entity => entity.EntryId);
            line.HasIndex(entity => new { entity.EntryId, entity.LineNo }).IsUnique();
        });

        modelBuilder.Entity<AccountDay>(day =>
        {
            day.ToTable("account_days");
            day.HasKey(entity => entity.Id);
            day.Property(entity => entity.Id).HasDefaultValueSql("gen_random_uuid()");
            day.HasIndex(entity => new { entity.TenantId, entity.Date, entity.AccountCode }).IsUnique().HasDatabaseName("ux_account_days_day");
            day.Property(entity => entity.AccountCode).HasMaxLength(20);
            day.Property(entity => entity.Debit).HasPrecision(20, 2);
            day.Property(entity => entity.Credit).HasPrecision(20, 2);
        });

        modelBuilder.Entity<SourceDay>(day =>
        {
            day.ToTable("source_days");
            day.HasKey(entity => entity.Id);
            day.Property(entity => entity.Id).HasDefaultValueSql("gen_random_uuid()");
            day.HasIndex(entity => new { entity.TenantId, entity.Date, entity.SourceType, entity.HasStockLine }).IsUnique().HasDatabaseName("ux_source_days_day");
            day.Property(entity => entity.SourceType).HasMaxLength(40);
            day.Property(entity => entity.Fingerprint).HasPrecision(28, 0);
        });

        modelBuilder.Entity<PostingFailure>(failure =>
        {
            failure.ToTable("posting_failures");
            failure.HasKey(entity => entity.Id);
            failure.Property(entity => entity.SourceType).HasMaxLength(40).IsRequired();
            failure.Property(entity => entity.Payload).HasColumnType("jsonb").IsRequired();
            failure.Property(entity => entity.ErrorCode).HasMaxLength(80).IsRequired();
            failure.Property(entity => entity.ErrorMessage).HasMaxLength(500).IsRequired();
            failure.HasIndex(entity => new { entity.TenantId, entity.SourceType, entity.SourceEventId })
                .IsUnique()
                .HasDatabaseName("ux_posting_failures_source");
        });
    }
}

/// <summary>One journal line as it is stored: the domain's <see cref="JournalLine"/> is immutable and lives on the entry's record.</summary>
internal sealed class JournalLineRow : ITenantOwned
{
    private JournalLineRow()
    {
        AccountCode = string.Empty;
        Currency = "PLN";
    }

    public JournalLineRowId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public JournalEntryId EntryId { get; private set; }

    public int LineNo { get; private set; }

    public string AccountCode { get; private set; }

    public decimal Debit { get; private set; }

    public decimal Credit { get; private set; }

    public string Currency { get; private set; }

    public static JournalLineRow From(TenantId tenantId, JournalEntryId entryId, int lineNo, JournalLine line) =>
        new()
        {
            Id = JournalLineRowId.New(),
            TenantId = tenantId,
            EntryId = entryId,
            LineNo = lineNo,
            AccountCode = line.Account.Value,
            Debit = line.Debit,
            Credit = line.Credit,
            Currency = line.Currency.Code,
        };

    public JournalLine ToLine() => new(new AccountCode(AccountCode), Debit, Credit, new Currency(Currency));
}

internal readonly record struct JournalLineRowId(Guid Value) : IStronglyTypedId
{
    public static JournalLineRowId New() => new(Guid.CreateVersion7());
}

internal sealed class LedgerDesignTimeFactory : ModuleDesignTimeFactory<LedgerDbContext>;

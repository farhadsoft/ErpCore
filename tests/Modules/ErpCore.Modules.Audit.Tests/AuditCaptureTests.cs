using System.ComponentModel.DataAnnotations.Schema;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Audit.Tests;

/// <summary>
/// The redaction order, which is the whole point of the capture: a secret never leaves, a personal value is a placeholder, and an
/// ordinary field keeps both values so the trail is worth reading.
/// </summary>
public sealed class AuditCaptureTests
{
    [Fact]
    public void Secrets_are_starred_personal_values_are_placeholders_and_the_rest_is_kept()
    {
        using var context = new CaptureDbContext();
        var tenant = TenantId.New();
        var entity = new Probe(tenant)
        {
            Secret = "super-secret",
            PasswordHash = "hashed",
            FullName = "Ada Lovelace",
            Note = "first note",
        };
        context.Add(entity);

        var created = Assert.Single(AuditCapture.Collect([.. context.ChangeTracker.Entries()], userId: null, DateTimeOffset.UtcNow, correlationId: null));
        Assert.Equal("Created", created.Action);
        Assert.Equal(tenant.Value, created.TenantId);
        Assert.Equal("***", Value(created, "Secret", old: false));
        Assert.Equal("***", Value(created, "PasswordHash", old: false));
        Assert.Equal("[personal]", Value(created, "FullName", old: false));
        Assert.Equal("first note", Value(created, "Note", old: false));

        // Update: the old and the new value of a secret are both starred, of a personal field both placeholders.
        context.SaveChangesWithoutDatabase();
        context.ChangeTracker.Clear();
        var tracked = context.Attach(entity);
        tracked.Property(nameof(Probe.Secret)).CurrentValue = "another-secret";
        tracked.Property(nameof(Probe.FullName)).CurrentValue = "Ada King";
        tracked.Property(nameof(Probe.Note)).CurrentValue = "second note";

        var updated = Assert.Single(AuditCapture.Collect([.. context.ChangeTracker.Entries()], userId: null, DateTimeOffset.UtcNow, correlationId: null));
        Assert.Equal("Updated", updated.Action);
        Assert.Equal(("***", "***"), (Value(updated, "Secret", old: true), Value(updated, "Secret", old: false)));
        Assert.Equal(("[personal]", "[personal]"), (Value(updated, "FullName", old: true), Value(updated, "FullName", old: false)));
        Assert.Equal(("first note", "second note"), (Value(updated, "Note", old: true), Value(updated, "Note", old: false)));
    }

    [Fact]
    public void A_deleted_row_keeps_its_last_values_as_old_and_has_no_new_ones()
    {
        // A deletion that wrote its values under "new" read as if the row had been created.
        using var context = new CaptureDbContext();
        var entity = new Probe(TenantId.New()) { Secret = "super-secret", FullName = "Ada Lovelace", Note = "last note" };
        context.Add(entity);
        context.SaveChangesWithoutDatabase();
        context.Remove(entity);

        var deleted = Assert.Single(AuditCapture.Collect([.. context.ChangeTracker.Entries()], userId: null, DateTimeOffset.UtcNow, correlationId: null));
        Assert.Equal("Deleted", deleted.Action);
        Assert.Equal("last note", Value(deleted, "Note", old: true));
        Assert.Equal(entity.Id.ToString(), Value(deleted, "Id", old: true));
        Assert.Equal("***", Value(deleted, "Secret", old: true));
        Assert.Equal("[personal]", Value(deleted, "FullName", old: true));
        Assert.All(deleted.Changes, change => Assert.Null(change.New));
    }

    [Fact]
    public void The_normalized_copies_of_a_users_email_and_name_are_personal_like_their_source()
    {
        // ASP.NET Core Identity keeps an upper-cased copy of both, and only the source carries the personal attribute.
        using var context = new CaptureDbContext();
        context.Add(new IdentityUser<Guid>
        {
            Id = Guid.CreateVersion7(),
            UserName = "ada@example.com",
            NormalizedUserName = "ADA@EXAMPLE.COM",
            Email = "ada@example.com",
            NormalizedEmail = "ADA@EXAMPLE.COM",
        });

        var created = Assert.Single(AuditCapture.Collect([.. context.ChangeTracker.Entries()], userId: null, DateTimeOffset.UtcNow, correlationId: null));
        Assert.Equal("[personal]", Value(created, "NormalizedEmail", old: false));
        Assert.Equal("[personal]", Value(created, "NormalizedUserName", old: false));
        Assert.DoesNotContain(created.Changes, change => change.New?.Contains("ada@example.com", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public void An_idempotency_key_is_never_collected()
    {
        // A key row holds the replayed response body; the business row behind it has its own trail.
        using var context = new CaptureDbContext();
        context.Add(IdempotencyEntry.Answered(TenantId.New(), Guid.NewGuid(), "key", "POST /api/payments/payments", 201, "{}", DateTimeOffset.UtcNow));

        Assert.Empty(AuditCapture.Collect([.. context.ChangeTracker.Entries()], userId: null, DateTimeOffset.UtcNow, correlationId: null));
    }

    private static string? Value(AuditRecord record, string field, bool old) =>
        record.Changes.Single(change => change.Field == field) is var change
            ? old ? change.Old : change.New
            : null;

    [Table("probe")]
    private sealed class Probe(TenantId tenantId) : ITenantOwned
    {
        public Guid Id { get; private set; } = Guid.CreateVersion7();

        public TenantId TenantId { get; private set; } = tenantId;

        [Sensitive]
        public string? Secret { get; set; }

        public string? PasswordHash { get; set; }

        [PersonalData]
        public string? FullName { get; set; }

        public string? Note { get; set; }
    }

    private sealed class CaptureDbContext : ModuleDbContext
    {
        public CaptureDbContext()
            : base(new DbContextOptionsBuilder().UseErpPostgres("Host=localhost;Database=capture", typeof(CaptureDbContext)).Options, "probe_schema")
        {
        }

        public DbSet<Probe> Probes => Set<Probe>();

        protected override void ConfigureModel(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Probe>().HasKey(probe => probe.Id);
            modelBuilder.Entity<IdentityUser<Guid>>();
            modelBuilder.MapIdempotencyKeys("idempotency_keys");
        }

        /// <summary>Marks the tracked entries as saved without talking to a database, so the next change looks like an update.</summary>
        public void SaveChangesWithoutDatabase() => ChangeTracker.AcceptAllChanges();
    }
}

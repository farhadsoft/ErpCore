using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Invitations expire. Two nullable columns, <c>expires_at</c> and <c>invitation_nonce</c>, which every pending invitation
    /// must carry (<c>ck_tenant_memberships_invitation</c>), and the guard trigger's invitation rules (<see cref="RlsSql.GuardMemberships"/>).
    /// <para>
    /// A data migration on existing companies: every pending invitation gets an expiry fourteen days after the migration (configuration is
    /// not readable here, so the default is a literal) and a nonce. The guard trigger refuses that update without a company, so it is
    /// disabled for that one statement and enabled again in the same transaction, which the next statement asserts. That needs the table
    /// owner, not a superuser; the owner bypasses row-level security, as <see cref="DatabaseMigrator"/> demands, so every company's rows
    /// are counted and updated.
    /// </para>
    /// Down is lossy: a revoked invitation becomes a disabled membership, which the old status set can express.
    /// </summary>
    internal partial class AddInvitationExpiry : Migration
    {
        private const string Constraint = "ck_tenant_memberships_invitation";

        /// <summary>Fails the migration unless the guard trigger is on again: a partial run must not leave it off.</summary>
        private const string AssertGuardEnabled = """
            DO $guard$
            BEGIN
              IF (SELECT tgenabled FROM pg_trigger
                   WHERE tgrelid = 'identity.tenant_memberships'::regclass AND tgname = 'guard_memberships') IS DISTINCT FROM 'O' THEN
                RAISE EXCEPTION 'identity.tenant_memberships: the trigger guard_memberships is not enabled';
              END IF;
            END $guard$;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("SET LOCAL lock_timeout = '5s';");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "expires_at",
                schema: "identity",
                table: "tenant_memberships",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "invitation_nonce",
                schema: "identity",
                table: "tenant_memberships",
                type: "bytea",
                nullable: true);

            migrationBuilder.Sql(
                """
                DO $backfill$
                DECLARE
                  pending bigint;
                  updated bigint;
                BEGIN
                  SELECT count(*) INTO pending FROM identity.tenant_memberships WHERE status = 'Invited';
                  ALTER TABLE identity.tenant_memberships DISABLE TRIGGER guard_memberships;
                  UPDATE identity.tenant_memberships
                     SET expires_at = statement_timestamp() + interval '14 days',
                         invitation_nonce = uuid_send(gen_random_uuid()) || uuid_send(gen_random_uuid())
                   WHERE status = 'Invited';
                  GET DIAGNOSTICS updated = ROW_COUNT;
                  ALTER TABLE identity.tenant_memberships ENABLE TRIGGER guard_memberships;
                  IF updated <> pending THEN
                    RAISE EXCEPTION 'identity.tenant_memberships: % pending invitations, but % got an expiry', pending, updated;
                  END IF;
                  RAISE NOTICE 'identity.tenant_memberships: % pending invitations now expire in 14 days', updated;
                END $backfill$;
                """);
            migrationBuilder.Sql(AssertGuardEnabled);

            migrationBuilder.Sql(
                $"""
                ALTER TABLE identity.tenant_memberships ADD CONSTRAINT {Constraint}
                  CHECK (status <> 'Invited' OR (expires_at IS NOT NULL AND invitation_nonce IS NOT NULL)) NOT VALID;
                """);
            migrationBuilder.Sql($"ALTER TABLE identity.tenant_memberships VALIDATE CONSTRAINT {Constraint};");

            migrationBuilder.Sql(RlsSql.GuardMemberships("identity", withInvitationRules: true));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("SET LOCAL lock_timeout = '5s';");

            migrationBuilder.Sql(RlsSql.GuardMemberships("identity", withInvitationRules: false));

            migrationBuilder.Sql(
                """
                DO $downgrade$
                DECLARE
                  updated bigint;
                BEGIN
                  ALTER TABLE identity.tenant_memberships DISABLE TRIGGER guard_memberships;
                  UPDATE identity.tenant_memberships SET status = 'Disabled' WHERE status = 'Revoked';
                  GET DIAGNOSTICS updated = ROW_COUNT;
                  ALTER TABLE identity.tenant_memberships ENABLE TRIGGER guard_memberships;
                  RAISE NOTICE 'identity.tenant_memberships: % revoked invitations are now disabled memberships', updated;
                END $downgrade$;
                """);
            migrationBuilder.Sql(AssertGuardEnabled);

            migrationBuilder.Sql($"ALTER TABLE identity.tenant_memberships DROP CONSTRAINT {Constraint};");

            migrationBuilder.DropColumn(
                name: "expires_at",
                schema: "identity",
                table: "tenant_memberships");

            migrationBuilder.DropColumn(
                name: "invitation_nonce",
                schema: "identity",
                table: "tenant_memberships");
        }
    }
}

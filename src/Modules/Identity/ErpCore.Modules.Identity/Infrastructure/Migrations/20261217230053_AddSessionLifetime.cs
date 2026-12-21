using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// The absolute session lifetime (GH #6, T78-08): a company's <c>session_lifetime_hours</c> (default one day, 1 to 720 hours,
    /// held by a check), and on every host session the sign-in time and the absolute end it may not slide past. Additive: existing
    /// companies get the default, and existing sessions count from their creation, so one already older than a day ends at its next
    /// request. No grant changes: <c>tenants</c> and <c>bff_sessions</c> keep the runtime role's privileges.
    /// </summary>
    internal partial class AddSessionLifetime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "session_lifetime_hours",
                schema: "identity",
                table: "tenants",
                type: "integer",
                nullable: false,
                defaultValue: 24);

            migrationBuilder.AddCheckConstraint(
                name: "ck_tenants_session_lifetime_hours",
                schema: "identity",
                table: "tenants",
                sql: "session_lifetime_hours BETWEEN 1 AND 720");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "signed_in_at",
                schema: "identity",
                table: "bff_sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "absolute_expires_at",
                schema: "identity",
                table: "bff_sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE identity.bff_sessions
                SET signed_in_at = created_at,
                    absolute_expires_at = created_at + interval '24 hours',
                    expires_at = LEAST(expires_at, created_at + interval '24 hours');
                """);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "signed_in_at",
                schema: "identity",
                table: "bff_sessions",
                type: "timestamp with time zone",
                nullable: false,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "absolute_expires_at",
                schema: "identity",
                table: "bff_sessions",
                type: "timestamp with time zone",
                nullable: false,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "absolute_expires_at",
                schema: "identity",
                table: "bff_sessions");

            migrationBuilder.DropColumn(
                name: "signed_in_at",
                schema: "identity",
                table: "bff_sessions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_tenants_session_lifetime_hours",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "session_lifetime_hours",
                schema: "identity",
                table: "tenants");
        }
    }
}

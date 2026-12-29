using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Sign-in with a user name (ERPCO-782): a worker's account says which company made it and whether it still has the first
    /// password, a company gets a sign-in code, and two accounts can no longer share an email address. Additive for existing rows.
    /// Rolling back is refused while a worker's account exists: without these columns nobody could tell it from an account that
    /// waits for its email to be confirmed.
    /// </summary>
    internal partial class AddWorkerSignIn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Until now only the application kept addresses apart, so say what is wrong before the unique index refuses.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM identity."AspNetUsers" WHERE normalized_email IS NOT NULL
                               GROUP BY normalized_email HAVING count(*) > 1) THEN
                        RAISE EXCEPTION 'Two accounts in identity."AspNetUsers" share one normalized_email: change or remove one of them, then run the migration again.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropIndex(
                name: "EmailIndex",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.AddColumn<string>(
                name: "sign_in_code",
                schema: "identity",
                table: "tenants",
                type: "character varying(6)",
                maxLength: 6,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "must_change_password",
                schema: "identity",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "password_given_at",
                schema: "identity",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "password_given_by",
                schema: "identity",
                table: "AspNetUsers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "worker_of",
                schema: "identity",
                table: "AspNetUsers",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_tenants_sign_in_code",
                schema: "identity",
                table: "tenants",
                column: "sign_in_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                schema: "identity",
                table: "AspNetUsers",
                column: "normalized_email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_asp_net_users_worker_of",
                schema: "identity",
                table: "AspNetUsers",
                column: "worker_of");

            migrationBuilder.AddForeignKey(
                name: "fk_asp_net_users_tenants_worker_of",
                schema: "identity",
                table: "AspNetUsers",
                column: "worker_of",
                principalSchema: "identity",
                principalTable: "tenants",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM identity."AspNetUsers" WHERE worker_of IS NOT NULL) THEN
                        RAISE EXCEPTION 'Workers who sign in with a user name exist: this migration cannot be rolled back.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_asp_net_users_tenants_worker_of",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.DropIndex(
                name: "ix_tenants_sign_in_code",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropIndex(
                name: "EmailIndex",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.DropIndex(
                name: "ix_asp_net_users_worker_of",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "sign_in_code",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "must_change_password",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "password_given_at",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "password_given_by",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "worker_of",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                schema: "identity",
                table: "AspNetUsers",
                column: "normalized_email");
        }
    }
}

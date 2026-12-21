using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// The host's server-side sessions (GH #6): one row per browser session, keyed by the SHA-256 of the session id the cookie names,
    /// with the ticket as Data Protection ciphertext. Additive: a new table, nothing existing changes. Global like
    /// <c>data_protection_keys</c>: the row is read before any company is known, so <c>tenant_id</c> is an ordinary column and the
    /// table has no tenant policy; the runtime role reads, writes and deletes rows (sign-in, refresh, sign-out, the hourly sweep).
    /// </summary>
    internal partial class AddHostSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bff_sessions",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ticket = table.Column<byte[]>(type: "bytea", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    token_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bff_sessions", x => x.id);
                    table.ForeignKey(
                        name: "fk_bff_sessions_asp_net_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "AspNetUsers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bff_sessions_expires_at",
                schema: "identity",
                table: "bff_sessions",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ix_bff_sessions_user_id_tenant_id",
                schema: "identity",
                table: "bff_sessions",
                columns: new[] { "user_id", "tenant_id" });

            migrationBuilder.Sql(RlsSql.GrantApp("identity", "bff_sessions", TablePrivileges.ReadWrite));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bff_sessions",
                schema: "identity");
        }
    }
}

using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Parties.Infrastructure.Migrations
{
    /// <summary>
    /// The counterparty tree, one tree for customers and suppliers. A new tenant table <c>parties.party_groups</c> (parent,
    /// name) with row-level security and the app grant, and a nullable <c>group_id</c> on <c>parties.parties</c>. Additive: every
    /// existing party has no group, so it sits at the top, under "All". Both tree keys are composite over (tenant_id, id), because a
    /// foreign key check ignores row-level security: a parent and a party's group are always of the row's own company. A group row is
    /// deleted only when empty, and the restricting keys refuse a delete that would orphan a subgroup or a party.
    /// </summary>
    internal partial class AddPartyGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "group_id",
                schema: "parties",
                table: "parties",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "party_groups",
                schema: "parties",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_groups", x => x.id);
                    table.UniqueConstraint("ak_party_groups_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_party_groups_not_own_parent", "parent_id IS NULL OR parent_id <> id");
                    table.ForeignKey(
                        name: "fk_party_groups_party_groups_tenant_id_parent_id",
                        columns: x => new { x.tenant_id, x.parent_id },
                        principalSchema: "parties",
                        principalTable: "party_groups",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_parties_tenant_id_group_id",
                schema: "parties",
                table: "parties",
                columns: new[] { "tenant_id", "group_id" });

            migrationBuilder.CreateIndex(
                name: "ix_party_groups_tenant_id_parent_id",
                schema: "parties",
                table: "party_groups",
                columns: new[] { "tenant_id", "parent_id" });

            migrationBuilder.AddForeignKey(
                name: "fk_parties_party_groups_tenant_id_group_id",
                schema: "parties",
                table: "parties",
                columns: new[] { "tenant_id", "group_id" },
                principalSchema: "parties",
                principalTable: "party_groups",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);

            // A group is removed when empty (DELETE), so the table gets the ordinary read-write grant.
            migrationBuilder.Sql(RlsSql.EnableFor("parties", "party_groups"));
            migrationBuilder.Sql(RlsSql.GrantApp("parties", "party_groups", TablePrivileges.ReadWrite));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_parties_party_groups_tenant_id_group_id",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropTable(
                name: "party_groups",
                schema: "parties");

            migrationBuilder.DropIndex(
                name: "ix_parties_tenant_id_group_id",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "group_id",
                schema: "parties",
                table: "parties");
        }
    }
}

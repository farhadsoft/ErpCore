﻿using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Metadata.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class AddEntityOverlays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "metadata");

            migrationBuilder.CreateTable(
                name: "entity_overlay_heads",
                schema: "metadata",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entity = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    active_version = table.Column<int>(type: "integer", nullable: false),
                    latest_version = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_entity_overlay_heads", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "entity_overlays",
                schema: "metadata",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entity = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    based_on = table.Column<int>(type: "integer", nullable: false),
                    document = table.Column<string>(type: "jsonb", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_entity_overlays", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_entity_overlay_heads_tenant_id_entity",
                schema: "metadata",
                table: "entity_overlay_heads",
                columns: new[] { "tenant_id", "entity" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_entity_overlays_tenant_id_entity_created_at",
                schema: "metadata",
                table: "entity_overlays",
                columns: new[] { "tenant_id", "entity", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_entity_overlays_tenant_id_entity_version",
                schema: "metadata",
                table: "entity_overlays",
                columns: new[] { "tenant_id", "entity", "version" },
                unique: true);

            // An overlay version is written once: the runtime role may insert and read, nobody may change or delete one.
            migrationBuilder.Sql(RlsSql.EnableFor("metadata", "entity_overlays"));
            migrationBuilder.Sql(RlsSql.GrantApp("metadata", "entity_overlays", TablePrivileges.AppendOnly));
            migrationBuilder.Sql(RlsSql.PreventMutation("metadata", "entity_overlays"));
            // The head moves between versions (it is updated), and is never deleted: a rolled back entity keeps its history.
            migrationBuilder.Sql(RlsSql.EnableFor("metadata", "entity_overlay_heads"));
            migrationBuilder.Sql(RlsSql.GrantApp("metadata", "entity_overlay_heads", TablePrivileges.NoDelete));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "entity_overlay_heads",
                schema: "metadata");

            migrationBuilder.DropTable(
                name: "entity_overlays",
                schema: "metadata");
        }
    }
}

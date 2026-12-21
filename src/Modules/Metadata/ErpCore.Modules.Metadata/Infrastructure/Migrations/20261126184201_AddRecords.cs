﻿using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Metadata.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class AddRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "records",
                schema: "metadata",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entity = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    data = table.Column<string>(type: "jsonb", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_records", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_records_tenant_id_entity_id",
                schema: "metadata",
                table: "records",
                columns: new[] { "tenant_id", "entity", "id" });

            // Containment (data @> '{"x": value}') is what a list filter uses; jsonb_path_ops is the operator class that indexes it.
            migrationBuilder.Sql(JsonbSql.GinIndex("metadata", "records", "data"));

            // A record is archived through its data, never deleted: the runtime role may read, insert and update, nothing else.
            migrationBuilder.Sql(RlsSql.EnableFor("metadata", "records"));
            migrationBuilder.Sql(RlsSql.GrantApp("metadata", "records", TablePrivileges.NoDelete));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "records",
                schema: "metadata");
        }
    }
}

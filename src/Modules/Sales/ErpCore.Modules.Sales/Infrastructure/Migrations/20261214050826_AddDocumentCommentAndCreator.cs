using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// Orders and invoices gain a free-text comment (at most 1000 characters) and the user who created them. Nullable, no
    /// backfill: posted invoices are immutable (sales.guard_invoice) and the creator of an older document is unknown, so both stay blank.
    /// No new table, so row-level security is unchanged (the columns sit on RLS-protected tables). Rolling back drops both columns and
    /// with them every comment and creator.
    /// </summary>
    internal partial class AddDocumentCommentAndCreator : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "comment",
                schema: "sales",
                table: "orders",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "created_by",
                schema: "sales",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "comment",
                schema: "sales",
                table: "invoices",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "created_by",
                schema: "sales",
                table: "invoices",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "comment",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "created_by",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "comment",
                schema: "sales",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "created_by",
                schema: "sales",
                table: "invoices");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Ledger.Infrastructure.Migrations
{
    /// <summary>
    /// An account remembers that its name is settled, so the one-time rename of a chart to its country's language passes over it once
    /// only. Existing rows start unsettled: each is looked at by the company's next posting. No new table, so row-level security is
    /// unchanged. Rolling back drops the column, and applying it again lets the one-time rename run again, over a name a user set
    /// back to the template's English too.
    /// </summary>
    internal partial class AddAccountNameSettled : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "name_settled",
                schema: "ledger",
                table: "accounts",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "name_settled",
                schema: "ledger",
                table: "accounts");
        }
    }
}

using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Numbering.Infrastructure.Migrations
{
    /// <summary>
    /// The code formats of the catalogs (GH #771): the table <c>numbering.series_formats</c>, and a check on the year of a counter. Year 0
    /// is the counter of a format without a year part. No company gets a row here: until it saves a format, the default of the owning
    /// module applies.
    /// </summary>
    internal partial class AddSeriesFormats : Migration
    {
        // The check below would fail on such a row too, but without saying what to look at. The message counts and names no company.
        private const string RefuseOddYears = """
            DO $guard$
            DECLARE odd bigint;
            BEGIN
              SELECT count(*) INTO odd FROM numbering.number_series WHERE year < 2000 OR year > 9999;
              IF odd > 0 THEN
                RAISE EXCEPTION 'AddSeriesFormats: % rows of numbering.number_series have a year outside 2000-9999; correct them first', odd
                  USING ERRCODE = 'check_violation';
              END IF;
            END;
            $guard$;
            """;

        // Deliberate: a year-0 counter holds the last code given to a catalog. The version before this one cannot use such a row, and
        // without it a later upgrade would start the codes again. Whoever reverts decides about those rows first.
        private const string RefuseDownWithCatalogCounters = """
            DO $guard$
            BEGIN
              IF EXISTS (SELECT 1 FROM numbering.number_series WHERE year = 0) THEN
                RAISE EXCEPTION 'AddSeriesFormats cannot be reverted: numbering.number_series holds catalog code counters (year 0)'
                  USING ERRCODE = 'restrict_violation';
              END IF;
            END;
            $guard$;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RefuseOddYears);

            migrationBuilder.CreateTable(
                name: "series_formats",
                schema: "numbering",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    prefix = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    digits = table.Column<short>(type: "smallint", nullable: false),
                    year_part = table.Column<short>(type: "smallint", nullable: false),
                    start_value = table.Column<long>(type: "bigint", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_series_formats", x => x.id);
                    table.CheckConstraint("ck_series_formats_digits", "digits BETWEEN 1 AND 9");
                    table.CheckConstraint("ck_series_formats_prefix", "char_length(prefix) <= 16");
                    table.CheckConstraint("ck_series_formats_start_value", "start_value BETWEEN 1 AND 999999999");
                    table.CheckConstraint("ck_series_formats_year_part", "year_part IN (0, 1)");
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_number_series_year",
                schema: "numbering",
                table: "number_series",
                sql: "year = 0 OR year BETWEEN 2000 AND 9999");

            migrationBuilder.CreateIndex(
                name: "ix_series_formats_tenant_id_code",
                schema: "numbering",
                table: "series_formats",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            // Architecture rule 9: tenant_id + RLS policy. A format is switched off, never deleted, so the app role gets no DELETE.
            migrationBuilder.Sql(RlsSql.EnableFor("numbering", "series_formats"));
            migrationBuilder.Sql(RlsSql.GrantApp("numbering", "series_formats", TablePrivileges.NoDelete));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RefuseDownWithCatalogCounters);

            migrationBuilder.DropTable(
                name: "series_formats",
                schema: "numbering");

            migrationBuilder.DropCheckConstraint(
                name: "ck_number_series_year",
                schema: "numbering",
                table: "number_series");
        }
    }
}

using ErpCore.Infrastructure.Export;
using ErpCore.Modules.Audit.Application;
using ErpCore.Modules.Audit.Endpoints;

namespace ErpCore.Modules.Audit.Tests;

/// <summary>
/// The audit XLSX "Changes" cell: the guard adds apostrophes, so the cell is guarded before it is measured and cut. Otherwise the
/// writer's own cut at the cell limit would drop the marker, and the export would look complete when it is not.
/// </summary>
public sealed class AuditChangesCellTests
{
    private const string Marker = "; the CSV export has them all]";

    [Fact]
    public void A_long_cut_cell_keeps_its_marker_after_the_guard()
    {
        var changes = new[] { new AuditChangeView("note", null, string.Concat(Enumerable.Repeat("a, -1", 10_000))) };

        var cell = AuditEndpoints.ChangesCell(changes, xlsx: true);

        Assert.EndsWith(Marker, cell);
        Assert.True(cell.Length <= AuditEndpoints.XlsxCellLimit, $"cell is {cell.Length} characters");
        Assert.Equal(cell, CellSanitizer.Text(cell));
    }

    [Fact]
    public void A_cell_the_guard_pushes_over_the_limit_is_cut_with_the_marker()
    {
        var value = string.Concat(Enumerable.Repeat("a, -1", 6_000));
        var json = AuditEndpoints.ChangesCell([new AuditChangeView("note", null, value)], xlsx: false);
        var padded = value + new string('x', AuditEndpoints.XlsxCellLimit - 100 - json.Length);
        var changes = new[] { new AuditChangeView("note", null, padded) };
        Assert.True(AuditEndpoints.ChangesCell(changes, xlsx: false).Length < AuditEndpoints.XlsxCellLimit);

        var cell = AuditEndpoints.ChangesCell(changes, xlsx: true);

        Assert.EndsWith(Marker, cell);
        Assert.True(cell.Length <= AuditEndpoints.XlsxCellLimit, $"cell is {cell.Length} characters");
        Assert.Equal(cell, CellSanitizer.Text(cell));
    }

    [Fact]
    public void The_csv_cell_is_the_plain_json()
    {
        var cell = AuditEndpoints.ChangesCell([new AuditChangeView("qty", "1", "a, -1")], xlsx: false);

        Assert.Contains(", -1", cell, StringComparison.Ordinal);
        Assert.DoesNotContain("'", cell, StringComparison.Ordinal);
    }
}

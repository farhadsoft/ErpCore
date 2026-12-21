using ErpCore.Infrastructure.Export;
using ErpCore.Modules.Metadata.Endpoints;

namespace ErpCore.Modules.Metadata.Tests;

/// <summary>
/// hiding marked records must never let a cut-short record export through. When the read stopped at the limit, the size
/// check sees the limit, whatever was dropped from the page.
/// </summary>
public sealed class RecordExportRowCountTests
{
    [Fact]
    public void A_read_that_stopped_at_the_limit_is_refused_even_after_marked_rows_are_dropped()
    {
        Assert.Equal(ExportLimits.Rows, RecordExportEndpoints.RowCount(ExportLimits.Rows - 2, more: true));
        Assert.Equal(ExportLimits.Rows, RecordExportEndpoints.RowCount(0, more: true));
    }

    [Fact]
    public void A_complete_read_counts_the_rows_kept()
    {
        Assert.Equal(3, RecordExportEndpoints.RowCount(3, more: false));
        Assert.Equal(ExportLimits.Rows - 1, RecordExportEndpoints.RowCount(ExportLimits.Rows - 1, more: false));
    }
}

using ErpCore.Modules.Reporting.Endpoints;

namespace ErpCore.Modules.Reporting.Tests;

/// <summary>The interactive limit the endpoints hand to a query: a caller may shrink a page, never widen it past the cap.</summary>
public sealed class ReportingWireTests
{
    [Theory]
    [InlineData(null, 500)]
    [InlineData(1000, 500)]
    [InlineData(0, 1)]
    [InlineData(20, 20)]
    public void Limit_stays_inside_the_interactive_page_size(int? requested, int expected)
    {
        Assert.Equal(expected, ReportingWire.Limit(requested));
    }
}

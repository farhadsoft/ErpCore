namespace ErpCore.Modules.Sales.Tests;

public sealed class SalesModuleTests
{
    [Fact]
    public void Module_is_named_after_its_folder() => Assert.Equal("Sales", new SalesModule().Name);
}

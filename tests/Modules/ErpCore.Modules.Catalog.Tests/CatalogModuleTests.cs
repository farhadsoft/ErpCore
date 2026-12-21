namespace ErpCore.Modules.Catalog.Tests;

public sealed class CatalogModuleTests
{
    [Fact]
    public void Module_is_named_after_its_folder() => Assert.Equal("Catalog", new CatalogModule().Name);
}

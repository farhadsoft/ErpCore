namespace ErpCore.Modules.Importing.Tests;

public sealed class ImportingModuleTests
{
    [Fact]
    public void Module_is_named_after_its_folder() => Assert.Equal("Importing", new ImportingModule().Name);
}

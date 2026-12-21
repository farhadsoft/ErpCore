namespace ErpCore.Modules.Numbering.Tests;

public sealed class NumberingModuleTests
{
    [Fact]
    public void Module_is_named_after_its_folder() => Assert.Equal("Numbering", new NumberingModule().Name);
}

namespace ErpCore.Modules.Parties.Tests;

public sealed class PartiesModuleTests
{
    [Fact]
    public void Module_is_named_after_its_folder() => Assert.Equal("Parties", new PartiesModule().Name);
}

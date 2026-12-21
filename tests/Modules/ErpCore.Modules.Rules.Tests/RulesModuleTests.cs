namespace ErpCore.Modules.Rules.Tests;

public sealed class RulesModuleTests
{
    [Fact]
    public void Module_is_named_after_its_folder() => Assert.Equal("Rules", new RulesModule().Name);
}

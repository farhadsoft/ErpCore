namespace ErpCore.Modules.Integration.Tests;

public sealed class IntegrationModuleTests
{
    [Fact]
    public void Module_is_named_after_its_folder() => Assert.Equal("Integration", new IntegrationModule().Name);
}

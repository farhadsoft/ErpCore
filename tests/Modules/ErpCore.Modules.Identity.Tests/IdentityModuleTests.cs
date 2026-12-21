namespace ErpCore.Modules.Identity.Tests;

public sealed class IdentityModuleTests
{
    [Fact]
    public void Module_is_named_after_its_folder() => Assert.Equal("Identity", new IdentityModule().Name);
}

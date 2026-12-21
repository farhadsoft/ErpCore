namespace ErpCore.Modules.Studio.Tests;

public sealed class StudioModuleTests
{
    [Fact]
    public void Module_is_named_after_its_folder() => Assert.Equal("Studio", new StudioModule().Name);
}

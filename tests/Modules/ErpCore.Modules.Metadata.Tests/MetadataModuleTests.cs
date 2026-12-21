namespace ErpCore.Modules.Metadata.Tests;

public sealed class MetadataModuleTests
{
    [Fact]
    public void Module_is_named_after_its_folder() => Assert.Equal("Metadata", new MetadataModule().Name);
}

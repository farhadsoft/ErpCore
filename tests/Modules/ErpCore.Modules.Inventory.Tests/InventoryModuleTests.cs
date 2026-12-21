namespace ErpCore.Modules.Inventory.Tests;

public sealed class InventoryModuleTests
{
    [Fact]
    public void Module_is_named_after_its_folder() => Assert.Equal("Inventory", new InventoryModule().Name);
}

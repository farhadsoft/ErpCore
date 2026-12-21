namespace ErpCore.Modules.Ledger.Tests;

public sealed class LedgerModuleTests
{
    [Fact]
    public void Module_is_named_after_its_folder() => Assert.Equal("Ledger", new LedgerModule().Name);
}

namespace ErpCore.Modules.Audit.Tests;

public sealed class AuditModuleTests
{
    [Fact]
    public void Module_is_named_after_its_folder() => Assert.Equal("Audit", new AuditModule().Name);
}

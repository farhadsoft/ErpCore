namespace ErpCore.ArchitectureTests;

public sealed class ModuleCatalogTests
{
    [Fact]
    public void Every_module_folder_is_covered_by_the_architecture_tests()
    {
        var folders = Directory.GetDirectories(Path.Combine(Repo.Root, "src", "Modules"))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal);

        // A module missing here is not referenced by this test project, so none of the rules would see it.
        Assert.Equal(folders, Solution.Modules.Select(m => m.Name));
    }
}

using ArchUnitNET.xUnitV3;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// A module's layers depend one way: <c>Endpoints -> Application -> Domain</c>, with <c>Infrastructure</c> implementing
/// ports the other layers declare. The namespaces match anywhere inside a module and never across modules, so the
/// kernel's own <c>ErpCore.Infrastructure</c> stays available to every layer.
/// </summary>
public sealed class ModuleLayeringTests
{
    [Fact]
    public void Domain_does_not_depend_on_application_infrastructure_or_endpoints()
    {
        Types().That().ResideInNamespaceMatching(@"^ErpCore\.Modules\.\w+\.Domain(\.|$)")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^ErpCore\.Modules\.\w+\.(Application|Infrastructure|Endpoints)(\.|$)")
            .Because("Domain holds entities and invariants; use cases and adapters depend on it, not the other way round")
            .Check(Solution.Architecture);
    }

    [Fact]
    public void Application_does_not_depend_on_infrastructure_or_endpoints()
    {
        Types().That().ResideInNamespaceMatching(@"^ErpCore\.Modules\.\w+\.Application(\.|$)")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^ErpCore\.Modules\.\w+\.(Infrastructure|Endpoints)(\.|$)")
            .Because("Application declares the ports it needs; Infrastructure implements them")
            .Check(Solution.Architecture);
    }

    [Fact]
    public void Endpoints_do_not_depend_on_infrastructure()
    {
        Types().That().ResideInNamespaceMatching(@"^ErpCore\.Modules\.\w+\.Endpoints(\.|$)")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^ErpCore\.Modules\.\w+\.Infrastructure(\.|$)")
            .Because("endpoints call use cases, never the DbContext or an adapter directly")
            .Check(Solution.Architecture);
    }
}

using ErpCore.IntegrationTests.Api;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Wolverine.Runtime;

namespace ErpCore.IntegrationTests.Messaging;

/// <summary>
/// A test host runs Wolverine alone, so that a second host on the class's database cannot stall a tracked session (ERPCO-699);
/// a test that asks for the shipped node coordination gets it.
/// </summary>
public sealed class TestHostNodeModeTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Theory]
    [InlineData(false, DurabilityMode.Solo)]
    [InlineData(true, DurabilityMode.Balanced)]
    public async Task A_test_host_runs_alone_unless_a_test_asks_for_the_shipped_coordination(bool balanced, DurabilityMode expected)
    {
        await using var factory = new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory(), balanced: balanced);

        var runtime = factory.Services.GetRequiredService<IWolverineRuntime>();

        Assert.Equal(expected, runtime.Options.Durability.Mode);
    }
}

namespace ErpCore.IntegrationTests;

/// <summary>
/// The wait helper itself: it returns the accepted value, fails with the last one it saw, and does not swallow a probe's fault.
/// </summary>
public sealed class EventuallyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Returns_the_first_value_the_caller_accepts()
    {
        var probes = 0;
        var value = await Eventually.UntilAsync(
            _ => Task.FromResult(++probes),
            count => count >= 3,
            "three probes",
            Ct,
            timeout: TimeSpan.FromSeconds(5),
            interval: TimeSpan.FromMilliseconds(1));

        Assert.Equal(3, value);
        Assert.Equal(3, probes);
    }

    [Fact]
    public async Task Fails_with_the_last_value_instead_of_returning_at_the_bound()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Eventually.UntilAsync(
            _ => Task.FromResult(1),
            count => count > 1,
            "the counter never moved",
            Ct,
            timeout: TimeSpan.FromMilliseconds(100),
            interval: TimeSpan.FromMilliseconds(10),
            describe: count => $"count={count}"));

        Assert.Contains("the counter never moved", error.Message);
        Assert.Contains("last observed: count=1", error.Message);
    }

    [Fact]
    public async Task A_failing_probe_propagates_unchanged()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Eventually.UntilAsync<int>(
            _ => throw new InvalidOperationException("boom"),
            _ => true,
            "a probe that throws",
            Ct));

        Assert.Equal("boom", error.Message);
    }
}

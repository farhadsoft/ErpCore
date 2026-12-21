using System.Diagnostics;

namespace ErpCore.IntegrationTests;

/// <summary>
/// Polls a probe until its value satisfies the caller, and fails the test when the bound runs out: a fixed wait returns whatever
/// happens to exist at the deadline, which lets the assertions after it pass on a partial state.
/// </summary>
internal static class Eventually
{
    /// <summary>
    /// Runs <paramref name="probe"/> until <paramref name="done"/> accepts its result, and returns that result. An exception from the
    /// probe propagates as it is; a probe that never satisfies <paramref name="done"/> fails the test with the last value it saw.
    /// </summary>
    /// <param name="timeout">The bound; callers pass <see cref="TestTimeouts.Scaled"/> of their budget, or nothing for the default.</param>
    public static async Task<T> UntilAsync<T>(
        Func<CancellationToken, Task<T>> probe,
        Func<T, bool> done,
        string what,
        CancellationToken cancellationToken,
        TimeSpan? timeout = null,
        TimeSpan? interval = null,
        Func<T, string>? describe = null)
    {
        var limit = timeout ?? TestTimeouts.Default;
        var delay = interval ?? TimeSpan.FromMilliseconds(50);
        var started = Stopwatch.StartNew();
        while (true)
        {
            var last = await probe(cancellationToken);
            if (done(last))
            {
                return last;
            }

            if (started.Elapsed >= limit)
            {
                Assert.Fail($"{what}: not reached within {limit}; last observed: {Observed(last, describe)}");
            }

            await Task.Delay(delay, cancellationToken);
        }
    }

    private static string Observed<T>(T value, Func<T, string>? describe) =>
        describe is not null ? describe(value) : value is null ? "null" : value.ToString()!;
}

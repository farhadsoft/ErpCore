using System.Globalization;
using Microsoft.Extensions.Hosting;
using Wolverine.Tracking;

namespace ErpCore.IntegrationTests;

/// <summary>
/// One place for how long a test waits. The upper bound stretches on a slow host (<c>ERPCORE_TEST_TIMEOUT_SCALE=3</c>); nothing here
/// makes a test wait longer than it has to, because every wait still ends as soon as its condition holds.
/// </summary>
internal static class TestTimeouts
{
    /// <summary>How much longer than usual a wait may take before the test fails; <c>1</c> unless the environment says otherwise.</summary>
    public static readonly double Scale = Parse(Environment.GetEnvironmentVariable("ERPCORE_TEST_TIMEOUT_SCALE"));

    /// <summary>The default bound for one wait: ten seconds, stretched by <see cref="Scale"/>.</summary>
    public static readonly TimeSpan Default = Scaled(TimeSpan.FromSeconds(10));

    /// <summary>Stretches an upper bound by <see cref="Scale"/>; a wait that finishes early is not delayed by it.</summary>
    public static TimeSpan Scaled(TimeSpan timeout) => timeout * Scale;

    /// <summary>
    /// A tracked Wolverine session: it ends once every message the action caused has been handled, so the assertions that follow
    /// read the state the handlers left instead of polling for it. The bound is a failure deadline, not a wait, so it costs nothing
    /// when the handler runs: thirty seconds is what the deleted polls allowed, and CI shards have been measured delivering a
    /// ledger entry only after ten (47663de raised the other waits for the same reason), so ten would leave no margin.
    /// </summary>
    public static TrackedSessionConfiguration Tracked(this IHost host) =>
        host.TrackActivity().Timeout(Scaled(TimeSpan.FromSeconds(30))).IncludeExternalTransports();

    private static double Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return 1.0;
        }

        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale) && scale > 0
            ? scale
            : throw new InvalidOperationException($"ERPCORE_TEST_TIMEOUT_SCALE='{value}' is not a positive number");
    }
}

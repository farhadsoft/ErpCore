using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Holds two framework log categories at Information or above whatever the configuration says (GH #6, F2). Below Information,
/// OpenIddict's server dispatcher writes whole token payloads and email addresses, and Data Protection writes its purposes, one of
/// which is the raw host session id. A support session that raises the log level (ERPCO-375) must not raise these two.
/// </summary>
/// <remarks>
/// A post-configure step runs after every configuration source, including a reload. It wraps every existing filter rule, so whichever
/// rule the logger factory selects for a pinned category (provider-specific, longer prefix, wildcard) refuses Trace and Debug there, and
/// it adds a rule for each pinned prefix that no rule for every provider covers yet, so a category no rule names is pinned too, and a stricter
/// broader rule is not overridden by a more specific one. Higher levels an operator sets stay as they are.
/// </remarks>
internal sealed class SecretLogCategories : IPostConfigureOptions<LoggerFilterOptions>
{
    /// <summary>The category prefixes held at <see cref="Minimum"/>, compared as the logger factory compares them (ignoring case).</summary>
    internal static readonly string[] Pinned = ["OpenIddict.Server", "Microsoft.AspNetCore.DataProtection"];

    internal const LogLevel Minimum = LogLevel.Information;

    internal static bool IsPinned(string? category) =>
        category is not null && Pinned.Any(prefix => category.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    public void PostConfigure(string? name, LoggerFilterOptions options)
    {
        for (var i = 0; i < options.Rules.Count; i++)
        {
            var rule = options.Rules[i];
            var inner = rule.Filter;
            options.Rules[i] = new LoggerFilterRule(
                rule.ProviderName,
                rule.CategoryName,
                rule.LogLevel,
                (provider, category, level) => (level >= Minimum || !IsPinned(category)) && (inner?.Invoke(provider, category, level) ?? true));
        }

        foreach (var prefix in Pinned)
        {
            if (!options.Rules.Any(rule => Covers(rule, prefix)))
            {
                options.Rules.Add(new LoggerFilterRule(providerName: null, prefix, Minimum, filter: null));
            }
        }
    }

    /// <summary>
    /// A rule for every provider whose category is absent or a plain prefix of <paramref name="prefix"/> already applies to every
    /// category under it, and the loop above has wrapped it. Adding a rule then would only be more specific than it and would lower a
    /// stricter level it sets, such as <c>"OpenIddict": "Warning"</c> in appsettings.json (GH #122 found it). A wildcard rule may not
    /// match every category under the prefix, so it does not count.
    /// </summary>
    private static bool Covers(LoggerFilterRule rule, string prefix) =>
        rule.ProviderName is null
        && (rule.CategoryName is null
            || (!rule.CategoryName.Contains('*', StringComparison.Ordinal) && prefix.StartsWith(rule.CategoryName, StringComparison.OrdinalIgnoreCase)));
}

using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// No riba (ADR-0007): ErpCore ships no interest account or role in its chart-of-accounts
/// templates and no interest type or member in module or kernel code. A tripwire, not a proof: synonyms and other languages pass,
/// and plans and reviews stay the primary check. String literals and web locale strings are not read here. "faiz" is refused in
/// every sense, the percent sense included (owner, 2026-12-10): labels write "%", guarded by VatRatesTests and Ai ProhibitedTerms.
/// </summary>
public sealed partial class NoInterestTests
{
    private const BindingFlags AllDeclared =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    // Deliberate exceptions, by the key a violation message starts with ("az.json:account 123", "pl.json:role x", or a code name
    // such as "ErpCore.Modules.Sales.Domain.Foo.Bar"). Empty on purpose: adding an entry is an edit of a test in a locked folder,
    // so it reaches the owner, like [TenantGlobal].
    private static readonly HashSet<string> Allowed = [];

    private static readonly string[] CodeWords = ["Interest", "Riba", "Usury", "Faiz", "LateFee", "LatePayment", "Penalty", "FinanceCharge"];

    // "faiz" and "sələm" match with any suffix (faizli, faizlər, sələmçilik): owner decision 2026-12-10. There is no percent
    // exemption anywhere: labels write "%" ("ƏDV 18%"). String literals and web locales are not read here.
    [GeneratedRegex(@"(?<!\p{L})(interest|faiz\p{L}*|sələm\p{L}*|riba|usury|odsetk\p{L}*|відсотк\p{L}*|проценти|zins\p{L}*)(?!\p{L})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InterestWord();

    [Fact]
    public void Chart_templates_have_no_interest_account_or_role()
    {
        var files = Directory.GetFiles(Path.Combine(Repo.Root, "templates", "charts-of-accounts"), "*.json").Order().ToList();
        Assert.True(files.Count >= 4, $"Expected at least four chart templates, found {files.Count}.");

        foreach (var file in files)
        {
            var (accounts, roles) = Counts(file);
            Assert.True(accounts > 0, $"{Path.GetFileName(file)}: no account name was scanned.");
            Assert.True(roles > 0, $"{Path.GetFileName(file)}: no role key was scanned.");
        }

        var violations = files.SelectMany(TemplateViolations).Where(v => !Allowed.Contains(v.Key)).Select(v => v.Message).ToList();

        Assert.True(violations.Count == 0, Report("Chart templates carry interest (ADR-0007, \"No riba\")", violations));
    }

    [Fact]
    public void Module_and_kernel_code_has_no_interest_type_or_member()
    {
        Assert.NotEmpty(Solution.Modules);
        foreach (var module in Solution.Modules)
        {
            Assert.True(module.Implementation.GetTypes().Length + module.Contracts.GetTypes().Length > 0, $"Module {module.Name}: no type scanned.");
        }

        Assembly[] assemblies =
        [
            .. Solution.Modules.SelectMany(m => new[] { m.Implementation, m.Contracts }),
            Solution.SharedKernel,
            Solution.PluginContracts,
            Solution.Infrastructure,
        ];

        var violations = assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(CodeNames)
            .Where(name => IsInterestCodeName(name.Name))
            .Where(name => !Allowed.Contains(name.Key))
            .Select(name => $"{name.Key}: {name.Kind} name '{name.Name}' contains an interest word")
            .Distinct()
            .ToList();

        Assert.True(violations.Count == 0, Report("Code names carry interest (ADR-0007, \"No riba\")", violations));
    }

    // The owner's D4 decision (2026-12-10): these names are not interest and must keep passing both checks.
    [Theory]
    [InlineData("DiscountPercent")]
    [InlineData("IsOverdue")]
    [InlineData("CreditLimit")]
    [InlineData("InstalmentPlan")]
    public void Approved_non_interest_names_pass(string name)
    {
        Assert.False(IsInterestCodeName(name), $"Code check flags the approved name '{name}'.");
        Assert.False(InterestWord().IsMatch(name), $"Template check flags the approved name '{name}'.");
    }

    [Theory]
    [InlineData("Faizli kredit")]
    [InlineData("Faizlər")]
    [InlineData("Sələmçilik")]
    [InlineData("faiz")]
    public void Suffixed_azerbaijani_interest_words_are_flagged(string name) =>
        Assert.True(InterestWord().IsMatch(name), $"Template check misses '{name}'.");

    private static bool IsInterestCodeName(string name) =>
        CodeWords.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));

    private static (int Accounts, int Roles) Counts(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        var accounts = root.TryGetProperty("accounts", out var a)
            ? a.EnumerateArray().Count(account => account.TryGetProperty("name", out var n) && n.EnumerateObject().Any())
            : 0;
        var roles = root.TryGetProperty("roles", out var r) ? r.EnumerateObject().Count() : 0;
        return (accounts, roles);
    }

    private static string Report(string title, List<string> violations) =>
        $"{title}:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}";

    private static IEnumerable<(string Key, string Message)> TemplateViolations(string path)
    {
        var file = Path.GetFileName(path);
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;

        if (root.TryGetProperty("accounts", out var accounts))
        {
            foreach (var account in accounts.EnumerateArray())
            {
                var code = account.TryGetProperty("code", out var c) ? c.GetString() : "?";
                if (!account.TryGetProperty("name", out var names))
                {
                    continue;
                }

                foreach (var name in names.EnumerateObject())
                {
                    var match = InterestWord().Match(name.Value.GetString() ?? "");
                    if (match.Success)
                    {
                        var key = $"{file}:account {code}";
                        yield return (key, $"{key}: name ({name.Name}) '{name.Value.GetString()}' contains the interest word '{match.Value}'");
                    }
                }
            }
        }

        if (root.TryGetProperty("roles", out var roles))
        {
            foreach (var role in roles.EnumerateObject())
            {
                var match = InterestWord().Match(role.Name.Replace('_', ' '));
                if (match.Success)
                {
                    var key = $"{file}:role {role.Name}";
                    yield return (key, $"{key}: role key contains the interest word '{match.Value}'");
                }
            }
        }
    }

    private static IEnumerable<(string Key, string Kind, string Name)> CodeNames(Type type)
    {
        var typeName = type.FullName ?? type.Name;
        if (type.Namespace is { } ns)
        {
            yield return (ns, "namespace", ns);
        }

        yield return (typeName, "type", type.Name);

        foreach (var member in type.GetMembers(AllDeclared))
        {
            var key = $"{typeName}.{member.Name}";
            yield return (key, member.MemberType.ToString().ToLowerInvariant(), member.Name);

            if (member is MethodBase method)
            {
                foreach (var parameter in method.GetParameters().Where(p => p.Name is not null))
                {
                    yield return (key, "parameter", parameter.Name!);
                }
            }
        }
    }
}

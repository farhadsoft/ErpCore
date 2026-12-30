using System.Text.RegularExpressions;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// ERPCO-617: a <c>LockedClosingDate</c> says its value was read under the lock of the company row. Only Identity's port may make one;
/// a module that builds its own from the profile would check a date a closing can change before the document commits.
/// </summary>
public sealed partial class ClosingDateLockTests
{
    private const string Port = "src/Modules/Identity/ErpCore.Modules.Identity/Infrastructure/ClosingDateLock.cs";

    private const string CompanyLock = "src/Modules/Identity/ErpCore.Modules.Identity/Infrastructure/CompanyRowLock.cs";

    [Fact]
    public void Only_the_identity_port_makes_a_locked_closing_date() => Assert.Equal([Port], SourcesWith(Made()));

    /// <summary>ERPCO-625: a command that locks the row and not the gate before it can be overtaken by postings without limit.</summary>
    [Fact]
    public void Only_one_place_locks_the_company_row_for_a_change() => Assert.Equal([CompanyLock], SourcesWith(LocksCompany()));

    /// <summary>The same for a change that EF saves: no lock of its own shows in the source, so every method that changes the company must take it.</summary>
    [Fact]
    public void Every_method_that_changes_the_company_locks_it_first()
    {
        var methods = Directory.EnumerateFiles(Path.Combine(Repo.Root, "src/Modules/Identity/ErpCore.Modules.Identity/Infrastructure"), "*.cs")
            .SelectMany(file => MethodStart().Split(File.ReadAllText(file)))
            .Select(body => (Body: body, Change: ChangesCompany().Match(body)))
            .Where(method => method.Change.Success)
            .ToList();

        // Profile, legal details, time zone, closing date, session lifetime, logo, display format, the workers' sign-in code, payment term.
        Assert.Equal(9, methods.Count);
        Assert.All(methods, method => Assert.Contains("LockCompanyRowAsync(", method.Body[..method.Change.Index], StringComparison.Ordinal));
    }

    private static List<string> SourcesWith(Regex pattern) =>
    [
        .. Directory.EnumerateFiles(Path.Combine(Repo.Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(file => (File: file, Path: Path.GetRelativePath(Repo.Root, file).Replace('\\', '/')))
            .Where(item => !item.Path.Contains("/bin/", StringComparison.Ordinal) && !item.Path.Contains("/obj/", StringComparison.Ordinal))
            .Where(item => pattern.IsMatch(File.ReadAllText(item.File)))
            .Select(item => item.Path),
    ];

    [GeneratedRegex(@"^    (?=(public|private|internal) )", RegexOptions.Multiline)]
    private static partial Regex MethodStart();

    [GeneratedRegex(@"\bcompany\.(Set|Update)\w+\(")]
    private static partial Regex ChangesCompany();

    [GeneratedRegex(@"FROM\s+identity\.tenants\b[^;]*?\bFOR\s+(NO\s+KEY\s+)?UPDATE\b")]
    private static partial Regex LocksCompany();

    // `new LockedClosingDate(`, `default(LockedClosingDate)`, a declaration that starts from `new(` or `default`, and either one handed
    // straight to the check.
    [GeneratedRegex(@"(new\s+|default\(\s*)LockedClosingDate\b|\bLockedClosingDate\??\s+\w+\s*=\s*(new\s*\(|default\b)|ClosedPeriod\.Refusal\([^;]*,\s*(new\s*\(|default\b)")]
    private static partial Regex Made();
}

using System.Text.RegularExpressions;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// <c>identity.bff_sessions</c> has no row-level security (GH #6): a statement that forgets its user or company filter ends other
/// people's sessions and nothing in the database stops it. So only the named session types reach the table, through the DbSet, a
/// <c>Set&lt;HostSessionTicket&gt;()</c> or its name in SQL, and each of them is reviewed for its filters (Security, PR 1 final check,
/// should-fix a). A new user of the table is a deliberate edit of this list.
/// </summary>
public sealed partial class HostSessionAccessTests
{
    private static readonly string[] Allowed =
    [
        "src/Modules/Identity/ErpCore.Modules.Identity/Infrastructure/HostSessionRevoker.cs",
        "src/Modules/Identity/ErpCore.Modules.Identity/Infrastructure/HostSessionStore.cs",
        "src/Modules/Identity/ErpCore.Modules.Identity/Infrastructure/IdentityDbContext.cs",
    ];

    [Fact]
    public void Only_the_session_store_the_revoker_and_the_context_reach_the_sessions_table()
    {
        var files = Directory.EnumerateFiles(Path.Combine(Repo.Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(file => (Path: file, Relative: Path.GetRelativePath(Repo.Root, file).Replace('\\', '/')))
            .Where(file => !file.Relative.Contains("/obj/", StringComparison.Ordinal)
                && !file.Relative.Contains("/bin/", StringComparison.Ordinal)
                && !file.Relative.Contains("/Migrations/", StringComparison.Ordinal))
            .ToList();
        Assert.True(files.Count > 100, $"Expected the source tree under {Repo.Root}/src, found {files.Count} files.");

        var users = files
            .Where(file => SessionsTable().IsMatch(File.ReadAllText(file.Path)))
            .Select(file => file.Relative)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(Allowed, users);
    }

    /// <summary>
    /// The user-wide revoke ends a user's sessions in every company, so a company route that reached it would let one company sign a
    /// user out of all the others (Security T78-15, C4). Only the two ways a password is replaced call it: the user's own reset, and
    /// a new first password for a worker (ERPCO-782), which the service gives only for an account this company made that belongs to
    /// no other company, so there is no other company to sign them out of.
    /// </summary>
    [Fact]
    public void Only_the_password_reset_ends_a_users_sessions_in_every_company()
    {
        var callers = Directory.EnumerateFiles(Path.Combine(Repo.Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(file => (Path: file, Relative: Path.GetRelativePath(Repo.Root, file).Replace('\\', '/')))
            .Where(file => !file.Relative.Contains("/obj/", StringComparison.Ordinal)
                && !file.Relative.Contains("/bin/", StringComparison.Ordinal)
                && !file.Relative.EndsWith("/HostSessionRevoker.cs", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(file.Path).Contains("RevokeUserAsync", StringComparison.Ordinal))
            .Select(file => file.Relative)
            .ToList();

        Assert.Equal(
            [
                "src/Modules/Identity/ErpCore.Modules.Identity/Infrastructure/AccountService.cs",
                "src/Modules/Identity/ErpCore.Modules.Identity/Infrastructure/MemberAdmin.Workers.cs",
            ],
            callers.Order(StringComparer.Ordinal));
    }

    [GeneratedRegex(@"\bHostSessions\b|Set\s*<\s*HostSessionTicket\s*>|bff_sessions")]
    private static partial Regex SessionsTable();
}

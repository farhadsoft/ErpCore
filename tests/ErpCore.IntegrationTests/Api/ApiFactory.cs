using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wolverine;

namespace ErpCore.IntegrationTests.Api;

/// <summary>
/// The real API host pointed at the fixture's database. The host reads its configuration while the program starts, before
/// <see cref="WebApplicationFactory{TEntryPoint}"/> can apply builder settings, so the values are set as environment variables.
/// Test classes run side by side, so one gate covers setting the variables, building and starting the host, and clearing
/// them again: no other host can read them, and the host keeps what it read at startup. Never use an <c>ASPNETCORE_</c> variable or a host setting
/// other than the environment here: the factory turns them into command-line arguments, which the JasperFx command line rejects.
/// <paramref name="certificates"/> are the Identity certificates a host demands outside Development; the Data Protection certificate
/// is always the shared test one (<see cref="IdentityCertificates.SharedDataProtectionPath"/>) unless a variable overrides it.
/// <paramref name="environmentVariables"/> adds or overrides configuration keys of this host only (<c>Section__Key</c> form);
/// they are cleared once the host has started, so one test's settings never reach another.
/// <paramref name="configureServices"/> replaces services after the host registered them (a fake mail transport, a fake clock).
/// Wolverine runs in solo mode: a test that starts a second host on the same database would otherwise make two nodes, and a tracked
/// session can then wait until it times out for the acknowledgement one node sends the other. <paramref name="balanced"/> keeps the
/// shipped node coordination, for a test about what a stop, a kill or a replay leaves behind.
/// </summary>
internal sealed class ApiFactory(
    PostgresFixture postgres,
    string pluginsPath,
    string environment = "Development",
    IdentityCertificates? certificates = null,
    IReadOnlyDictionary<string, string?>? environmentVariables = null,
    Action<IServiceCollection>? configureServices = null,
    bool startHost = true,
    bool balanced = false) : WebApplicationFactory<Program>
{
    public const string DefaultPluginsPathVariable = "Plugins__Path";

    /// <summary>
    /// The host the factory built. <c>codegen write</c> needs a built graph but never a started host, so a test that mirrors the
    /// Dockerfile's codegen step passes <c>startHost: false</c> and gets the host without <c>StartAsync</c> (and its validation).
    /// </summary>
    internal IHost Host { get; private set; } = null!;

    /// <summary>Held from the first variable set until the host has started and the variables are cleared.</summary>
    private static readonly SemaphoreSlim HostStart = new(1, 1);

    private static readonly List<string> AppliedKeys = [];

    private bool _holdsHostStart;

    /// <summary>An empty plugins folder, unless a test supplies its own.</summary>
    public static string EmptyPluginsDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"erpcore-no-plugins-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Where this host stores uploaded files and issued documents (<c>Storage:Path</c>).</summary>
    internal string StoragePath { get; } = Path.Combine(Path.GetTempPath(), $"erpcore-storage-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // The factory calls this and then CreateHost on the same call, which releases the gate. A host start hangs for seconds, not
        // minutes; a gate never released fails the next start instead of hanging the run.
        if (!HostStart.Wait(TimeSpan.FromMinutes(5)))
        {
            throw new TimeoutException("Another ApiFactory set its variables and never finished starting its host.");
        }

        _holdsHostStart = true;
        Set("ConnectionStrings__erpcore", postgres.AppConnectionString);
        // As shipped: outside Development the app refuses to start with the owner's string (GH #79).
        Set("ConnectionStrings__erpcore_migrations", environment == "Development" ? postgres.MigrationsConnectionString : null);
        Set("Database__MigrateOnStartup", "false");

        // A test host has no pre-generated handler code (the image gets it from `codegen write`), so it compiles like Development
        // even when the test asserts Production behaviour.
        Set("Wolverine__CodeGeneration__TypeLoadMode", "Dynamic");
        Set(DefaultPluginsPathVariable, pluginsPath);

        // A test host that uploads a logo must not write files into the repository: each factory gets its own throwaway root.
        Set("Storage__Path", StoragePath);

        // Assigned on every start, null clearing the variable, so one test's certificates never reach the next host.
        Set("Identity__SigningCertificate__Path", certificates?.SigningPath);
        Set("Identity__SigningCertificate__Password", certificates?.Password);
        Set("Identity__EncryptionCertificate__Path", certificates?.EncryptionPath);
        Set("Identity__EncryptionCertificate__Password", certificates?.Password);

        // Every host encrypts its Data Protection keys with the same test certificate, in Development too: the collection's hosts
        // share one key ring in the database (see IdentityCertificates.SharedDataProtectionPath). A test overrides it below.
        Set("DataProtection__Certificate__Path", IdentityCertificates.SharedDataProtectionPath);
        Set("DataProtection__Certificate__Password", IdentityCertificates.SharedDataProtectionPassword);

        // A host outside Development refuses to start without an SMTP host and a BFF secret (docs/self-hosting.md);
        // no test sends mail through it.
        var development = environment == "Development";
        Set("Email__Smtp__Host", development ? null : "localhost");
        Set("Email__From", development ? null : "test@erpcore.local");
        Set("Identity__Bff__ClientSecret", "test-bff-secret");

        foreach (var (key, value) in environmentVariables ?? new Dictionary<string, string?>())
        {
            Set(key, value);
        }

        builder.UseEnvironment(environment);
        if (!balanced)
        {
            builder.ConfigureTestServices(services => services.RunWolverineInSoloMode());
        }

        if (configureServices is not null)
        {
            builder.ConfigureTestServices(configureServices);
        }
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        try
        {
            Host = startHost ? base.CreateHost(builder) : builder.Build();
            return Host;
        }
        finally
        {
            ReleaseHostStart();
        }
    }

    /// <summary>
    /// Finalises a host that was built and never finished starting. <see cref="WebApplicationFactory{TEntryPoint}.DisposeAsync"/>
    /// calls <c>StopAsync</c> on the host unconditionally; once a start has begun and not completed, the runtime walks a
    /// hosted-service list that <c>StartAsync</c> never filled and throws <see cref="ArgumentNullException"/>. A started
    /// host, which is every other caller, is torn down exactly as before.
    /// </summary>
    public override async ValueTask DisposeAsync()
    {
        // If configuration threw between ConfigureWebHost and CreateHost, the gate is still held: release it here, or every later
        // host waits out the timeout. Releasing twice is a no-op.
        ReleaseHostStart();

        // `Host` is set only once the graph is built; before that there is nothing of ours to dispose.
        if (startHost || Host is null)
        {
            await base.DisposeAsync();
            return;
        }

        // The base would also dispose its clients, derived factories and test server. A `startHost: false` call site creates no
        // client and no derived factory, and the test server only wraps this host, so the host is the whole of what has to be freed.
        if (Host is IAsyncDisposable asyncHost)
        {
            await asyncHost.DisposeAsync();
        }
        else
        {
            Host.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>Only the holder of the gate sets variables, so the list needs no lock of its own.</summary>
    private static void Set(string key, string? value)
    {
        if (!AppliedKeys.Contains(key, StringComparer.Ordinal))
        {
            AppliedKeys.Add(key);
        }

        Environment.SetEnvironmentVariable(key, value);
    }

    private void ReleaseHostStart()
    {
        if (!_holdsHostStart)
        {
            return;
        }

        foreach (var key in AppliedKeys)
        {
            Environment.SetEnvironmentVariable(key, null);
        }

        AppliedKeys.Clear();
        _holdsHostStart = false;
        HostStart.Release();
    }
}

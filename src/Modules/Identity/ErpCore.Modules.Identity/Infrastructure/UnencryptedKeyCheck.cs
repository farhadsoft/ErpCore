using ErpCore.Modules.Identity.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Reports, once per start outside Development, Data Protection keys stored unencrypted (GH #703, T79-01). The migration
/// <see cref="RetireUnencryptedDataProtectionKeys"/> deletes them once, but the framework keeps reading a plaintext key and encrypts
/// only the keys it creates, so one that comes back (an old instance still running during the upgrade, an old <c>key-*.xml</c>, a
/// restored dump the migrator never saw, a second app on the database) stays in use for up to 90 days. The check only reads, as the
/// app role: it counts the keys in the ring the host uses (the database, or <c>DataProtection:KeysPath</c>) that hold the plaintext
/// marker and not the encrypted one, and writes one Error with the count and the documentation anchor, never key data. It does not
/// stop the start, and a check that cannot run is a Warning.
/// </summary>
internal sealed partial class UnencryptedKeyCheck(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<UnencryptedKeyCheck> logger) : IHostedService
{
    internal const string Hint = "see docs/self-hosting.md#data-protection-keys";

    /// <summary>The migration's predicate in C#: the markers are pinned against real framework output by <c>DataProtectionKeyFormatTests</c>.</summary>
    internal static bool IsUnencrypted(string? xml) =>
        xml is not null
        && xml.Contains(RetireUnencryptedDataProtectionKeys.PlaintextMarker, StringComparison.Ordinal)
        && !xml.Contains(RetireUnencryptedDataProtectionKeys.EncryptedMarker, StringComparison.Ordinal);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (environment.IsDevelopment())
        {
            return;
        }

        var keysPath = configuration["DataProtection:KeysPath"];
        var store = keysPath is { Length: > 0 } ? "DataProtection:KeysPath" : "identity.data_protection_keys";
        try
        {
            var count = keysPath is { Length: > 0 }
                ? CountInFolder(keysPath)
                : await CountInDatabaseAsync(cancellationToken);
            if (count > 0)
            {
                Found(logger, count, store, Hint);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            CheckFailed(logger, store, exception);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>The key files of a folder ring; revocations and other files are not keys and are skipped by name.</summary>
    internal static int CountInFolder(string path) =>
        Directory.Exists(path)
            ? Directory.EnumerateFiles(path, "key-*.xml").Count(file => IsUnencrypted(File.ReadAllText(file)))
            : 0;

    private async Task<int> CountInDatabaseAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        return await db.DataProtectionKeys
            .AsNoTracking()
            .CountAsync(
                key => key.Xml!.Contains(RetireUnencryptedDataProtectionKeys.PlaintextMarker)
                    && !key.Xml.Contains(RetireUnencryptedDataProtectionKeys.EncryptedMarker),
                cancellationToken);
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "{Count} Data Protection key(s) in {Store} are stored unencrypted and are still accepted; delete them — {Hint}")]
    private static partial void Found(ILogger logger, int count, string store, string hint);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not check {Store} for unencrypted Data Protection keys.")]
    private static partial void CheckFailed(ILogger logger, string store, Exception exception);
}

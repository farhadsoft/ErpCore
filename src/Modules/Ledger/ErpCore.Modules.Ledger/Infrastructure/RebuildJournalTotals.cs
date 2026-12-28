using ErpCore.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// The operator's repair of the day totals: both tables are made again from the journal, for every company, in one transaction. Never
/// started by the program itself, because a difference is a fault somebody must see first. Posting waits meanwhile; reading goes on.
/// </summary>
internal sealed partial class RebuildJournalTotals(ILogger<RebuildJournalTotals> logger) : IOwnerCommand
{
    public string Argument => "--rebuild-ledger-totals";

    public async Task RunAsync(string ownerConnectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(ownerConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            $"{JournalTotalsSql.StopPosting} DELETE FROM ledger.account_days; DELETE FROM ledger.source_days; {JournalTotalsSql.Fill}",
            connection,
            transaction)
        {
            // The whole journal of every company: it takes as long as it takes.
            CommandTimeout = 0,
        };
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        Rebuilt(logger);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The day totals of the journal were made again from the journal. Restart the app to have them compared at once.")]
    private static partial void Rebuilt(ILogger logger);
}

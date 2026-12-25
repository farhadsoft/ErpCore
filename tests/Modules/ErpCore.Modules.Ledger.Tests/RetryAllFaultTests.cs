using System.Net.Sockets;
using System.Text.Json;
using ErpCore.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>Which error ends a retry of all posting failures: a lost database does, an error of one row does not.</summary>
public sealed class RetryAllFaultTests
{
    [Fact]
    public void A_lost_connection_ends_the_run_also_when_it_is_wrapped()
    {
        var lost = new NpgsqlException("Failed to connect", new SocketException());

        Assert.True(LedgerService.IsDatabaseLost(lost));
        Assert.True(LedgerService.IsDatabaseLost(new InvalidOperationException("Likely transient", lost)));
    }

    [Fact]
    public void An_error_of_one_row_does_not()
    {
        Assert.False(LedgerService.IsDatabaseLost(new JsonException("Not readable")));
        Assert.False(LedgerService.IsDatabaseLost(
            new DbUpdateException("Not saved", new PostgresException("value too long", "ERROR", "ERROR", "22001"))));
    }
}

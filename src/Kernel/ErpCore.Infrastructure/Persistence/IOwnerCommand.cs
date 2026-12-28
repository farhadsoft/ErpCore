namespace ErpCore.Infrastructure.Persistence;

/// <summary>
/// Work an operator starts by hand on the database owner's connection, like <c>--migrate</c>: the host runs it and exits. A module
/// registers one; only <see cref="DatabaseMigrator"/> reads the owner's connection string and hands it over.
/// </summary>
public interface IOwnerCommand
{
    /// <summary>The argument that starts it, such as <c>--rebuild-ledger-totals</c>.</summary>
    string Argument { get; }

    Task RunAsync(string ownerConnectionString, CancellationToken cancellationToken);
}

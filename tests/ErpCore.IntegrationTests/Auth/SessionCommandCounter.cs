using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>Records the text of every command a context sends: how a test counts the writes on <c>identity.bff_sessions</c>.</summary>
internal sealed class SessionCommandCounter : DbCommandInterceptor
{
    private Func<Task>? _afterNext;

    public ConcurrentQueue<string> Commands { get; } = new();

    public int All => Commands.Count;

    public int Writes => Count("INSERT") + Count("UPDATE") + Count("DELETE");

    /// <summary>Runs once, right after the next statement on the sessions table returns: a parallel change between two statements.</summary>
    public Func<Task>? AfterNextSessionCommand
    {
        get => Volatile.Read(ref _afterNext);
        set => Volatile.Write(ref _afterNext, value);
    }

    /// <summary>When set, every SELECT on the sessions table throws it before it reaches the database: a database fault.</summary>
    public Exception? FailSessionReads { get; set; }

    public void Clear() => Commands.Clear();

    /// <summary>Statements on the sessions table that start with <paramref name="verb"/>.</summary>
    public int Count(string verb) => Commands.Count(text =>
        text.TrimStart().StartsWith(verb, StringComparison.OrdinalIgnoreCase) && text.Contains("bff_sessions", StringComparison.Ordinal));

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Record(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Record(command);
        return ValueTask.FromResult(result);
    }

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    {
        After(command).GetAwaiter().GetResult();
        return result;
    }

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        await After(command);
        return result;
    }

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        After(command).GetAwaiter().GetResult();
        return result;
    }

    public override async ValueTask<int> NonQueryExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        await After(command);
        return result;
    }

    private static bool OnSessions(DbCommand command) => command.CommandText.Contains("bff_sessions", StringComparison.Ordinal);

    private void Record(DbCommand command)
    {
        Commands.Enqueue(command.CommandText);
        if (FailSessionReads is { } fault && OnSessions(command)
            && command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
        {
            throw fault;
        }
    }

    private Task After(DbCommand command) =>
        OnSessions(command) && Interlocked.Exchange(ref _afterNext, null) is { } action ? action() : Task.CompletedTask;


    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Commands.Enqueue(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Commands.Enqueue(command.CommandText);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Commands.Enqueue(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Commands.Enqueue(command.CommandText);
        return ValueTask.FromResult(result);
    }
}

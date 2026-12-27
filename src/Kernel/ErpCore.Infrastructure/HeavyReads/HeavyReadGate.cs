using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.HeavyReads;

/// <summary>
/// How many heavy reads may wait for their turn, how many of those places one company may hold, and for how long one waits:
/// the settings <c>HeavyReads:Waiting</c>, <c>HeavyReads:WaitingPerCompany</c> and <c>HeavyReads:WaitSeconds</c>.
/// </summary>
public sealed record HeavyReadLimits(int Waiting = 8, int WaitingPerCompany = 3, int WaitSeconds = 30);

/// <summary>
/// One heavy read at a time for the whole installation (ERPCO-738). A report, a list without pages or an export builds all its
/// rows in memory; several at once filled the runtime's heap, which ends the process for everybody. The others wait in the order
/// they came. A company holds only some of the places, so that it cannot shut out another company of the installation.
/// </summary>
public sealed class HeavyReadGate(HeavyReadLimits limits)
{
    // Within an hour, so that a wrong setting cannot make the wait itself fail and leave its place taken.
    private readonly TimeSpan _wait = TimeSpan.FromSeconds(Math.Clamp(limits.WaitSeconds, 0, 3600));
    private readonly Lock _lock = new();
    private readonly LinkedList<Waiter> _line = new();
    private bool _taken;

    /// <summary>How many are waiting now.</summary>
    public int Waiting
    {
        get
        {
            lock (_lock)
            {
                return _line.Count;
            }
        }
    }

    /// <summary>A request's turn, to be disposed when the rows are no longer held. Null: no place was free, or no turn came in time.</summary>
    public async Task<IDisposable?> TryEnterAsync(TenantId? company, CancellationToken cancellationToken)
    {
        LinkedListNode<Waiter> node;
        lock (_lock)
        {
            if (!_taken)
            {
                _taken = true;
                return new Turn(this);
            }

            if (_line.Count(waiter => waiter.Counted) >= limits.Waiting
                || _line.Count(waiter => waiter.Counted && waiter.Company == company) >= limits.WaitingPerCompany)
            {
                return null;
            }

            node = _line.AddLast(new Waiter(company, Counted: true, new Turn(this)));
        }

        return await WaitAsync(node, _wait, cancellationToken);
    }

    /// <summary>The turn of work nobody is waiting for: it takes none of the places and waits as long as it takes.</summary>
    public async Task<IDisposable> EnterBackgroundAsync(CancellationToken cancellationToken)
    {
        LinkedListNode<Waiter> node;
        lock (_lock)
        {
            if (!_taken)
            {
                _taken = true;
                return new Turn(this);
            }

            node = _line.AddLast(new Waiter(null, Counted: false, new Turn(this)));
        }

        // With no time limit the answer is a turn or a cancellation.
        return (await WaitAsync(node, Timeout.InfiniteTimeSpan, cancellationToken))!;
    }

    private async Task<IDisposable?> WaitAsync(LinkedListNode<Waiter> node, TimeSpan wait, CancellationToken cancellationToken)
    {
        try
        {
            return await node.Value.Turn.Task.WaitAsync(wait, cancellationToken);
        }
        catch (TimeoutException)
        {
            // The turn may have been handed over in the same instant: then it is taken, not lost.
            return Leave(node) ? null : await node.Value.Turn.Task;
        }
        catch (OperationCanceledException)
        {
            if (!Leave(node))
            {
                (await node.Value.Turn.Task).Dispose();
            }

            throw;
        }
    }

    private bool Leave(LinkedListNode<Waiter> node)
    {
        lock (_lock)
        {
            if (node.List is null)
            {
                return false;
            }

            _line.Remove(node);
            return true;
        }
    }

    private void Release()
    {
        lock (_lock)
        {
            if (_line.First is not { } next)
            {
                _taken = false;
                return;
            }

            _line.RemoveFirst();
            // Made when the waiter came, so that handing over allocates nothing when memory is full.
            next.Value.Turn.SetResult(next.Value.Grant);
        }
    }

    private sealed record Waiter(TenantId? Company, bool Counted, IDisposable Grant)
    {
        public TaskCompletionSource<IDisposable> Turn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Turn(HeavyReadGate gate) : IDisposable
    {
        private int _given;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _given, 1) == 0)
            {
                gate.Release();
            }
        }
    }
}

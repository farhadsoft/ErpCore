namespace ErpCore.Infrastructure.Import;

/// <summary>
/// One file is open in this process at a time, whoever sent it and whichever module reads it: a workbook in memory is many times its
/// size on the wire. The caller that took the slot releases it, at the latest when its import ends.
/// </summary>
public sealed class ImportSlot : IDisposable
{
    private readonly SemaphoreSlim _slot = new(1, 1);

    /// <summary>Takes the slot without waiting; false when another file is being read.</summary>
    public bool TryTake() => _slot.Wait(0);

    public void Release() => _slot.Release();

    public void Dispose() => _slot.Dispose();
}

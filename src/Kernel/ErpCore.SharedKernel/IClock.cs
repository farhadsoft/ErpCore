namespace ErpCore.SharedKernel;

/// <summary>Source of the current time; inject it instead of reading <see cref="DateTimeOffset.UtcNow"/> so tests control time.</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

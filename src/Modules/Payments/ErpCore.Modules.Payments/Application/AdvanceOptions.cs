namespace ErpCore.Modules.Payments.Application;

/// <summary>
/// The closed door for advances: until an invoice can use the money and the lists, the day total and the papers show it, this server takes
/// none. Giving back, undoing and reading stay open. The setting goes away with the last of those parts.
/// </summary>
internal sealed class AdvanceOptions
{
    public const string Section = "Payments:Advances";

    /// <summary>Whether money may be taken in advance on a customer order.</summary>
    public bool Enabled { get; set; }
}

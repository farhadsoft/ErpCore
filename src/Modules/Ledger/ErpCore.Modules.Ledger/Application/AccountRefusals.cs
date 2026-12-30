using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Application;

/// <summary>The refusal of an account code the ledger cannot use: it always carries the code, so a screen can name it.</summary>
internal static class AccountRefusals
{
    /// <summary><c>ledger.account_unknown</c> with the fact <c>account</c>: the code that is missing or not active.</summary>
    public static Error Unknown(string code, string message) =>
        new("ledger.account_unknown", message, Extensions: new Dictionary<string, object?> { ["account"] = code });
}

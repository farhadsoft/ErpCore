namespace ErpCore.Modules.Identity.Contracts;

/// <summary>Why a worker's own password was refused (ERPCO-782).</summary>
public enum PasswordFault
{
    TooShort,
    TooLong,
    ContainsName,
    Common,
    SameAsFirst,
}

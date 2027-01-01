using System.Text.RegularExpressions;

namespace ErpCore.Infrastructure.Email;

/// <summary>How a mail carries the text somebody else typed.</summary>
public static partial class MailText
{
    /// <summary>
    /// A name is whatever somebody typed, and mail programs make a web address in it a link under this installation's sender name
    /// (ERPCO-973, ERPCO-1001). A space after a scheme's colon, and after a dot that a domain ending or a number follows, leaves
    /// nothing to click; "Sp. z o.o." and "S.A." stay as they are.
    /// </summary>
    public static string WithoutWebAddress(string name) =>
        AddressDot().Replace(name.Replace("://", ": //", StringComparison.Ordinal), "$0 ");

    // Marks and format characters are invisible and dropped from a domain name; Cs is for letters outside the BMP.
    [GeneratedRegex(@"[.。．｡](?=[\p{M}\p{Cf}]*(?:[\p{L}\p{Cs}][\p{L}\p{M}\p{Cf}\p{Cs}]|\p{Nd}))")]
    private static partial Regex AddressDot();
}

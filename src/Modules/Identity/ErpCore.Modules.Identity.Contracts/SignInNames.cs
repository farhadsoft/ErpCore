using System.Text.RegularExpressions;

namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// What a person types to sign in (ERPCO-782): an email address, or, for a worker who has none, a user name as <c>name@123456</c>,
/// where the digits are the company's sign-in code. An email address has a dot after the "@" and a worker's name never does, so the
/// two cannot be mistaken for each other. The name alone is enough where the code is known without it: on an installation with one
/// company, or in a browser that remembers the code.
/// </summary>
public static partial class SignInNames
{
    public const int CompanyCodeLength = 6;

    public const int MinWorkerNameLength = 3;

    public const int MaxWorkerNameLength = 32;

    /// <summary>
    /// The one form of a worker's name: no outer blanks, lower case, and the dotted and dotless i of Azerbaijani read as "i", so a
    /// keyboard set to another language does not make a different name.
    /// </summary>
    public static string Fold(string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        return typed.Trim().Replace('İ', 'i').Replace('ı', 'i').ToLowerInvariant();
    }

    /// <summary>Whether the text has the shape of an email address: something, "@", something with a dot.</summary>
    public static bool IsEmail(string typed) => Email().IsMatch(typed);

    /// <summary>What one typed name is counted by in the sign-in limits, so its spellings share one allowance.</summary>
    public static string LimitKey(string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        return IsEmail(typed.Trim()) ? typed : Fold(typed);
    }

    /// <summary>Whether a folded name (without the code) may be a worker's: a-z, digits, dot, underscore, hyphen.</summary>
    public static bool IsWorkerName(string folded) => Name().IsMatch(folded);

    public static bool IsCompanyCode(string? code) => code is not null && Code().IsMatch(code);

    public static string Full(string name, string companyCode) => $"{name}@{companyCode}";

    /// <summary>The part of a worker's user name before the company code.</summary>
    public static string NamePart(string signInName)
    {
        ArgumentNullException.ThrowIfNull(signInName);
        var at = signInName.IndexOf('@', StringComparison.Ordinal);
        return at < 0 ? signInName : signInName[..at];
    }

    /// <summary>Reads a typed text as a worker's name, with the code when it was typed too.</summary>
    public static bool TryParseWorker(string typed, out string name, out string? companyCode)
    {
        ArgumentNullException.ThrowIfNull(typed);
        var folded = Fold(typed);
        var at = folded.IndexOf('@', StringComparison.Ordinal);
        name = at < 0 ? folded : folded[..at];
        companyCode = at < 0 ? null : folded[(at + 1)..];
        return IsWorkerName(name) && (companyCode is null || IsCompanyCode(companyCode));
    }

    [GeneratedRegex("^[^@\\s]+@[^@\\s]+\\.[^@\\s]+$")]
    private static partial Regex Email();

    [GeneratedRegex("^[a-z0-9._-]{3,32}\\z")]
    private static partial Regex Name();

    [GeneratedRegex("^[0-9]{6}\\z")]
    private static partial Regex Code();
}

using System.Security.Cryptography;
using ErpCore.Modules.Identity.Contracts;

namespace ErpCore.Modules.Identity.Domain;

/// <summary>
/// The passwords of workers without email (ERPCO-782). The program makes the first one, which a person copies from a slip, so it has
/// small letters and digits only, none that look alike, in groups of four. The worker's own password needs length rather than symbol
/// rules: at least ten characters, without their user name in it and not one that everybody knows.
/// </summary>
internal static class WorkerPassword
{
    public const int MinLength = 10;

    public const int MaxLength = 128;

    /// <summary>A first password works until the end of this many days after the day it was given.</summary>
    public const int FirstPasswordDays = 7;

    // No 0, o, 1, l or i: 31 characters, so 12 of them are about 59 bits.
    private const string Alphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    private const int Groups = 3;

    private const int GroupLength = 4;

    private static readonly string[] Runs =
    [
        "01234567890123456789", "98765432109876543210",
        "abcdefghijklmnopqrstuvwxyz", "zyxwvutsrqponmlkjihgfedcba",
        "qwertyuiopasdfghjklzxcvbnm", "mnbvcxzlkjhgfdsapoiuytrewq",
        "1qaz2wsx3edc4rfv5tgb6yhn7ujm", "q1w2e3r4t5y6u7i8o9p0", "1q2w3e4r5t6y7u8i9o0p",
    ];

    // Words that are a password on their own however many digits or signs are put around them.
    private static readonly HashSet<string> Words = new(StringComparer.Ordinal)
    {
        "password", "passw", "pass", "parol", "sifre", "qwerty", "qwertyui", "qwertyuiop", "asdfghjkl", "admin", "administrator",
        "welcome", "letmein", "iloveyou", "monkey", "dragon", "sunshine", "princess", "football", "superman", "trustno", "changeme",
        "salam", "salamsalam", "azerbaycan", "azerbaijan", "baki", "gence", "sumqayit", "qarabag", "neftci", "barcelona", "realmadrid",
        "kassa", "kassir", "satici", "magaza", "market", "anbar", "erpcore", "mausbot",
    };

    public static string NewFirst() =>
        string.Join('-', Enumerable.Range(0, Groups).Select(_ => RandomNumberGenerator.GetString(Alphabet, GroupLength)));

    /// <summary>How a first password is compared: as written on the slip, whether or not the hyphens and capitals were typed.</summary>
    public static string Canonical(string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        return new string([.. typed.Where(character => character != '-' && !char.IsWhiteSpace(character))]).ToLowerInvariant();
    }

    /// <summary>Everything that is wrong with a password a worker chose, all at once; empty when it may be used.</summary>
    public static IReadOnlyList<PasswordFault> Faults(string password, string workerName)
    {
        ArgumentNullException.ThrowIfNull(password);
        ArgumentException.ThrowIfNullOrWhiteSpace(workerName);

        var faults = new List<PasswordFault>();
        if (password.Length < MinLength)
        {
            faults.Add(PasswordFault.TooShort);
        }

        if (password.Length > MaxLength)
        {
            faults.Add(PasswordFault.TooLong);
            return faults;
        }

        var folded = SignInNames.Fold(password);
        if (folded.Contains(workerName, StringComparison.Ordinal))
        {
            faults.Add(PasswordFault.ContainsName);
        }

        if (password.Length > 0 && IsCommon(folded))
        {
            faults.Add(PasswordFault.Common);
        }

        return faults;
    }

    private static bool IsCommon(string folded)
    {
        var plain = new string([.. folded.Select(Latin)]);
        if (plain.Distinct().Count() <= 2 || Runs.Any(run => run.Contains(plain, StringComparison.Ordinal)))
        {
            return true;
        }

        // One short piece again and again: "abcabcabcabc".
        for (var period = 1; period <= 4 && period * 2 <= plain.Length; period++)
        {
            if (Enumerable.Range(period, plain.Length - period).All(index => plain[index] == plain[index - period]))
            {
                return true;
            }
        }

        var letters = new string([.. plain.Where(char.IsAsciiLetter)]);
        return Words.Contains(letters) || Words.Any(word => letters == word + word);
    }

    private static char Latin(char character) => character switch
    {
        'ə' => 'e',
        'ş' => 's',
        'ç' => 'c',
        'ö' => 'o',
        'ü' => 'u',
        'ğ' => 'g',
        '@' => 'a',
        '$' => 's',
        _ => character,
    };
}

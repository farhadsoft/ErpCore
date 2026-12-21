using System.Text.RegularExpressions;

namespace ErpCore.Modules.Ai.Application;

/// <summary>
/// Whether a field's name or label looks like personal data (Design 3): e-mail, phone, a person's name, address, tax id, VÖEN,
/// passport, birth date, in the languages ErpCore ships. A bare "name" (or the Azerbaijani "ad") is not enough, since "Product name" is
/// not personal: the word counts after a person word such as customer, contact or müştəri, or as first, last or full name. A hit makes the compiler mark the field personal, whatever the model said, so the audit
/// trail blanks its values. False positives are the safe side: the admin sees a warning and can review the field.
/// </summary>
internal static partial class PersonalDataHints
{
    /// <summary>The first personal-data word in <paramref name="text"/>, or null. Underscores count as word breaks.</summary>
    public static string? Find(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var match = Words().Match(text);
        return match.Success ? match.Value : null;
    }

    [GeneratedRegex(
        @"(?<!\p{L})(?:" +
        @"e[\s_-]*mails?|phones?|mobile|telephone|fax|(?:customer|client|contact|person|employee|owner|buyer|supplier|vendor|recipient|sender|driver|patient|member|guarantor)s?[\s_-]*names?|(?:müştəri|şəxs|kontakt|[iİ]şçi|alıcı|sahib|nümayəndə|təchizatçı|sürücü)\p{L}*[\s_-]*ad\p{L}*|first[\s_-]*name|last[\s_-]*name|surname|full[\s_-]*name|" +
        @"address|addresses|street|postcode|zip|passport|birth\p{L}*|dob|tax[\s_-]*id|tin|ssn|pesel|nip|" +
        @"telefon\p{L}*|e[\s_-]*poçt\p{L}*|ünvan\p{L}*|soyad\p{L}*|ata[\s_-]*adı|pasport\p{L}*|doğum\p{L}*|vöen|voen|fin[\s_-]*kod\p{L}*|" +
        @"телефон\p{L}*|пошт\p{L}*|почт\p{L}*|адрес\p{L}*|адреса|ім'я|імя|имя|прізвище|фамили\p{L}*|по[\s_-]*батькові|отчеств\p{L}*|" +
        @"паспорт\p{L}*|народжен\p{L}*|рожден\p{L}*|інн|ипн|рнокпп|" +
        @"nazwisk\p{L}*|imię|adres|urodzen\p{L}*|geburt\p{L}*|anschrift|vorname|nachname" +
        @")(?!\p{L})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex Words();
}

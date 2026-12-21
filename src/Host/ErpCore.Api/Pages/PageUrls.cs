using System.Text;

namespace ErpCore.Api.Pages;

/// <summary>The one place that decides what a <c>returnUrl</c> may be: a path inside this app, never another site.</summary>
internal static class PageUrls
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// <paramref name="returnUrl"/> when it is a path of this app, otherwise <paramref name="fallback"/>. A URL holding any control
    /// character is refused, as ASP.NET Core's own <c>IsLocalUrl</c> does. Characters outside ASCII are percent-encoded as UTF-8, because
    /// the URL ends up in a <c>Location</c> header, which takes ASCII only; text that is not valid UTF-16 falls back.
    /// </summary>
    public static string Local(string? returnUrl, string fallback = "/") =>
        returnUrl is { Length: > 1 }
        && returnUrl[0] == '/'
        && returnUrl[1] is not ('/' or '\\')
        && !returnUrl.Any(char.IsControl)
        && AsciiOnly(returnUrl) is { } encoded
            ? encoded
            : fallback;

    private static string? AsciiOnly(string url)
    {
        if (url.All(char.IsAscii))
        {
            return url;
        }

        byte[] bytes;
        try
        {
            bytes = StrictUtf8.GetBytes(url);
        }
        catch (EncoderFallbackException)
        {
            return null;
        }

        var builder = new StringBuilder(bytes.Length * 3);
        foreach (var b in bytes)
        {
            if (b < 0x80)
            {
                builder.Append((char)b);
            }
            else
            {
                builder.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        return builder.ToString();
    }
}

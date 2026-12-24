using System.Buffers;
using System.Text.Json;
using System.Text.RegularExpressions;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Application;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Reads and writes the current company's display format (ADR-0012). Every choice is closed, so no label, word or markup can
/// be typed in (the no-riba rule, ADR-0007); the percent sign is always <c>%</c> and is not a choice. The shape matches the
/// web's <c>DisplayFormat</c> type in <c>src/i18n/format.ts</c>. What is stored is a canonical rewrite of the checked document, never
/// the caller's bytes. The change and its security event share one transaction, like <see cref="CompanyProfileService"/>.
/// </summary>
internal sealed partial class DisplayFormatService(
    IdentityDbContext db,
    ITenantContext tenant,
    IAuditSink audit,
    IClock clock,
    IHttpContextAccessor http) : IDisplayFormat
{
    public const string InvalidCode = "identity.display_format_invalid";

    private const string Nbsp = " ";

    private static readonly string[] Decimals = [",", "."];

    // A space is always the no-break one, so an amount never wraps; the empty string is "no grouping".
    private static readonly string[] Groups = ["", ",", ".", "'", Nbsp];

    public async Task<Result<string?>> GetAsync(CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<string?>(NoCompany());
        }

        var row = await db.Tenants.AsNoTracking()
            .Where(entity => entity.Id == tenantId)
            .Select(entity => new { entity.DisplayFormat })
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? Result.Failure<string?>(NoCompany()) : Result.Success(row.DisplayFormat);
    }

    public async Task<Result> SetAsync(ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        var parsed = Parse(body.Span);
        if (parsed.IsFailure)
        {
            return Result.Failure(parsed.Error!);
        }

        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure(NoCompany());
        }

        var company = await db.Tenants.SingleOrDefaultAsync(entity => entity.Id == tenantId, cancellationToken);
        if (company is null)
        {
            return Result.Failure(NoCompany());
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockCompanyRowAsync(company.Id, cancellationToken);
        await db.Entry(company).ReloadAsync(cancellationToken);
        company.SetDisplayFormat(parsed.Value);
        await db.SaveChangesAsync(cancellationToken);
        // The audit action column is varchar(16).
        var action = parsed.Value is null ? "format_cleared" : "format_updated";
        await audit.WriteAsync([IdentityAuditEvents.Company(action, company, tenant.UserId, http.HttpContext, clock.UtcNow)], db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// The request body against the closed choices: the canonical JSON to store, a null value for "clear", or
    /// <see cref="InvalidCode"/>. Every object must carry exactly its own properties, so an unknown or missing one is refused.
    /// </summary>
    internal static Result<string?> Parse(ReadOnlySpan<byte> body)
    {
        if (body.Length > IDisplayFormat.MaxBodyBytes)
        {
            return Fail($"The body is larger than {IDisplayFormat.MaxBodyBytes} bytes.");
        }

        JsonDocument document;
        try
        {
            // Parse, not ParseValue: trailing bytes after the document are refused too.
            document = JsonDocument.Parse(body.ToArray(), new JsonDocumentOptions { MaxDepth = 4 });
        }
        catch (JsonException)
        {
            return Fail("The body is not a JSON document.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (Shape(root, "", "format") is { } rootError)
            {
                return Fail(rootError);
            }

            var format = root.GetProperty("format");
            if (format.ValueKind == JsonValueKind.Null)
            {
                return Result.Success<string?>(null);
            }

            return Check(format) is { } error ? Fail(error) : Result.Success<string?>(Canonical(format));
        }
    }

    /// <summary>The first rule the format breaks, as a message that names its JSON Pointer, or null when it keeps them all.</summary>
    private static string? Check(JsonElement format)
    {
        if (Shape(format, "/format", "version", "number", "money", "percent", "date") is { } shape)
        {
            return shape;
        }

        if (!IsInteger(format.GetProperty("version"), out var version) || version != 1)
        {
            return "/format/version must be 1.";
        }

        var number = format.GetProperty("number");
        var money = format.GetProperty("money");
        var percent = format.GetProperty("percent");
        var date = format.GetProperty("date");
        return Shape(number, "/format/number", "decimal", "group")
            ?? OneOf(number, "/format/number", "decimal", Decimals)
            ?? OneOf(number, "/format/number", "group", Groups)
            ?? (number.GetProperty("decimal").GetString() == number.GetProperty("group").GetString()
                ? "/format/number/group must differ from the decimal separator."
                : null)
            ?? Shape(money, "/format/money", "decimals", "currency", "position", "gap", "negative")
            ?? MoneyDecimals(money.GetProperty("decimals"))
            ?? OneOf(money, "/format/money", "currency", ["symbol", "code"])
            ?? OneOf(money, "/format/money", "position", ["before", "after"])
            ?? OneOf(money, "/format/money", "gap", ["none", "space"])
            ?? OneOf(money, "/format/money", "negative", ["minus", "hyphen", "parentheses"])
            ?? Shape(percent, "/format/percent", "gap")
            ?? OneOf(percent, "/format/percent", "gap", ["none", "space"])
            ?? Shape(date, "/format/date", "pattern", "hours")
            ?? DatePattern(date.GetProperty("pattern"))
            ?? (IsInteger(date.GetProperty("hours"), out var hours) && hours is 12 or 24 ? null : "/format/date/hours must be 12 or 24.");
    }

    /// <summary>An object with exactly these properties, each once: an unknown, missing or repeated one is refused.</summary>
    private static string? Shape(JsonElement element, string path, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return $"{(path.Length == 0 ? "The body" : path)} must be an object.";
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!names.Contains(property.Name, StringComparer.Ordinal))
            {
                return $"{path}/{property.Name} is not a known property.";
            }

            if (!seen.Add(property.Name))
            {
                return $"{path}/{property.Name} appears more than once.";
            }
        }

        var missing = names.FirstOrDefault(name => !seen.Contains(name));
        return missing is null ? null : $"{path}/{missing} is required.";
    }

    private static string? OneOf(JsonElement parent, string path, string name, string[] allowed)
    {
        var value = parent.GetProperty(name);
        return value.ValueKind == JsonValueKind.String && allowed.Contains(value.GetString(), StringComparer.Ordinal)
            ? null
            : $"{path}/{name} is not one of the allowed values.";
    }

    private static string? MoneyDecimals(JsonElement value) =>
        (value.ValueKind == JsonValueKind.String && value.GetString() == "auto")
        || (IsInteger(value, out var decimals) && decimals is >= 0 and <= 4)
            ? null
            : "/format/money/decimals must be \"auto\" or a whole number from 0 to 4.";

    /// <summary>Day, month and year once each (<c>d</c>/<c>dd</c>, <c>M</c>/<c>MM</c>, <c>yy</c>/<c>yyyy</c>), one separator.</summary>
    private static string? DatePattern(JsonElement value)
    {
        const string message = "/format/date/pattern must hold day, month and year once each, joined by one of . / - or a space.";
        if (value.ValueKind != JsonValueKind.String || DatePatternGrammar().Match(value.GetString()!) is not { Success: true } match)
        {
            return message;
        }

        var kinds = new[] { match.Groups[1].Value[0], match.Groups[3].Value[0], match.Groups[4].Value[0] };
        return kinds.Distinct().Count() == 3 ? null : message;
    }

    /// <summary>A JSON integer, written without a fraction or an exponent: <c>2.0</c> is not a choice.</summary>
    private static bool IsInteger(JsonElement value, out int result)
    {
        result = 0;
        return value.ValueKind == JsonValueKind.Number
            && value.GetRawText().All(char.IsAsciiDigit)
            && value.TryGetInt32(out result);
    }

    /// <summary>The checked format rewritten in one fixed order, so the stored text never carries the caller's spacing or extras.</summary>
    private static string Canonical(JsonElement format)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            var number = format.GetProperty("number");
            var money = format.GetProperty("money");
            var date = format.GetProperty("date");
            var decimals = money.GetProperty("decimals");

            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WriteStartObject("number");
            writer.WriteString("decimal", number.GetProperty("decimal").GetString());
            writer.WriteString("group", number.GetProperty("group").GetString());
            writer.WriteEndObject();
            writer.WriteStartObject("money");
            if (decimals.ValueKind == JsonValueKind.String)
            {
                writer.WriteString("decimals", "auto");
            }
            else
            {
                writer.WriteNumber("decimals", decimals.GetInt32());
            }

            foreach (var name in (string[]) ["currency", "position", "gap", "negative"])
            {
                writer.WriteString(name, money.GetProperty(name).GetString());
            }

            writer.WriteEndObject();
            writer.WriteStartObject("percent");
            writer.WriteString("gap", format.GetProperty("percent").GetProperty("gap").GetString());
            writer.WriteEndObject();
            writer.WriteStartObject("date");
            writer.WriteString("pattern", date.GetProperty("pattern").GetString());
            writer.WriteNumber("hours", date.GetProperty("hours").GetInt32());
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    // The same grammar as parseDatePattern in the web's format.ts; the distinct-kinds check is in DatePattern.
    [GeneratedRegex(@"^(d{1,2}|M{1,2}|y{2}|y{4})([./\- ])(d{1,2}|M{1,2}|y{2}|y{4})\2(d{1,2}|M{1,2}|y{2}|y{4})\z", RegexOptions.CultureInvariant)]
    private static partial Regex DatePatternGrammar();

    private static Result<string?> Fail(string message) => Result.Failure<string?>(new Error(InvalidCode, message));

    private static Error NoCompany() =>
        new("identity.company_not_found", "The current token names no company.");
}

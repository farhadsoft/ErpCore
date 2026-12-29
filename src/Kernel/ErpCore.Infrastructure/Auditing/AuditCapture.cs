using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace ErpCore.Infrastructure.Auditing;

/// <summary>
/// Turns the change tracker's entries into audit records, in the order redaction demands: a <see cref="SensitiveAttribute"/> property or a
/// credential-looking name becomes <c>***</c> first, then a property marked personal (or protected personal) becomes <c>[personal]</c>
/// for both values. Identity, OpenIddict and Data Protection rows are skipped: they hold credentials and tokens, not business data.
/// </summary>
public static class AuditCapture
{
    public const string Redacted = "***";

    public const string Personal = "[personal]";

    public const string Binary = "[binary]";

    public const string Collection = "[collection]";

    private const string PersonalDataAttributeName = "PersonalDataAttribute";

    private const string NormalizedPrefix = "Normalized";

    private const string HostSessionTicketType = "ErpCore.Modules.Identity.Infrastructure.HostSessionTicket";

    public static List<AuditRecord> Collect(
        IReadOnlyCollection<EntityEntry> entries,
        Guid? userId,
        DateTimeOffset now,
        string? correlationId)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var records = new List<AuditRecord>();
        foreach (var entry in entries)
        {
            var action = Action(entry);
            if (action is null || Skip(entry.Metadata.ClrType))
            {
                continue;
            }

            var changes = action switch
            {
                "Updated" => Modified(entry),
                "Deleted" => Deleted(entry),
                _ => Created(entry),
            };
            if (changes.Count == 0)
            {
                // Only a concurrency stamp moved: nothing a reader would call a change.
                continue;
            }

            records.Add(new AuditRecord(
                entry.Metadata.ClrType.Name,
                Key(entry),
                action,
                changes,
                userId,
                TenantOf(entry)?.Value,
                now,
                correlationId));
        }

        return records;
    }

    /// <summary>
    /// What the program writes. A column the database computes from others (the folded search text) is not filled when the trail is
    /// taken, before the save, and says nothing its source columns do not.
    /// </summary>
    private static IEnumerable<PropertyEntry> Written(EntityEntry entry) =>
        entry.Properties.Where(property => property.Metadata.GetComputedColumnSql() is null);

    private static List<AuditFieldChange> Created(EntityEntry entry) =>
    [
        .. Written(entry).Select(property =>
        {
            var (_, current) = Describe(property, entry.Entity);
            return new AuditFieldChange(property.Metadata.Name, null, current);
        }),
    ];

    /// <summary>A deleted row keeps its last values as the old ones and has no new ones.</summary>
    private static List<AuditFieldChange> Deleted(EntityEntry entry) =>
    [
        .. Written(entry).Select(property =>
        {
            var (old, _) = Describe(property, entry.Entity);
            return new AuditFieldChange(property.Metadata.Name, old, null);
        }),
    ];

    private static List<AuditFieldChange> Modified(EntityEntry entry)
    {
        var changes = new List<AuditFieldChange>();
        foreach (var property in Written(entry).Where(property => property.IsModified))
        {
            // "Did it change" is decided on the real values, before redaction: a secret's old and new values are both ***.
            if (Equals(property.OriginalValue, property.CurrentValue))
            {
                continue;
            }

            var (old, current) = Describe(property, entry.Entity);
            changes.Add(new AuditFieldChange(property.Metadata.Name, old, current));
        }

        return changes;
    }

    private static string? Action(EntityEntry entry) => entry.State switch
    {
        EntityState.Added => "Created",
        EntityState.Modified => "Updated",
        EntityState.Deleted => "Deleted",
        _ => null,
    };

    /// <summary>
    /// Token and key tables carry credentials, not business data. A user (<c>AppUser</c>) is audited: the trail must say who was created or
    /// had a password reset, with the hash redacted. A host session row (GH #6) holds a refresh token and is written on every sign-in and
    /// refresh; the kernel cannot reference the Identity module, so it is named here, and the Identity tests pin the name to the type.
    /// </summary>
    private static bool Skip(Type type) =>
        type.FullName == HostSessionTicketType
        || type.Namespace?.StartsWith("ErpCore.Infrastructure.Idempotency", StringComparison.Ordinal) == true
        || type.Namespace?.StartsWith("OpenIddict.", StringComparison.Ordinal) == true
        || type.Namespace?.StartsWith("Microsoft.AspNetCore.DataProtection", StringComparison.Ordinal) == true
        || type.Name.StartsWith("IdentityUserToken", StringComparison.Ordinal)
        || type.Name.StartsWith("IdentityUserLogin", StringComparison.Ordinal);

    private static (string? Old, string? New) Describe(PropertyEntry property, object entity)
    {
        var info = property.Metadata.PropertyInfo;
        if (property.Metadata.Name is "PasswordHash" or "SecurityStamp"
            || info?.GetCustomAttribute<SensitiveAttribute>() is not null)
        {
            return (Redacted, Redacted);
        }

        if (info is not null && (IsPersonal(info) || IsNormalizedCopyOfPersonal(info)))
        {
            return (Personal, Personal);
        }

        if (entity is IJsonPersonalData json && json.PersonalKeys(property.Metadata.Name) is { Count: > 0 } keys)
        {
            return (RedactJson(property.OriginalValue, keys), RedactJson(property.CurrentValue, keys));
        }

        return (Text(property.OriginalValue), Text(property.CurrentValue));
    }

    /// <summary>
    /// Blanks the values of the named top-level keys of a JSON document. Only those keys are touched: a record's discount stays readable
    /// while its email does not, and a value that is not a JSON object falls back to the plain text the audit already wrote.
    /// </summary>
    private static string? RedactJson(object? value, IReadOnlyCollection<string> keys)
    {
        if (value is not string text)
        {
            return Text(value);
        }

        try
        {
            if (JsonNode.Parse(text) is not JsonObject document)
            {
                return Text(value);
            }

            foreach (var key in keys)
            {
                if (document.ContainsKey(key))
                {
                    document[key] = Personal;
                }
            }

            return document.ToJsonString();
        }
        catch (JsonException)
        {
            return Text(value);
        }
    }

    /// <summary>
    /// Matched by name, so the kernel needs no reference to ASP.NET Core Identity: <c>ProtectedPersonalDataAttribute</c> derives from
    /// <c>PersonalDataAttribute</c> and counts too; <c>NotPersonalDataAttribute</c> also ends with that name but is the opposite
    /// declaration, so it never counts.
    /// </summary>
    private static bool IsPersonal(PropertyInfo property) =>
        property.GetCustomAttributes(inherit: true).Any(attribute =>
            attribute.GetType().Name is not "NotPersonalDataAttribute"
            && attribute.GetType().Name.EndsWith(PersonalDataAttributeName, StringComparison.Ordinal));

    /// <summary>
    /// ASP.NET Core Identity keeps an upper-cased copy of the email and the user name (<c>NormalizedEmail</c>,
    /// <c>NormalizedUserName</c>) without the attribute their source carries. A <c>Normalized&lt;Name&gt;</c> property is the same value
    /// as its <c>&lt;Name&gt;</c> on the same type, so it is personal exactly when that source is.
    /// </summary>
    private static bool IsNormalizedCopyOfPersonal(PropertyInfo property) =>
        property.Name.StartsWith(NormalizedPrefix, StringComparison.Ordinal)
        && property.DeclaringType?.GetProperty(property.Name[NormalizedPrefix.Length..]) is { } source
        && IsPersonal(source);

    private static string? Text(object? value) => value switch
    {
        null => null,
        IStronglyTypedId id => id.Value.ToString(),
        DateTimeOffset moment => moment.ToString("o", CultureInfo.InvariantCulture),
        DateTime moment => moment.ToString("o", CultureInfo.InvariantCulture),
        DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bool flag => flag ? "true" : "false",
        string text => text,
        byte[] => Binary,
        System.Collections.IEnumerable => Collection,
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };

    private static string Key(EntityEntry entry) =>
        string.Join('|', entry.Properties
            .Where(property => property.Metadata.IsPrimaryKey())
            .Select(property => Text(property.CurrentValue ?? property.OriginalValue) ?? string.Empty));

    private static TenantId? TenantOf(EntityEntry entry) =>
        entry.Properties.FirstOrDefault(candidate => candidate.Metadata.ClrType == typeof(TenantId))?.CurrentValue as TenantId?;
}

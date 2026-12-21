using System.Buffers.Text;
using System.Globalization;
using System.Text;
using ErpCore.Modules.Audit.Application;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Modules.Audit.Endpoints;

/// <summary>Reads the audit list's query string and writes its cursor, with a coded 400 for anything that does not parse.</summary>
internal static class AuditWire
{
    public const string FilterInvalid = "audit.filter_invalid";

    public const string CursorInvalid = "audit.cursor_invalid";

    private const int MaxEntityType = 200;

    private const int MaxEntityId = 400;

    private const int MaxAction = 16;

    public static Result<AuditFilter> Filter(string? entityType, string? entityId, string? userId, string? action, string? from, string? to)
    {
        entityType = Trimmed(entityType);
        entityId = Trimmed(entityId);
        action = Trimmed(action);
        if (entityType?.Length > MaxEntityType || entityId?.Length > MaxEntityId || action?.Length > MaxAction)
        {
            return Invalid("A filter value is longer than the field it filters.");
        }

        Guid? user = null;
        if (Trimmed(userId) is { } userText)
        {
            if (!Guid.TryParse(userText, out var parsed))
            {
                return Invalid("userId is a user id (a GUID).");
            }

            user = parsed;
        }

        if (!Moment(from, out var since) || !Moment(to, out var until))
        {
            return Invalid("from and to are ISO 8601 moments, such as 2026-12-01 or 2026-12-01T09:30:00Z.");
        }

        if (since is { } start && until is { } end && start >= end)
        {
            return Invalid("from is before to.");
        }

        return Result.Success(new AuditFilter(entityType, entityId, user, action, since, until));
    }

    public static string Encode(AuditCursor cursor) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"{cursor.OccurredAt.UtcTicks}.{cursor.Id:N}")));

    public static Result<AuditCursor?> Decode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Result.Success<AuditCursor?>(null);
        }

        try
        {
            var parts = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(text)).Split('.');
            if (parts.Length == 2
                && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                && ticks >= DateTimeOffset.MinValue.UtcTicks
                && ticks <= DateTimeOffset.MaxValue.UtcTicks
                && Guid.TryParseExact(parts[1], "N", out var id))
            {
                return Result.Success<AuditCursor?>(new AuditCursor(new DateTimeOffset(ticks, TimeSpan.Zero), id));
            }
        }
        catch (FormatException)
        {
        }

        return Result.Failure<AuditCursor?>(new Error(CursorInvalid, "The cursor is not one this list returned."));
    }

    public static IResult Problem(Error error) =>
        Results.Problem(
            title: error.Message,
            statusCode: StatusCodes.Status400BadRequest,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });

    public static object Entry(AuditEntryView entry) => new
    {
        id = entry.Id,
        entityType = entry.EntityType,
        entityId = entry.EntityId,
        action = entry.Action,
        changes = entry.Changes.Select(change => new { field = change.Field, old = change.Old, @new = change.New }),
        userId = entry.UserId,
        occurredAt = entry.OccurredAt,
        correlationId = entry.CorrelationId,
    };

    private static Result<AuditFilter> Invalid(string message) => Result.Failure<AuditFilter>(new Error(FilterInvalid, message));

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool Moment(string? text, out DateTimeOffset? moment)
    {
        moment = null;
        if (Trimmed(text) is not { } value)
        {
            return true;
        }

        if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
        {
            return false;
        }

        moment = parsed;
        return true;
    }
}

using System.Globalization;
using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Identity.Endpoints;

/// <summary>
/// The current company's own profile and logo: every member may read what their documents print for the seller; only a holder of
/// <c>identity.company.manage</c> (the Admin role) may change it. The display format is read by every member and changed only
/// by a holder of <c>identity.formats.manage</c> (the Admin role, through <c>*</c>).
/// </summary>
internal static class CompanyEndpoints
{
    private const string DisplayFormatInvalid = "identity.display_format_invalid";

    public static RouteGroupBuilder MapCompany(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapGet("/company", GetAsync).RequireAuthorization().ScopeNotLocationData("the settings of the company as a whole");
        group.MapPut("/company", UpdateAsync).RequirePermission(IdentityPermissions.CompanyManage).ScopeNotLocationData("the settings of the company as a whole");
        group.MapPut("/company/legal", UpdateLegalDetailsAsync).RequirePermission(IdentityPermissions.CompanyManage).ScopeNotLocationData("the settings of the company as a whole");
        group.MapPut("/company/logo", SetLogoAsync).RequirePermission(IdentityPermissions.CompanyManage).ScopeNotLocationData("the settings of the company as a whole");
        group.MapGet("/company/session-lifetime", GetSessionLifetimeAsync).RequirePermission(IdentityPermissions.CompanyManage).ScopeNotLocationData("the settings of the company as a whole");
        group.MapPut("/company/session-lifetime", SetSessionLifetimeAsync).RequirePermission(IdentityPermissions.CompanyManage).ScopeNotLocationData("the settings of the company as a whole");
        group.MapGet("/company/calendar", GetCalendarAsync).RequireAuthorization().ScopeNotLocationData("the settings of the company as a whole");
        group.MapPut("/company/time-zone", SetTimeZoneAsync).RequirePermission(IdentityPermissions.CompanyManage).ScopeNotLocationData("the settings of the company as a whole");
        group.MapPut("/company/closed-until", SetClosedUntilAsync).RequirePermission(IdentityPermissions.CompanyManage).ScopeNotLocationData("the settings of the company as a whole");
        group.MapPut("/company/payment-term", SetPaymentTermAsync).RequirePermission(IdentityPermissions.CompanyManage).ScopeNotLocationData("the settings of the company as a whole");
        group.MapGet("/company/display-format", GetDisplayFormatAsync).RequireAuthorization().ScopeNotLocationData("the settings of the company as a whole");
        group.MapPut("/company/display-format", SetDisplayFormatAsync).RequirePermission(IdentityPermissions.FormatsManage).ScopeNotLocationData("the settings of the company as a whole");

        return group;
    }

    /// <summary>
    /// The address comes as stored, not from the profile: the profile drops an address without its first line and city, and the
    /// settings form, which saves back what it reads, would then clear it (GH #284). The country and the base currency are
    /// read-only: they are set when the company is created, and no request changes them (GH #769). The web reads the country to
    /// offer only the print forms the company may use (decision 154); the server refuses the others whatever the web shows.
    /// </summary>
    private static async Task<IResult> GetAsync(
        [FromServices] ITenantProfileQuery profiles,
        [FromServices] ICompanyProfile company,
        CancellationToken cancellationToken)
    {
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (profile is null)
        {
            return Failure(new Error("identity.company_not_found", "The current token names no company."));
        }

        var address = await company.GetAddressAsync(cancellationToken);
        return Results.Ok(new
        {
            name = profile.Name,
            taxId = profile.TaxId,
            addressLine1 = address?.Line1,
            addressLine2 = address?.Line2,
            city = address?.City,
            postalCode = address?.PostalCode,
            email = profile.Email,
            phone = profile.Phone,
            hasLogo = profile.LogoPath is not null,
            iban = profile.Iban,
            secondTaxId = profile.SecondTaxId,
            legalForm = profile.LegalForm,
            issueEQaime = profile.IssueEQaime,
            baseCurrency = profile.BaseCurrency.Code,
            countryCode = profile.CountryCode,
            paymentTermDays = profile.DefaultPaymentTermDays,
        });
    }

    private static async Task<IResult> UpdateAsync(
        [FromBody] CompanyBody body,
        [FromServices] ICompanyProfile company,
        CancellationToken cancellationToken) =>
        ToResult(await company.UpdateAsync(
            new CompanyProfileInput(
                body.Name ?? string.Empty,
                body.TaxId,
                body.AddressLine1,
                body.AddressLine2,
                body.City,
                body.PostalCode,
                body.Email,
                body.Phone),
            cancellationToken));

    /// <summary>
    /// The legal details have their own request, so a web bundle that still saves the eight-field profile never blanks them.
    /// Every field is sent each time: an empty text clears it, and a missing <c>issueEQaime</c> is refused rather than guessed.
    /// </summary>
    private static async Task<IResult> UpdateLegalDetailsAsync(
        [FromBody] LegalDetailsBody body,
        [FromServices] ICompanyProfile company,
        CancellationToken cancellationToken)
    {
        if (body.IssueEQaime is not { } issueEQaime)
        {
            return Failure(new Error("identity.company_invalid", "Say whether the company issues an e-qaimə (issueEQaime)."));
        }

        return ToResult(await company.UpdateLegalDetailsAsync(
            new CompanyLegalDetailsInput(body.Iban, body.SecondTaxId, body.LegalForm, issueEQaime),
            cancellationToken));
    }

    private static async Task<IResult> SetLogoAsync(
        HttpRequest request,
        [FromServices] ICompanyProfile company,
        CancellationToken cancellationToken)
    {
        if (!request.HasFormContentType)
        {
            return Failure(new Error("identity.company_invalid", "Send the logo as multipart form data in a single file field."));
        }

        var form = await request.ReadFormAsync(cancellationToken);
        if (form.Files.Count != 1)
        {
            return Failure(new Error("identity.company_invalid", "Send the logo as multipart form data in a single file field."));
        }

        await using var content = form.Files[0].OpenReadStream();
        return ToResult(await company.SetLogoAsync(content, cancellationToken));
    }

    /// <summary>The absolute session lifetime in hours, with its bounds, for the company settings form (GH #6, T78-08).</summary>
    private static async Task<IResult> GetSessionLifetimeAsync(
        [FromServices] ICompanyProfile company,
        CancellationToken cancellationToken)
    {
        var hours = await company.GetSessionLifetimeAsync(cancellationToken);
        return hours.IsFailure
            ? Failure(hours.Error!)
            : Results.Ok(new { hours = hours.Value, minHours = Domain.Tenant.MinSessionLifetimeHours, maxHours = Domain.Tenant.MaxSessionLifetimeHours });
    }

    /// <summary>A missing <c>hours</c> is refused rather than guessed; the bounds are checked by the service.</summary>
    private static async Task<IResult> SetSessionLifetimeAsync(
        [FromBody] SessionLifetimeBody body,
        [FromServices] ICompanyProfile company,
        CancellationToken cancellationToken) =>
        body.Hours is { } hours
            ? ToResult(await company.SetSessionLifetimeAsync(hours, cancellationToken))
            : Failure(new Error("identity.session_lifetime_invalid", "Send the session lifetime in whole hours (hours)."));

    /// <summary>
    /// Any member: the forms and reports of every member start from the company's today, not the device's (GH #53).
    /// </summary>
    private static async Task<IResult> GetCalendarAsync(
        [FromServices] ITenantProfileQuery profiles,
        [FromServices] IClock clock,
        CancellationToken cancellationToken)
    {
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        return profile is null
            ? Failure(new Error("identity.company_not_found", "The current token names no company."))
            : Results.Ok(new
            {
                timeZone = profile.TimeZone,
                today = CompanyTime.Today(clock.UtcNow, profile.TimeZone),
                closedUntil = profile.ClosedUntil?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            });
    }

    /// <summary>A missing or unknown <c>timeZone</c> is refused rather than guessed; the service checks the closed list.</summary>
    private static async Task<IResult> SetTimeZoneAsync(
        [FromBody] TimeZoneBody body,
        [FromServices] ICompanyProfile company,
        CancellationToken cancellationToken) =>
        ToResult(await company.SetTimeZoneAsync(body.TimeZone, cancellationToken));

    /// <summary>
    /// <c>closedUntil</c> is a date or null, and null reopens every period, so a body without the property is refused rather than
    /// read as null. The service checks that the day is over.
    /// </summary>
    private static async Task<IResult> SetClosedUntilAsync(
        [FromBody] JsonElement body,
        [FromServices] ICompanyProfile company,
        CancellationToken cancellationToken)
    {
        var invalid = new Error("identity.closed_until_invalid", "Send closedUntil as a date (yyyy-MM-dd), or null to reopen.");
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("closedUntil", out var value))
        {
            return Failure(invalid);
        }

        DateOnly? closedUntil = null;
        if (value.ValueKind != JsonValueKind.Null)
        {
            if (value.ValueKind != JsonValueKind.String
                || !DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                return Failure(invalid);
            }

            closedUntil = day;
        }

        return ToResult(await company.SetClosedUntilAsync(closedUntil, cancellationToken));
    }

    /// <summary>
    /// <c>days</c> is a whole number or null, and null puts the 14 days back, so a body without the property is refused rather than
    /// read as null. The service checks the bounds.
    /// </summary>
    private static async Task<IResult> SetPaymentTermAsync(
        [FromBody] JsonElement body,
        [FromServices] ICompanyProfile company,
        CancellationToken cancellationToken)
    {
        int? days = null;
        if (body.ValueKind != JsonValueKind.Object
            || !body.TryGetProperty("days", out var value)
            || (value.ValueKind != JsonValueKind.Null && !TryDays(value, out days)))
        {
            return Failure(new Error("identity.payment_term_invalid", "Send days as a whole number from 0 to 365, or null for 14 days."));
        }

        return ToResult(await company.SetPaymentTermAsync(days, cancellationToken));

        static bool TryDays(JsonElement value, out int? days)
        {
            var read = value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var whole) ? whole : (int?) null;
            days = read;
            return read is not null;
        }
    }

    /// <summary>Any member: the screens of every member print with it. <c>format</c> is null when the company saved none.</summary>
    private static async Task<IResult> GetDisplayFormatAsync(
        [FromServices] IDisplayFormat formats,
        CancellationToken cancellationToken)
    {
        var saved = await formats.GetAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return Failure(saved.Error!);
        }

        using var document = saved.Value is null ? null : JsonDocument.Parse(saved.Value);
        return Results.Ok(new { format = document?.RootElement.Clone() });
    }

    /// <summary>
    /// The body is read raw and capped, so the service sees every property the caller sent (an unknown one is refused) and an
    /// oversized body is never buffered whole.
    /// </summary>
    private static async Task<IResult> SetDisplayFormatAsync(
        HttpRequest request,
        [FromServices] IDisplayFormat formats,
        CancellationToken cancellationToken)
    {
        if (!request.HasJsonContentType())
        {
            return Failure(new Error(DisplayFormatInvalid, "Send the format as application/json."));
        }

        var limit = IDisplayFormat.MaxBodyBytes + 1;
        var buffer = new byte[limit];
        var length = 0;
        int read;
        while (length < limit && (read = await request.Body.ReadAsync(buffer.AsMemory(length, limit - length), cancellationToken)) > 0)
        {
            length += read;
        }

        return ToResult(await formats.SetAsync(buffer.AsMemory(0, length), cancellationToken));
    }

    private static IResult ToResult(Result result) =>
        result.IsSuccess ? Results.NoContent() : Failure(result.Error!);

    private static IResult Failure(Error error) => Results.Problem(
        statusCode: error.Code == "identity.company_not_found"
            ? StatusCodes.Status404NotFound
            : StatusCodes.Status400BadRequest,
        title: error.Message,
        extensions: new Dictionary<string, object?> { ["code"] = error.Code });

    internal sealed record CompanyBody(
        string? Name,
        string? TaxId,
        string? AddressLine1,
        string? AddressLine2,
        string? City,
        string? PostalCode,
        string? Email,
        string? Phone);

    internal sealed record LegalDetailsBody(string? Iban, string? SecondTaxId, string? LegalForm, bool? IssueEQaime);

    internal sealed record SessionLifetimeBody(int? Hours);

    internal sealed record TimeZoneBody(string? TimeZone);
}

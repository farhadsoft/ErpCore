using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Configuration;
using ErpCore.Infrastructure.Email;
using ErpCore.Infrastructure.Hosting;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.RateLimiting;
using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Identity.Domain;
using ErpCore.Modules.Identity.Endpoints;
using ErpCore.Modules.Identity.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore.Models;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ErpCore.Modules.Identity;

/// <summary>Users, companies (tenants), memberships, roles and the OpenIddict token server.</summary>
public sealed class IdentityModule : IModule
{
    public string Name => "Identity";

    public void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<IdentityDbContext>(config);

        // The security events read the request's address and user agent through the accessor.
        services.AddHttpContextAccessor();

        // OpenIddict's server and Data Protection write tokens, email addresses and the raw host session id below Information, so
        // those two categories stay at Information whatever the configuration says (GH #6, F2).
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<LoggerFilterOptions>, SecretLogCategories>());

        // Cookies and the tokens in the email links are protected by Data Protection. The key ring lives in the database (or at
        // DataProtection:KeysPath), so a restart or a second instance keeps every session and every outstanding link valid.
        var dataProtection = services.AddDataProtection().SetApplicationName("ErpCore");
        if (config["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
        {
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        }
        else
        {
            dataProtection.PersistKeysToDbContext<IdentityDbContext>();
        }

        // Each stored key is encrypted with the Data Protection certificate, so a database dump or a copy of the key folder no longer
        // hands over the keys that read the session cookie and the email links (GH #7). Loaded here: a bad file stops startup with one
        // line. Outside Development the certificate is required; Development without it keeps plaintext keys.
        if (config[DataProtectionCertificateOptions.PathKey] is { Length: > 0 } dataProtectionPath)
        {
            dataProtection.ProtectKeysWithCertificate(
                LoadDataProtectionCertificate(dataProtectionPath, config[DataProtectionCertificateOptions.PasswordKey]));
        }

        // A plaintext key that came back after the retirement migration is reported once per start (GH #703, T79-01).
        services.AddHostedService<UnencryptedKeyCheck>();

        services.AddOptions<DataProtectionCertificateOptions>()
            .Bind(config.GetSection(DataProtectionCertificateOptions.Section))
            .Validate<IHostEnvironment>(
                (options, environment) => environment.IsDevelopment() || !string.IsNullOrEmpty(options.Path),
                $"{DataProtectionCertificateOptions.PathKey} is required outside Development — {DataProtectionCertificateOptions.Hint}")
            .ValidateOnStart();
        services.AddIdentityCore<AppUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 12;
                options.Lockout.MaxFailedAccessAttempts = 5;

                // The sign-in page does not use the stored failure count; it locks for this long when the in-memory account
                // limit (RateLimiting:AccountFailures) is used up, see AccountService.PasswordSignInAsync.
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.SignIn.RequireConfirmedEmail = true;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<IdentityDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders()
            .AddTokenProvider<InvitationTokenProvider>(InvitationTokenProvider.ProviderName);

        // In place of the framework's user rules, not beside them: a worker without email would fail "a unique email is required".
        services.RemoveAll<IUserValidator<AppUser>>();
        services.AddScoped<IUserValidator<AppUser>, AccountUserValidator>();

        // The invitation link's token lives as long as an invitation; the invitation's own expiry is checked again when it is used.
        services.AddOptions<InvitationTokenProviderOptions>()
            .Configure<IOptions<InvitationOptions>>((token, invitations) => token.TokenLifespan = invitations.Value.Lifetime);

        // The token server's own login session: a cookie used by /connect/authorize and the account pages, never by the API.
        services.AddAuthentication().AddIdentityCookies();
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<IHostEnvironment>((options, environment) => ConfigureLoginCookie(options, environment));
        services.ConfigureApplicationCookie(options =>
        {
            // A __Host- cookie must have Path=/ and no Domain: without the explicit path the browser would treat it as /Account.
            options.Cookie.Path = "/";
            options.LoginPath = "/Account/Login";
            options.LogoutPath = "/Account/Logout";
            options.AccessDeniedPath = "/Account/Login";
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = true;

            // The sign-in page redirects on its own, through PageUrls.Local. Only this one event is set: the events object stays the
            // one AddIdentityCookies made, with its security-stamp check.
            options.Events.OnRedirectToReturnUrl = _ => Task.CompletedTask;

            // When the password was entered. Every sign-in with this cookie follows a password just typed, and a renewal keeps the
            // cookie's properties and raises no signing-in event, so the time never moves. /connect/authorize measures the company's
            // session lifetime from it (GH #727).
            options.Events.OnSigningIn = context =>
            {
                var now = context.HttpContext.RequestServices.GetRequiredService<IClock>().UtcNow;
                context.Properties.Items.TryAdd(ConnectEndpoints.PasswordTimeItem, now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
                return Task.CompletedTask;
            };
        });

        // The login cookie is checked against the user's security stamp on every request, not every 30 minutes (the framework's
        // default): a cookie from before a password reset then gets no new code from /connect/authorize and opens no account page.
        // Only /connect/authorize and /Account/Invitations read this cookie (the default scheme is the bearer token or the host's
        // session), so only there each request costs the user, user-claim and user-role reads that rebuild the principal, and a
        // re-issued cookie.
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);

        services.AddPermissions(IdentityPermissions.All);
        services.AddAuthorization(options => options.AddPolicy(
            IdentityPolicies.ApplicationSession,
            policy => policy.AddAuthenticationSchemes(IdentityConstants.ApplicationScheme).RequireAuthenticatedUser()));
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IMemberAdmin, MemberAdmin>();
        services.AddScoped<HostSessionRevoker>();
        services.AddOptions<InvitationOptions>()
            .Bind(config.GetSection(InvitationOptions.Section))
            .Validate(
                options => options.ExpiryDays is >= InvitationOptions.MinimumExpiryDays and <= InvitationOptions.MaximumExpiryDays,
                $"{InvitationOptions.Section}:ExpiryDays must be between {InvitationOptions.MinimumExpiryDays} and {InvitationOptions.MaximumExpiryDays} days.")
            .Validate(
                options => options.HasKnownTimeZone,
                $"{InvitationOptions.Section}:DefaultTimeZone must be an IANA time zone id this host knows, such as Asia/Baku.")
            .Validate(
                options => options.PerCompanyPerDay is >= 1 and <= InvitationOptions.MaximumPerCompanyPerDay,
                $"{InvitationOptions.Section}:PerCompanyPerDay must be between 1 and {InvitationOptions.MaximumPerCompanyPerDay}.")
            .Validate(
                options => options.RecipientCooldownMinutes is >= 1 and <= InvitationOptions.MaximumRecipientCooldownMinutes,
                $"{InvitationOptions.Section}:RecipientCooldownMinutes must be between 1 and {InvitationOptions.MaximumRecipientCooldownMinutes} minutes.")
            .ValidateOnStart();
        services.AddOptions<SessionAuditOptions>()
            .Bind(config.GetSection(SessionAuditOptions.Section))
            .Validate(
                options => options.RefreshDedupeSeconds is >= SessionAuditOptions.MinimumRefreshDedupeSeconds and <= SessionAuditOptions.MaximumRefreshDedupeSeconds,
                $"{SessionAuditOptions.Section}:RefreshDedupeSeconds must be between {SessionAuditOptions.MinimumRefreshDedupeSeconds} and {SessionAuditOptions.MaximumRefreshDedupeSeconds} seconds.")
            .Validate(
                options => options.UnknownLoginDedupeSeconds is >= SessionAuditOptions.MinimumRefreshDedupeSeconds and <= SessionAuditOptions.MaximumRefreshDedupeSeconds,
                $"{SessionAuditOptions.Section}:UnknownLoginDedupeSeconds must be between {SessionAuditOptions.MinimumRefreshDedupeSeconds} and {SessionAuditOptions.MaximumRefreshDedupeSeconds} seconds.")
            .ValidateOnStart();
        services.AddScoped<ITenantRoleQuery, TenantRoleQuery>();
        services.AddScoped<ISellingLimitQuery, SellingLimitQuery>();
        services.AddScoped<EmployeeService>();
        services.AddScoped<IEmployeeAdmin>(provider => provider.GetRequiredService<EmployeeService>());
        services.AddScoped<IEmployeeDirectory>(provider => provider.GetRequiredService<EmployeeService>());
        CompanyTime.EnsureAllKnown();
        services.AddScoped<ITenantProfileQuery, TenantProfileQuery>();
        services.AddScoped<IClosingDateLock, ClosingDateLock>();
        services.AddScoped<ITenantDirectory, TenantDirectory>();
        services.AddScoped<ICompanyProfile, CompanyProfileService>();
        services.AddScoped<IDisplayFormat, DisplayFormatService>();
        services.AddScoped<IEmailConfirmationQuery, EmailConfirmationQuery>();
        services.AddSingleton<PublicPages>();
        services.AddScoped<IMembershipDirectory, MembershipDirectory>();
        services.AddScoped<ITenantAccessResolver, CachedTenantAccessResolver>();
        services.AddSingleton<AuthRateLimits>();
        AddEmail(services, config);

        var signingPath = config["Identity:SigningCertificate:Path"];
        var encryptionPath = config["Identity:EncryptionCertificate:Path"];
        if (string.IsNullOrEmpty(signingPath) != string.IsNullOrEmpty(encryptionPath))
        {
            throw new ConfigurationErrorException("Configure both Identity:SigningCertificate:Path and Identity:EncryptionCertificate:Path, or neither (Development only).");
        }

        var certificatesConfigured = !string.IsNullOrEmpty(signingPath);
        var origin = PublicOrigin.Get(config);

        // Loaded here, before OpenIddict's options callback runs: a missing or unreadable file then stops startup with one line, not
        // the first token request with a CryptographicException.
        var signingCertificate = certificatesConfigured
            ? LoadCertificate(signingPath!, config["Identity:SigningCertificate:Password"], "signing")
            : null;
        var encryptionCertificate = certificatesConfigured
            ? LoadCertificate(encryptionPath!, config["Identity:EncryptionCertificate:Password"], "encryption")
            : null;

        services.AddOpenIddict()
            .AddCore(core => core
                .UseEntityFrameworkCore()
                .UseDbContext<IdentityDbContext>()
                .ReplaceDefaultEntities<
                    OpenIddictEntityFrameworkCoreApplication<Guid>,
                    OpenIddictEntityFrameworkCoreAuthorization<Guid>,
                    OpenIddictEntityFrameworkCoreScope<Guid>,
                    OpenIddictEntityFrameworkCoreToken<Guid>,
                    Guid>())
            .AddServer(server =>
            {
                server.SetIssuer(origin);
                server.SetAuthorizationEndpointUris("/connect/authorize");
                server.SetTokenEndpointUris("/connect/token");
                server.SetEndSessionEndpointUris("/connect/endsession");
                server.SetRevocationEndpointUris("/connect/revoke");

                // Authorization code with PKCE is the only interactive flow: the host redeems the code on its backchannel, the
                // browser never receives a token. Refresh tokens keep the host's session alive; client credentials are for future
                // machine clients. The password flow stays off.
                server.AllowAuthorizationCodeFlow().RequireProofKeyForCodeExchange();
                server.AllowRefreshTokenFlow();
                server.AllowClientCredentialsFlow();
                server.RegisterScopes(Scopes.OpenId, Scopes.Email, Scopes.Profile, Scopes.OfflineAccess);

                server.SetAccessTokenLifetime(TimeSpan.FromMinutes(15));

                // Zero leeway: a reused refresh token is refused at once, so a leaked one is detected instead of tolerated.
                server.SetRefreshTokenReuseLeeway(TimeSpan.Zero);
                server.DisableAccessTokenEncryption();

                if (signingCertificate is not null && encryptionCertificate is not null)
                {
                    server.AddSigningCertificate(signingCertificate);
                    server.AddEncryptionCertificate(encryptionCertificate);
                }
                else
                {
                    // Development only: in-memory keys, tokens do not survive a restart.
                    server.AddEphemeralEncryptionKey().AddEphemeralSigningKey();
                }

                var aspNetCore = server.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough();

                // A plain-http origin (local development) has no transport security to require. Production sets an https origin,
                // so OpenIddict keeps refusing plain-http requests there.
                if (origin.Scheme == Uri.UriSchemeHttp)
                {
                    aspNetCore.DisableTransportSecurityRequirement();
                }
            })
            .AddValidation(validation =>
            {
                // The token server and the resource server are the same process: validation needs no backchannel round trip.
                validation.UseLocalServer();
                // A token is taken from the Authorization header only (GH #837): one in a query string ends up in access logs and
                // browser history, and nothing here sends it there or in a form field.
                validation.UseAspNetCore()
                    .DisableAccessTokenExtractionFromQueryString()
                    .DisableAccessTokenExtractionFromBodyForm();
            });

        services.AddHostedService<OpenIddictClientSeeder>();

        // The host's server-side session store (GH #6): the host points its session cookie at it, and the sweep trims what expired.
        services.AddSingleton<HostSessionStore>();
        services.AddSingleton<ITicketStore>(provider => provider.GetRequiredService<HostSessionStore>());
        services.AddHostedService<HostSessionSweepService>();

        services.AddOptions<OpenIddictServerOptions>()
            .Validate<IHostEnvironment>(
                (_, environment) => environment.IsDevelopment() || certificatesConfigured,
                "OpenIddict certificates are required outside Development: set Identity:SigningCertificate:Path and Identity:EncryptionCertificate:Path (see docs/self-hosting.md).")
            .ValidateOnStart();
    }

    public void MapEndpoints(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapConnectEndpoints();
        app.MapGroup("/api/identity").MapTenants().MapMembers().MapCompany().MapEmployees();
    }

    /// <summary>
    /// One PFX from disk, loaded before OpenIddict's options callback runs. A missing path, a wrong password and a file that is not a
    /// PKCS#12 all become the same one-line configuration error, with the setting the operator has to fix.
    /// </summary>
    internal static X509Certificate2 LoadCertificate(string path, string? password, string label) =>
        LoadPfx(path, password, $"OpenIddict {label} certificate", "see docs/self-hosting.md#openiddict-certificates");

    /// <summary>
    /// The certificate that encrypts the Data Protection key ring (<c>DataProtection:Certificate:Path</c>). Same one-line errors as
    /// <see cref="LoadCertificate"/>, naming the setting, plus one more: a certificate without its private key would encrypt keys that
    /// nobody can decrypt after a restart, so it is refused before any key is written.
    /// </summary>
    internal static X509Certificate2 LoadDataProtectionCertificate(string path, string? password)
    {
        var subject = $"Data Protection certificate ({DataProtectionCertificateOptions.PathKey})";
        var certificate = LoadPfx(path, password, subject, DataProtectionCertificateOptions.Hint);
        if (!certificate.HasPrivateKey)
        {
            certificate.Dispose();
            throw new ConfigurationErrorException(
                $"{subject} at {path} has no private key: keys encrypted with it could not be read after a restart — {DataProtectionCertificateOptions.Hint}");
        }

        return certificate;
    }

    /// <summary>
    /// One PFX from disk. A missing path, a wrong password and a file that is not a PKCS#12 all become the same one-line configuration
    /// error, naming what failed and where the documentation is.
    /// </summary>
    private static X509Certificate2 LoadPfx(string path, string? password, string subject, string hint)
    {
        if (!File.Exists(path))
        {
            throw new ConfigurationErrorException($"{subject} not found at {path} — {hint}");
        }

        try
        {
            return X509CertificateLoader.LoadPkcs12FromFile(path, password);
        }
        catch (Exception exception) when (exception is CryptographicException or UnauthorizedAccessException or IOException)
        {
            throw new ConfigurationErrorException(
                $"{subject} at {path} could not be loaded ({exception.Message}) — {hint}",
                exception);
        }
    }

    /// <summary>
    /// The token server's login cookie. Outside Development it carries the <c>__Host-</c> prefix and is Secure-only; Development runs
    /// over plain http, where a browser refuses such a cookie.
    /// </summary>
    private static void ConfigureLoginCookie(CookieAuthenticationOptions options, IHostEnvironment environment)
    {
        var secure = !environment.IsDevelopment();
        options.Cookie.Name = secure ? "__Host-erpcore-identity" : "erpcore-identity";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = secure ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        options.Cookie.SameSite = SameSiteMode.Lax;
    }

    /// <summary>
    /// SMTP when <c>Email:Smtp:Host</c> is set, the log otherwise. Outside Development the host refuses to start without an SMTP
    /// host, so a message with a one-time token is never logged in production.
    /// </summary>
    private static void AddEmail(IServiceCollection services, IConfiguration config)
    {
        // The transport itself comes from Infrastructure (`AddErpEmail`); the options check stays here with the sender that needs it.
        services.AddSingleton<AccountMail>();
        services.AddSingleton<IAccountMailQueue>(provider => provider.GetRequiredService<AccountMail>());
        services.AddSingleton<IAccountMail>(provider => provider.GetRequiredService<AccountMail>());
        services.AddHostedService(provider => provider.GetRequiredService<AccountMail>());
        services.AddSingleton<IErpEmailSender, ErpEmailSender>();
        services.AddOptions<EmailOptions>()
            .Bind(config.GetSection("Email"))
            .Validate<IHostEnvironment>(
                (email, environment) => environment.IsDevelopment() || !string.IsNullOrWhiteSpace(email.Smtp.Host),
                "Email:Smtp:Host is required outside Development (see docs/self-hosting.md).")
            .Validate(
                email => string.IsNullOrWhiteSpace(email.Smtp.Host) || !string.IsNullOrWhiteSpace(email.From),
                "Email:From is required when Email:Smtp:Host is set (see docs/self-hosting.md).")
            .ValidateOnStart();
    }
}

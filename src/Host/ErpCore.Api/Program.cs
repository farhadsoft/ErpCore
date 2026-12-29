using ErpCore.Api.Bff;
using ErpCore.Api.Demo;
using ErpCore.Api.Hosting;
using ErpCore.Api.Licensing;
using ErpCore.Api.Plugins;
using ErpCore.Contracts.V1;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Caching;
using ErpCore.Infrastructure.Email;
using ErpCore.Infrastructure.Configuration;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Messaging;
using ErpCore.Infrastructure.Hosting;
using ErpCore.Infrastructure.Logging;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Infrastructure.Storage;
using ErpCore.Modules.Ai;
using ErpCore.Modules.Audit;
using ErpCore.Modules.Catalog;
using ErpCore.Modules.Identity;
using ErpCore.Modules.Importing;
using ErpCore.Modules.Integration;
using ErpCore.Modules.Inventory;
using ErpCore.Modules.Ledger;
using ErpCore.Modules.Ledger.Handlers;
using ErpCore.Modules.Metadata;
using ErpCore.Modules.Numbering;
using ErpCore.Modules.Parties;
using ErpCore.Modules.Parties.Handlers;
using ErpCore.Modules.Payments;
using ErpCore.Modules.Reporting;
using ErpCore.Modules.Rules;
using ErpCore.Modules.Sales;
using ErpCore.Modules.Studio;
using ErpCore.Api;
using ErpCore.ServiceDefaults;
using JasperFx;

// Container healthcheck: the chiseled image has no curl, so compose runs `dotnet ErpCore.Api.dll --healthcheck`.
if (args.Contains("--healthcheck"))
{
    return await HealthcheckAsync();
}

WebApplication app;
IModule[] modules;

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.AddServiceDefaults();
    builder.Services.AddErpCaching(builder.Configuration);
    builder.Services.AddErpFileStorage(builder.Configuration);
    builder.Services.AddErpEmail(builder.Configuration);
    builder.Services.AddErpAuthorization();
    builder.Services.AddProblemDetails();
    builder.Services.AddHeavyReads(builder.Configuration);
    builder.Services.AddSingleton<ILicenseValidator, CommunityLicenseValidator>();
    builder.Services.AddHostProxyHeaders(builder.Configuration);
    builder.Services.AddHostSecurityHeaders(builder.Configuration);

    // Plugins register first: a plugin may add services a module then depends on, and the later registration wins.
    using var bootstrapLogging = LoggerFactory.Create(logging => logging
        .AddConfiguration(builder.Configuration.GetSection("Logging"))
        .AddConsole()
        .AddErpConsoleFormatter(builder.Configuration));
    var plugins = PluginLoader.Load(builder.Configuration, bootstrapLogging.CreateLogger("ErpCore.Plugins"));
    foreach (var plugin in plugins.Loaded)
    {
        plugin.Register(builder.Services, builder.Configuration);
    }

    // The module list is explicit on purpose: no reflection at startup, and the architecture tests pin every module.
    modules =
    [
        new MetadataModule(),
        new StudioModule(),
        new RulesModule(),
        new IdentityModule(),
        new PartiesModule(),
        new CatalogModule(),
        new InventoryModule(),
        new SalesModule(),
        new PaymentsModule(),
        new ReportingModule(),
        new LedgerModule(),
        new NumberingModule(),
        new AiModule(),
        new IntegrationModule(),
        new ImportingModule(),
        new AuditModule(),
    ];

    foreach (var module in modules)
    {
        module.Register(builder.Services, builder.Configuration);
    }

    // After the modules, on purpose: Wolverine builds the handler graph from the services it can see, so a handler dependency
    // registered later (the module DbContexts, the posting services) would be treated as service location and refused by the default
    // policy. The module assemblies are named here because their handlers are not in this assembly.
    builder.UseErpWolverine(typeof(LedgerModule).Assembly, options =>
    {
        options.Discovery.IncludeAssembly(typeof(PartiesModule).Assembly);

        // The services a generated handler locates instead of receiving as an injected variable: the ledger's posting contract, the
        // retail buyer's naming and the company holder the middleware fills. Naming them keeps Wolverine's default policy, which
        // refuses service location, in force for every other type; another one dead-letters with InvalidServiceLocationException
        // instead of passing silently.
        options.CodeGeneration.AlwaysUseServiceLocationFor<ILedgerPosting>();
        options.CodeGeneration.AlwaysUseServiceLocationFor<IRetailBuyerNaming>();
        options.CodeGeneration.AlwaysUseServiceLocationFor<TenantContext>();

        // TypeLoadMode.Static loads the pre-built handler types from ApplicationAssembly, and `codegen write` in the Docker build
        // writes them into this project (Internal/Generated). Left unset, Wolverine takes the assembly that called UseWolverine, which
        // is ErpCore.Infrastructure: the published image then fails to start with MissingPreBuiltTypesException.
        options.ApplicationAssembly = typeof(Program).Assembly;
    });

    // The host's own session (an OpenID Connect client of the token server plus the cookie the SPA rides on) is registered after the
    // modules, because its scheme is the default one and the Identity module adds its own cookie for /connect/authorize.
    builder.Services.AddBffSession(builder.Configuration, builder.Environment);
    // The demo seed is opt-in and Development-only; it fails the start outside Development, inside this try, as one line and exit 1.
    builder.Services.AddDemoSeed(builder.Configuration, builder.Environment);
    builder.Services.AddHostRateLimiting(builder.Configuration);
    builder.Services.AddRazorPages();
    // The SPA shell must revalidate on every load: a browser must never keep `index.html` or `sw.js` on its own, while the
    // hashed bundles under /assets stay cacheable. Configured through DI, not passed to UseStaticFiles, so a host or a test that
    // sets a different FileProvider keeps it. The fallback serves index.html for a deep link, so everything outside /assets
    // revalidates.
    builder.Services.Configure<Microsoft.AspNetCore.Builder.StaticFileOptions>(options =>
        options.OnPrepareResponse = context =>
        {
            var path = context.Context.Request.Path.Value ?? string.Empty;
            if (!path.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase))
            {
                context.Context.Response.Headers.CacheControl = "no-cache";
            }
        });

    app = builder.Build();
}
catch (ConfigurationErrorException exception)
{
    // A missing certificate, secret or origin is the operator's to fix: one line and exit 1, like the --migrate failure below.
    Console.Error.WriteLine(exception.Message);
    return 1;
}

// Settings that put request or row data into the log are allowed, but each one says so at every start.
LoggingStartupChecks.Run(app.Configuration, app.Services.GetRequiredService<ILoggerFactory>());

if (app.Environment.IsDevelopment())
{
    // The dev loop serves the SPA on 5173 and proxies /connect, /bff and /Account to this API; the origin is what every email
    // link and redirect uses, so a wrong one is visible here before a mailbox opens on a dead port.
    var publicOrigin = PublicOrigin.Get(app.Configuration);
    Log.PublicOrigin(app.Logger, publicOrigin);
}

if (args.Contains("--migrate"))
{
    // The console logger writes from a thread of its own, which dies with the process: without this dispose the last line,
    // the reason for exit 1, can be lost.
    await using var flushed = app;
    try
    {
        await DatabaseMigrator.MigrateAllAsync(app.Services, app.Configuration, app.Lifetime.ApplicationStopping);
        return 0;
    }
    catch (Exception exception)
    {
        app.Logger.MigrationsFailed(exception);
        return 1;
    }
}

if (app.Services.GetServices<IOwnerCommand>().FirstOrDefault(command => args.Contains(command.Argument)) is { } ownerCommand)
{
    await using var flushed = app;
    try
    {
        await DatabaseMigrator.RunAsync(ownerCommand, app.Configuration, app.Lifetime.ApplicationStopping);
        return 0;
    }
    catch (Exception exception)
    {
        app.Logger.OwnerCommandFailed(exception, ownerCommand.Argument);
        return 1;
    }
}

// GH #79: outside Development the serving process holds neither the database owner's login nor a role that can step around
// row-level security or the ledger's triggers. Only for a process that serves: `codegen write` in the image build has no database.
if (!app.Environment.IsDevelopment() && (args is [] || args[0].StartsWith('-') || args[0].Equals("run", StringComparison.OrdinalIgnoreCase)))
{
    try
    {
        await RuntimeRoleCheck.EnsureAsync(app.Configuration, cancellationToken: app.Lifetime.ApplicationStopping);
    }
    catch (ConfigurationErrorException exception)
    {
        Console.Error.WriteLine(exception.Message);
        return 1;
    }
}

if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
{
    try
    {
        await DatabaseMigrator.MigrateAllAsync(app.Services, app.Configuration, app.Lifetime.ApplicationStopping);
    }
    catch (Exception exception)
    {
        // Same shape as --migrate: a refusal such as a migrations role that row-level security filters is the operator's to fix,
        // so the container exits 1 with the reason instead of a raw stack trace.
        app.Logger.MigrationsFailed(exception);
        await app.DisposeAsync();
        return 1;
    }
}

foreach (var module in modules)
{
    module.MapEndpoints(app);
}

app.MapDefaultEndpoints();
app.MapBffEndpoints();
app.MapRazorPages();

// Outermost: one line per request with its route template, status and time, written for every answer below (the exception handler's
// 500 too), and the log scope (company, user, route template) of every other line the request writes.
app.UseMiddleware<RequestLoggingMiddleware>();

// First, so they wrap every other middleware: the antiforgery 400, the rate-limit 429 and the exception handler's 500 carry them too.
app.UseMiddleware<ReferrerPolicyMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();

// Errors are RFC 7807 Problem Details. Outside Development an unhandled exception becomes a 500 problem without its detail;
// Development keeps the developer exception page, which shows the exception.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
}

app.UseForwardedHeaders();
app.UseStatusCodePages();
app.UseRateLimiter();

app.UseAuthentication();

// The token decides the tenant and the user; a company the user no longer belongs to stops the request here.
app.UseMiddleware<TenantResolutionMiddleware>();
app.UseMiddleware<BffAntiforgeryMiddleware>();
app.UseAuthorization();

// A member limited to some locations passes only the routes that say they answer such a member (GH #620). After authorization: a
// missing permission is refused first, and scope never adds a right.
app.UseMiddleware<DataScopeMiddleware>();

// A report, a list without pages and an export hold many rows in memory: one at a time (ERPCO-738). After authorization and the
// scope, so a refused caller never waits.
app.UseMiddleware<HeavyReadMiddleware>();

app.UseDefaultFiles();
app.UseStaticFiles();

// SPA: unknown paths fall back to index.html. An unknown /api route is answered first, as a 404 problem: the SPA's catch-all would
// otherwise return index.html with a 200. A fallback with a literal prefix wins over the catch-all.
app.MapGroup("/api").MapFallback("/{**path}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound));
app.MapFallbackToFile("index.html");

return await app.RunJasperFxCommands(args);

static async Task<int> HealthcheckAsync()
{
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    try
    {
        using var response = await client.GetAsync(new Uri("http://localhost:8080/alive"));
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (HttpRequestException)
    {
        return 1;
    }
    catch (TaskCanceledException)
    {
        return 1;
    }
}

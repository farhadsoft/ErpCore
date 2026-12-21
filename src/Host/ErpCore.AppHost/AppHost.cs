const string AppPassword = "erpcore_app_dev";
const string OwnerPassword = "erpcore";

var builder = DistributedApplication.CreateBuilder(args);

// PostgreSQL runs deploy/postgres/init/01-roles.sql on an empty data volume, which creates erpcore_app (no superuser, no BYPASSRLS).
var postgres = builder.AddPostgres("postgres")
    .WithImageTag("17")
    .WithDataVolume()
    .WithEnvironment("POSTGRES_PASSWORD", OwnerPassword)
    .WithEnvironment("ERPCORE_APP_PASSWORD", AppPassword)
    .WithLifetime(ContainerLifetime.Persistent)
    .WithInitFiles("../../../deploy/postgres/init");

postgres.AddDatabase("erpcore");

var host = postgres.Resource.PrimaryEndpoint.Property(EndpointProperty.Host);
var port = postgres.Resource.PrimaryEndpoint.Property(EndpointProperty.Port);

// Two connection strings, as in production: the app never connects as the owner, so row-level security applies.
var api = builder.AddProject<Projects.ErpCore_Api>("erpcore-app")
    .WithReference(postgres)
    .WaitFor(postgres)
    .WithEnvironment(
        "ConnectionStrings__erpcore",
        ReferenceExpression.Create($"Host={host};Port={port};Database=erpcore;Username=erpcore_app;Password={AppPassword};GSS Encryption Mode=Disable"))
    .WithEnvironment(
        "ConnectionStrings__erpcore_migrations",
        ReferenceExpression.Create($"Host={host};Port={port};Database=erpcore;Username=postgres;Password={OwnerPassword};GSS Encryption Mode=Disable"))
    .WithEnvironment("Database__MigrateOnStartup", "true");

builder.AddViteApp("web", "../../Web/erpcore-web")
    .WithReference(api);

builder.Build().Run();

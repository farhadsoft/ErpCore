namespace ErpCore.Infrastructure.Persistence;

/// <summary>Names under <c>ConnectionStrings:</c> in configuration.</summary>
public static class ConnectionStringNames
{
    /// <summary>Runtime connection. Connects as <c>erpcore_app</c>: never a superuser, never the table owner.</summary>
    public const string Runtime = "erpcore";

    /// <summary>Owner connection, used by migrations only.</summary>
    public const string Migrations = "erpcore_migrations";

    public const string Redis = "redis";
}

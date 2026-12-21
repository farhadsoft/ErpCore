using ErpCore.Infrastructure.Tenancy;

namespace ErpCore.Infrastructure.Logging;

/// <summary>
/// The company, user and route template of the work in progress, for the log. It is the only place a log line takes them from: the
/// console formatter and the OTLP log processor both read it, and neither prints the logger's scopes, so a scope another library opens
/// (ASP.NET Core's <c>RequestPath</c>, for one) never reaches the output. An <see cref="AsyncLocal{T}"/> flows into everything the request
/// or the message handler awaits, and both writers run on the thread that logs.
/// </summary>
public static class ErpLogContext
{
    private static readonly AsyncLocal<ErpLogScope?> Holder = new();

    public static ErpLogScope? Current => Holder.Value;

    /// <summary>Makes <paramref name="scope"/> current until the returned handle is disposed, which puts the previous one back.</summary>
    public static IDisposable Push(ErpLogScope scope)
    {
        var previous = Holder.Value;
        Holder.Value = scope;
        return new Restore(previous);
    }

    private sealed class Restore(ErpLogScope? previous) : IDisposable
    {
        public void Dispose() => Holder.Value = previous;
    }
}

/// <summary>
/// What a log line may say about the work it belongs to. A request reads the company and user from its <see cref="TenantContext"/> when a
/// line is written, because the tenant middleware fills them after this scope opens; a message carries them in the event.
/// </summary>
public sealed class ErpLogScope
{
    private readonly TenantContext? _tenant;
    private readonly Guid? _companyId;
    private readonly Guid? _userId;

    private ErpLogScope(TenantContext? tenant, Guid? companyId, Guid? userId, string? route)
    {
        _tenant = tenant;
        _companyId = companyId;
        _userId = userId;
        Route = route;
    }

    /// <summary>The route template of a request ("unmatched" when no endpoint matched); null for a message.</summary>
    public string? Route { get; }

    public Guid? CompanyId => _tenant is null ? _companyId : _tenant.Current?.Value;

    public Guid? UserId => _tenant is null ? _userId : _tenant.UserId;

    public static ErpLogScope ForRequest(TenantContext? tenant, string route) => new(tenant, null, null, route);

    public static ErpLogScope ForMessage(Guid companyId, Guid? userId) => new(null, companyId, userId, null);
}

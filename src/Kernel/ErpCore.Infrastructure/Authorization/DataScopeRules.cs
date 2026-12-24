using Microsoft.AspNetCore.Builder;

namespace ErpCore.Infrastructure.Authorization;

/// <summary>What a route does about a member who is limited to some locations.</summary>
public enum DataScopeClass
{
    /// <summary>The handler applies <see cref="IDataScope"/>.</summary>
    Filtered,

    /// <summary>A limited member is refused: <c>403 access.out_of_scope</c>.</summary>
    Refused,

    /// <summary>Carries location data and is open to a limited member by a named decision.</summary>
    Open,

    /// <summary>Holds nothing that belongs to a location.</summary>
    NotLocationData,
}

/// <summary>
/// The declaration every <c>/api</c> and <c>/mcp</c> route carries, exactly one each (GH #620). <see cref="DataScopeMiddleware"/>
/// refuses a limited member on a route without it, and the route map test compares every route with its class.
/// </summary>
public sealed record DataScopeRule(DataScopeClass Class, string? Reason = null);

public static class DataScopeRules
{
    public static TBuilder ScopeFiltered<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder => builder.Declare(new DataScopeRule(DataScopeClass.Filtered));

    public static TBuilder ScopeRefused<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder => builder.Declare(new DataScopeRule(DataScopeClass.Refused));

    public static TBuilder ScopeOpen<TBuilder>(this TBuilder builder, string decision)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(decision);

        return builder.Declare(new DataScopeRule(DataScopeClass.Open, decision));
    }

    public static TBuilder ScopeNotLocationData<TBuilder>(this TBuilder builder, string reason)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return builder.Declare(new DataScopeRule(DataScopeClass.NotLocationData, reason));
    }

    private static TBuilder Declare<TBuilder>(this TBuilder builder, DataScopeRule rule)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Add(endpoint => endpoint.Metadata.Add(rule));
        return builder;
    }
}

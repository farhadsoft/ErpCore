using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Infrastructure.HeavyReads;

/// <summary>Marks a route whose answer holds many rows in memory: <see cref="HeavyReadMiddleware"/> runs such routes one at a time.</summary>
public sealed class HeavyReadMetadata(Func<HttpRequest, bool> isSmall)
{
    /// <summary>Whether this request's answer is small, so that it does not wait.</summary>
    public bool IsSmall(HttpRequest request) => isSmall(request);
}

public static class HeavyReadExtensions
{
    /// <summary>The route answers in turn (ERPCO-738).</summary>
    public static TBuilder HeavyRead<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.HeavyRead(static _ => false);

    /// <summary>The route answers in turn, except a request whose answer <paramref name="isSmall"/> says is small.</summary>
    public static TBuilder HeavyRead<TBuilder>(this TBuilder builder, Func<HttpRequest, bool> isSmall)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new HeavyReadMetadata(isSmall));

    /// <summary>Whether the request has one of these query parameters, each of which narrows a list to one thing.</summary>
    public static bool NamesOne(this HttpRequest request, params string[] parameters)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(parameters);
        return parameters.Any(name => !string.IsNullOrEmpty(request.Query[name]));
    }

    /// <summary>Whether <c>from</c> and <c>to</c> ask for one and the same day.</summary>
    public static bool AsksOneDay(this HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var from = request.Query["from"].ToString();
        return from.Length > 0 && from == request.Query["to"].ToString();
    }

    /// <summary>Whether <c>from</c> and <c>to</c> are both given and at most 31 days apart. Only for lists that are small in a month.</summary>
    public static bool AsksOneMonth(this HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Date(request, "from") is { } from && Date(request, "to") is { } to && to.DayNumber - from.DayNumber is >= 0 and <= 31;
    }

    private static DateOnly? Date(HttpRequest request, string name) =>
        DateOnly.TryParse(request.Query[name].ToString(), CultureInfo.InvariantCulture, out var date) ? date : null;

    public static IServiceCollection AddHeavyReads(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(_ => new HeavyReadGate(configuration.GetSection("HeavyReads").Get<HeavyReadLimits>() ?? new HeavyReadLimits()));
        return services;
    }
}

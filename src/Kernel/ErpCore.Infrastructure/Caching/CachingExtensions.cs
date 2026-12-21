using ErpCore.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Infrastructure.Caching;

public static class CachingExtensions
{
    /// <summary>HybridCache with an in-memory L1. Redis becomes the L2 only when <c>ConnectionStrings:redis</c> is set.</summary>
    public static IServiceCollection AddErpCaching(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHybridCache();

        var redis = configuration.GetConnectionString(ConnectionStringNames.Redis);
        if (!string.IsNullOrWhiteSpace(redis))
        {
            services.AddStackExchangeRedisCache(options => options.Configuration = redis);
        }

        return services;
    }
}

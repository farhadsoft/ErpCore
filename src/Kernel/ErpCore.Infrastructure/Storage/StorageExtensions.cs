using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Infrastructure.Storage;

public static class StorageExtensions
{
    /// <summary>Registers <see cref="LocalFileStorage"/> rooted at <c>Storage:Path</c> (default <c>./data/files</c>).</summary>
    public static IServiceCollection AddErpFileStorage(this IServiceCollection services, IConfiguration configuration) =>
        services.AddSingleton<IFileStorage>(new LocalFileStorage(configuration["Storage:Path"] ?? "./data/files"));
}

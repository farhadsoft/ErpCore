using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Contracts.V1;

/// <summary>Entry point of a plugin assembly; the host discovers implementations in <c>/plugins/&lt;name&gt;/&lt;name&gt;.dll</c>.</summary>
public interface IErpPlugin
{
    string Id { get; }

    string Name { get; }

    Version Version { get; }

    /// <summary>The <see cref="ContractsVersion"/> the plugin was built against.</summary>
    Version RequiredContractsVersion { get; }

    void Register(IServiceCollection services, IConfiguration configuration);
}

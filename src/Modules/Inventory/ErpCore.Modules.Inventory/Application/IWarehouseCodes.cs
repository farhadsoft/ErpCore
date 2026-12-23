using ErpCore.Modules.Numbering.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Application;

/// <summary>The company's rule for the codes of its warehouses (GH #771): read it, change it, and see the next code.</summary>
internal interface IWarehouseCodes
{
    /// <summary>The saved rule, or the built-in one (<c>A-001</c>, version 0) for a company that saved none.</summary>
    Task<Result<SeriesFormat>> GetAsync(CancellationToken cancellationToken);

    /// <summary>Saves the rule over the version it was read at. Existing codes stay as they are.</summary>
    Task<Result<SeriesFormat>> SetAsync(SeriesFormatInput input, CancellationToken cancellationToken);

    /// <summary>The code the next warehouse would get today. It reserves nothing.</summary>
    Task<Result<string>> PreviewAsync(CancellationToken cancellationToken);
}

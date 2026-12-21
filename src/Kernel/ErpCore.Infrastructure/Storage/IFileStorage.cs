namespace ErpCore.Infrastructure.Storage;

/// <summary>Stores files under relative, forward-slash separated keys such as <c>tenants/123/logo.png</c>.</summary>
public interface IFileStorage
{
    Task SaveAsync(string path, Stream content, CancellationToken cancellationToken = default);

    Task<Stream> OpenReadAsync(string path, CancellationToken cancellationToken = default);

    Task DeleteAsync(string path, CancellationToken cancellationToken = default);
}

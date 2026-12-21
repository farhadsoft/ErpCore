using System.Text;
using ErpCore.Infrastructure.Storage;

namespace ErpCore.IntegrationTests;

public sealed class LocalFileStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"erpcore-files-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Saved_file_can_be_read_back_and_deleted()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var storage = new LocalFileStorage(_root);

        await storage.SaveAsync("tenants/a/logo.txt", new MemoryStream(Encoding.UTF8.GetBytes("hello")), cancellationToken);
        await using (var stream = await storage.OpenReadAsync("tenants/a/logo.txt", cancellationToken))
        {
            using var reader = new StreamReader(stream);
            Assert.Equal("hello", await reader.ReadToEndAsync(cancellationToken));
        }

        await storage.DeleteAsync("tenants/a/logo.txt", cancellationToken);
        Assert.False(File.Exists(Path.Combine(_root, "tenants", "a", "logo.txt")));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("a/../../outside.txt")]
    [InlineData("/etc/passwd")]
    [InlineData(".")]
    public async Task Keys_that_escape_the_root_are_rejected(string key)
    {
        var storage = new LocalFileStorage(_root);

        await Assert.ThrowsAsync<ArgumentException>(() => storage.SaveAsync(key, new MemoryStream(), TestContext.Current.CancellationToken));
    }
}

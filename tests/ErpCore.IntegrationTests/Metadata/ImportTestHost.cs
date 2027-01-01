using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using ErpCore.Infrastructure.Import;
using ErpCore.Infrastructure.Records;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// One host for the import tests of a class; every test signs up a company of its own. <see cref="BeforeCreate"/> runs inside an
/// import, after its check and right before a row is saved: a test puts there what happens in between, so nothing waits on a clock.
/// </summary>
public sealed class ImportTestHost : IAsyncDisposable
{
    internal BffHarness Harness { get; private set; } = null!;

    internal CapturingLoggerProvider Logs { get; } = new();

    internal Func<JsonObject, Task>? BeforeCreate { get; set; }

    /// <summary>Runs inside a load, after its check and right before the folders of its rows are made.</summary>
    internal Func<Task>? BeforeFolders { get; set; }

    /// <summary>Runs before a party gets its second role.</summary>
    internal Func<Task>? BeforeJoin { get; set; }

    /// <summary>Runs inside the check of a file, right before the records that are there already are looked up.</summary>
    internal Action? BeforeFind { get; set; }

    public async ValueTask EnsureStartedAsync(PostgresFixture postgres)
    {
        BeforeCreate = null;
        BeforeFind = null;
        BeforeFolders = null;
        BeforeJoin = null;
        if (Harness is not null)
        {
            return;
        }

        Harness = new BffHarness(postgres, configureServices: services =>
        {
            // Nothing in the host listens to PartyCreated; without a route it is counted when published, whether or not it is sent.
            services.ConfigureWolverine(options => options.PublishMessage<PartyCreated>().ToLocalQueue("import-test"));
            services.AddSingleton<ILoggerProvider>(Logs);
            services.AddLogging(logging => logging.AddFilter<CapturingLoggerProvider>(null, LogLevel.Trace));
            foreach (var original in services.Where(service => service.ServiceType == typeof(IRecordProvider)).ToList())
            {
                services.Remove(original);
                services.AddScoped<IRecordProvider>(provider => new Interceptor((IRecordProvider)original.ImplementationFactory!(provider), this));
            }
        });
        await Harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (Harness is not null)
        {
            await Harness.DisposeAsync();
        }
    }

    /// <summary>Signs up a company in Azerbaijan and returns its admin's browser. A new company has no default VAT rate until one is chosen.</summary>
    internal async Task<HttpClient> CompanyAsync(bool withDefaultVatRate = true)
    {
        var admin = $"import-{Guid.NewGuid():N}@example.com";
        await Harness.SignUpAsync(admin, "Acme", country: "AZ", currency: "AZN");
        await Harness.ConfirmAsync(admin);
        var browser = Harness.NewBrowser();
        await BffHarness.LoginAsync(browser, admin);
        if (withDefaultVatRate)
        {
            var saved = await BffHarness.PutJsonAsync(browser, "/api/catalog/vat-rates/18", new { isEnabled = true, isDefault = true });
            Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        return browser;
    }

    internal static Task<Answer> ImportAsync(HttpClient browser, string entity, string csv, bool apply, string query = "") =>
        ImportAsync(browser, entity, new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), ImportFormats.CsvContentType, apply, query);

    /// <summary>What the columns of a file would be.</summary>
    internal static Task<Answer> LookAsync(HttpClient browser, string entity, string csv, string query = "") =>
        SendAsync(browser, $"{entity}/import/columns?{query}", new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), ImportFormats.CsvContentType);

    internal static Task<Answer> ImportAsync(
        HttpClient browser, string entity, HttpContent content, string contentType, bool apply, string query = "") =>
        SendAsync(browser, $"{entity}/import?{(apply ? "apply=true&" : string.Empty)}{query}", content, contentType);

    private static async Task<Answer> SendAsync(HttpClient browser, string path, HttpContent content, string contentType)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/metadata/records/{path}") { Content = content };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(browser));
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        var response = await browser.SendAsync(request, TestContext.Current.CancellationToken);
        return new Answer((int)response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>The names of every record of an entity, sorted.</summary>
    internal static async Task<IReadOnlyList<string>> NamesAsync(HttpClient browser, string entity) =>
        [.. (await RecordsAsync(browser, entity)).Select(record => record.GetProperty("data").GetProperty("name").GetString()!).Order(StringComparer.Ordinal)];

    internal static async Task<IReadOnlyList<JsonElement>> RecordsAsync(HttpClient browser, string entity)
    {
        var body = await browser.GetStringAsync($"/api/metadata/records/{entity}?limit=100", TestContext.Current.CancellationToken);
        return [.. BffHarness.Json(body).GetProperty("items").EnumerateArray()];
    }

    internal static byte[] Xlsx(Action<IXLWorksheet> fill)
    {
        using var workbook = new XLWorkbook();
        fill(workbook.Worksheets.Add("Data"));
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private sealed class Interceptor(IRecordProvider inner, ImportTestHost host) : IRecordProvider
    {
        public string Entity => inner.Entity;

        public string ReadPermission => inner.ReadPermission;

        public string WritePermission => inner.WritePermission;

        public int? DigitsOf(string field, JsonObject data, string country) => inner.DigitsOf(field, data, country);

        public Task<RecordSnapshot?> GetAsync(Guid id, CancellationToken ct) => inner.GetAsync(id, ct);

        public Task<bool> ExistsAsync(Guid id, CancellationToken ct) => inner.ExistsAsync(id, ct);

        public Task<string?> HeldCustomValueAsync(string field, IReadOnlyCollection<string> values, CancellationToken ct) =>
            inner.HeldCustomValueAsync(field, values, ct);

        public Task<IReadOnlyList<RecordSnapshot>> QueryAsync(
            RecordQuerySpec spec, IReadOnlyDictionary<string, string> fieldTypes, int take, CancellationToken ct) =>
            inner.QueryAsync(spec, fieldTypes, take, ct);

        public async Task<Result<RecordSnapshot>> CreateAsync(
            JsonObject data, IReadOnlyCollection<string> personalCustomFields, CancellationToken ct)
        {
            if (host.BeforeCreate is { } before)
            {
                await before(data);
            }

            return await inner.CreateAsync(data, personalCustomFields, ct);
        }

        public Task<Result<RecordSnapshot>> UpdateAsync(
            Guid id, int version, JsonObject data, IReadOnlyCollection<string> personalCustomFields, CancellationToken ct) =>
            inner.UpdateAsync(id, version, data, personalCustomFields, ct);

        public Task<IReadOnlyDictionary<string, string>?> DisplayNamesAsync(string field, CancellationToken ct) =>
            inner.DisplayNamesAsync(field, ct);

        public Task<RecordCheck> CheckAsync(JsonObject data, string country, CancellationToken ct) => inner.CheckAsync(data, country, ct);

        public async Task<Result<bool>> JoinAsync(Guid id, CancellationToken ct)
        {
            if (host.BeforeJoin is { } before)
            {
                await before();
            }

            return await inner.JoinAsync(id, ct);
        }

        public Task<IReadOnlyList<RecordMatch>> FindExistingAsync(IReadOnlyList<JsonObject> rows, CancellationToken ct)
        {
            host.BeforeFind?.Invoke();
            return inner.FindExistingAsync(rows, ct);
        }

        public async Task<RecordFolders> FoldersAsync(IReadOnlyList<string> paths, bool create, CancellationToken ct)
        {
            if (create && host.BeforeFolders is { } before)
            {
                await before();
            }

            return await inner.FoldersAsync(paths, create, ct);
        }

        public Task<IReadOnlyList<RecordFieldChoice>> ChoicesAsync(string field, CancellationToken ct) => inner.ChoicesAsync(field, ct);
    }
}

/// <summary>An import's answer: its status and its body, with the parts the tests read.</summary>
internal sealed record Answer(int Status, string Body)
{
    private JsonElement Root { get; } = BffHarness.Json(Body);

    public string? Code => Root.TryGetProperty("code", out var code) ? code.GetString() : null;

    /// <summary>The outcome of every row, in the file's order.</summary>
    public IReadOnlyList<string> Outcomes => [.. Rows.Select(row => row.GetProperty("outcome").GetString()!)];

    public IReadOnlyList<JsonElement> Rows => [.. Root.GetProperty("rows").EnumerateArray()];

    public JsonElement this[string name] => Root.GetProperty(name);

    /// <summary>The problems of the row at <paramref name="index"/>, as <c>field:code</c>.</summary>
    public IReadOnlyList<string> Errors(int index) =>
        [.. Rows[index].GetProperty("errors").EnumerateArray().Select(error => $"{error.GetProperty("field").GetString()}:{error.GetProperty("code").GetString()}")];
}

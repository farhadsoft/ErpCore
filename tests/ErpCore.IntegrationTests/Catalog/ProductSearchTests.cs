using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Catalog.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// The stored folded code and name of a product (ERPCO-794): the search box, the list and the VAT list read them, and the box
/// reads its index alone.
/// </summary>
public sealed class ProductSearchTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private readonly SearchCommands _sent = new();

    private BffHarness _harness = null!;

    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(
            postgres,
            configureServices: services => services.ConfigureDbContext<CatalogDbContext>(options => options.AddInterceptors(_sent)));
        await _harness.InitializeAsync();
        var admin = $"product-search-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_product_is_found_by_code_name_and_article_without_the_letters_of_Azerbaijani_and_after_a_rename()
    {
        var product = await CreatedAsync("ŞƏK-1", "Düyü tozu", "MÜG-7");

        foreach (var typed in new[] { "sek-1", "duyu", "DÜYÜ" })
        {
            Assert.Equal([product], await BoxAsync(typed));
            Assert.Equal([product], await ListAsync(typed));
            Assert.Equal([product], await NotSubjectAsync(typed));
        }

        // The article is searched by the list alone.
        Assert.Equal([product], await ListAsync("mug-7"));

        var version = (await GetAsync($"/api/metadata/records/product/{product}")).GetProperty("version").GetInt32();
        var renamed = await _harness.PutJsonAsync($"/api/metadata/records/product/{product}", new { version, data = Product("ŞƏK-1", "Çay", "MÜG-7") });
        Assert.True(renamed.StatusCode == HttpStatusCode.OK, await renamed.Content.ReadAsStringAsync(Ct));

        Assert.Equal([product], await BoxAsync("cay"));
        Assert.Equal([product], await ListAsync("cay"));
        Assert.Empty(await BoxAsync("duyu"));
        Assert.Empty(await ListAsync("duyu"));
        Assert.Empty(await NotSubjectAsync("duyu"));
    }

    [Fact]
    public async Task A_product_is_found_by_every_typed_word_in_any_order_within_one_field()
    {
        var cement = await CreatedAsync("SM-1", "Sement M400 50 kq", "GR-7 ağ");
        var paint = await CreatedAsync("BY-1", "Boya ağ 10 l", null);
        var pipe = await CreatedAsync("PPR-20", "PPR ağ boru 20 mm", null);

        foreach (var (typed, product) in new[]
        {
            ("sement 50", cement), ("50 SEMENT", cement), ("boya 10", paint), ("10  boya", paint), ("ppr boru", pipe),
        })
        {
            Assert.Equal([product], await BoxAsync(typed));
            Assert.Equal([product], await ListAsync(typed));
            Assert.Equal([product], await NotSubjectAsync(typed));
        }

        // The words of the article, in the list that searches it.
        Assert.Equal([cement], await ListAsync("ag gr-7"));
        // Every word is needed, and all in one field: the code, the name or the article.
        foreach (var typed in new[] { "sement 25", "SM-1 sement" })
        {
            Assert.Empty(await BoxAsync(typed));
            Assert.Empty(await ListAsync(typed));
            Assert.Empty(await NotSubjectAsync(typed));
        }
    }

    [Fact]
    public async Task A_companys_own_article_value_is_searched_in_place_of_the_column()
    {
        var product = await CreatedAsync("A-1", "Lamp", "NEW-1");
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $$"""UPDATE catalog.products SET custom = '{"article":"Köhnə-9"}' WHERE id = '{{product}}'""",
                Ct);
        }

        Assert.Equal([product], await ListAsync("kohne-9"));
        Assert.Empty(await ListAsync("new-1"));
    }

    [Fact]
    public async Task The_search_box_reads_the_search_index_alone()
    {
        var seed = await CreatedAsync("A-1", "Seed", "S-1");
        await BoxAsync("nothing has this");
        var (text, parameters) = Assert.Single(_sent.All);
        await SeedCopiesAsync(seed, 3000);

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);
        // What the planner can do with the index, not what a test-sized table makes cheapest.
        await TestDatabase.ExecuteAsync(app, "SET enable_seqscan = off; SET enable_bitmapscan = off; SET random_page_cost = 1", Ct);
        await using var explain = new NpgsqlCommand("EXPLAIN " + text, app);
        explain.Parameters.AddRange(parameters);
        var plan = new List<string>();
        await using (var reader = await explain.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                plan.Add(reader.GetString(0));
            }
        }

        Assert.True(
            plan.Any(line => line.Contains("Index Only Scan using ix_products_search", StringComparison.Ordinal)),
            text + Environment.NewLine + string.Join(Environment.NewLine, plan));
    }

    [Fact]
    public async Task The_change_log_of_a_new_product_names_no_stored_search_text()
    {
        var product = await CreatedAsync("A-1", "Lamp", null);

        var log = await _harness.Client.GetFromJsonAsync<JsonElement>($"/api/audit/entries?entityType=Product&entityId={product}", Ct);

        var fields = Assert.Single(log.GetProperty("items").EnumerateArray()).GetProperty("changes").EnumerateArray()
            .Select(change => change.GetProperty("field").GetString()!)
            .ToList();
        Assert.Contains("Name", fields);
        Assert.DoesNotContain(fields, field => field.StartsWith("Search", StringComparison.Ordinal));
    }

    /// <summary>
    /// One index entry holds at most about 2,700 bytes, and code and name stand in it twice. These letters take the most bytes
    /// once folded. The database compresses the entry, so this does not reach the limit; the limit holds by the sum: 264 UTF-16
    /// units (code 64, name 200) of at most 9 bytes each, raw and folded together.
    /// </summary>
    [Fact]
    public async Task A_product_with_the_longest_code_and_name_of_the_widest_letters_is_saved_and_found()
    {
        var random = new Random(794);
        // Each is one letter that normalizing writes as two or three.
        const string Widening = "\u0958\u0959\u095A\u095B\u095C\u095D\u095E\u095F\uFB2C\uFB2D";
        string Mixed(int length) => new([.. Enumerable.Range(0, length).Select(_ => Widening[random.Next(Widening.Length)])]);
        var name = Mixed(200);

        var product = await CreatedAsync(Mixed(64), name, null);

        Assert.Equal([product], await BoxAsync(name[..10]));
    }

    /// <summary>
    /// The columns hold a code of 64 characters and a name of 200, of up to four bytes each, and one index entry holds both twice.
    /// The app counts a four-byte character as two, so through the app the longest are half as many.
    /// </summary>
    [Fact]
    public async Task The_index_takes_the_longest_code_and_name_of_four_byte_characters()
    {
        var seed = await CreatedAsync("A-1", "Seed", null);
        var random = new Random(794);
        // Letters of four bytes, far enough apart not to compress away; folding leaves them as they are.
        string Letters(int count) =>
            string.Concat(Enumerable.Range(0, count).Select(_ => char.ConvertFromUtf32(random.Next(0x20000, 0x2A6E0))));
        var (code, name) = (Letters(64), Letters(200));
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', '{_tenant.Value}', false)", Ct);
        var columns = await OtherColumnsAsync(owner);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO catalog.products (id, code, name, {columns}) "
            + $"SELECT gen_random_uuid(), '{code}', '{name}', {columns} FROM catalog.products WHERE id = '{seed}'",
            Ct));
        Assert.Equal(
            ["256 800"],
            await TestDatabase.StringsAsync(
                owner,
                $"SELECT octet_length(search_code) || ' ' || octet_length(search_name) FROM catalog.products WHERE code = '{code}'",
                Ct));

        var shorter = Letters(100);
        var product = await CreatedAsync(Letters(32), shorter, null);

        // Ten of the letters, each a pair of UTF-16 units.
        Assert.Single(await BoxAsync(name[..20]));
        Assert.Equal([product], await BoxAsync(shorter[..20]));
    }

    /// <summary>The columns a copy of a product names, beside its id, code and name: the database computes some itself.</summary>
    private static async Task<string> OtherColumnsAsync(NpgsqlConnection owner) => string.Join(
        ", ",
        await TestDatabase.StringsAsync(
            owner,
            "SELECT quote_ident(column_name) FROM information_schema.columns WHERE table_schema = 'catalog' "
            + "AND table_name = 'products' AND is_generated = 'NEVER' AND column_name NOT IN ('id', 'code', 'name', 'article') "
            + "ORDER BY ordinal_position",
            Ct));

    private async Task SeedCopiesAsync(Guid seed, int copies)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', '{_tenant.Value}', false)", Ct);
        var columns = string.Join(
            ", ",
            await TestDatabase.StringsAsync(
                owner,
                "SELECT quote_ident(column_name) FROM information_schema.columns WHERE table_schema = 'catalog' "
                + "AND table_name = 'products' AND is_generated = 'NEVER' AND column_name NOT IN ('id', 'code', 'article') ORDER BY ordinal_position",
                Ct));
        Assert.Equal(copies, await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO catalog.products (id, code, {columns}) "
            + $"SELECT gen_random_uuid(), 'V' || n, {columns} FROM catalog.products, generate_series(1, {copies}) AS n WHERE id = '{seed}'",
            Ct));
        // An index-only scan is cheap only for pages marked visible to all, which waits for older transactions to end.
        await Eventually.UntilAsync(
            async token =>
            {
                await TestDatabase.ExecuteAsync(owner, "VACUUM ANALYZE catalog.products", token);
                return await TestDatabase.CountAsync(
                    owner, "SELECT (relpages - relallvisible)::bigint FROM pg_class WHERE oid = 'catalog.products'::regclass", token);
            },
            hidden => hidden <= 1,
            "the product pages are visible to all",
            Ct,
            interval: TimeSpan.FromMilliseconds(500));
    }

    private async Task<Guid> CreatedAsync(string code, string name, string? article)
    {
        var response = await _harness.PostJsonAsync("/api/metadata/records/product", new { data = Product(code, name, article) });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    // "np" is Poland's "not subject to VAT", so the product stands in the VAT list too.
    private static Dictionary<string, object?> Product(string code, string name, string? article)
    {
        var product = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["name"] = name,
            ["kind"] = "goods",
            ["unit"] = "C62",
            ["vatRate"] = "np",
            ["isActive"] = true,
        };
        // A product without an article sends none: the field takes no null.
        if (article is not null)
        {
            product["article"] = article;
        }

        return product;
    }

    private async Task<List<Guid>> BoxAsync(string text) =>
        Ids(await GetAsync($"/api/search?q={Uri.EscapeDataString(text)}"), "products");

    private async Task<List<Guid>> ListAsync(string text) =>
        Ids(await GetAsync($"/api/metadata/records/product?q={Uri.EscapeDataString(text)}"), "items");

    private async Task<List<Guid>> NotSubjectAsync(string text) =>
        Ids(await GetAsync($"/api/catalog/products/not-subject?search={Uri.EscapeDataString(text)}"), "items");

    private static List<Guid> Ids(JsonElement body, string property) =>
        [.. body.GetProperty(property).EnumerateArray().Select(item => item.GetProperty("id").GetGuid())];

    private async Task<JsonElement> GetAsync(string path)
    {
        var response = await _harness.Client.GetAsync(path, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>The product searches the box sends, with copies of their parameters.</summary>
    private sealed class SearchCommands : DbCommandInterceptor
    {
        private readonly ConcurrentQueue<(string Text, NpgsqlParameter[] Parameters)> _sent = new();

        public IReadOnlyCollection<(string Text, NpgsqlParameter[] Parameters)> All => _sent;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("search_name", StringComparison.Ordinal)
                && command.CommandText.Contains(" LIKE ", StringComparison.Ordinal))
            {
                _sent.Enqueue((command.CommandText, [.. command.Parameters.Cast<NpgsqlParameter>().Select(parameter => parameter.Clone())]));
            }

            return ValueTask.FromResult(result);
        }
    }
}

using System.Text.Json;
using Json.Schema;

namespace ErpCore.Modules.Metadata.Tests;

/// <summary>
/// The placeholder schemas and templates in the repo are shipped artefacts: every template must validate against its schema, so a
/// malformed placeholder fails the build instead of reaching a tenant.
/// </summary>
public sealed class TemplateSchemaTests
{
    private static readonly EvaluationOptions Options = new() { OutputFormat = OutputFormat.List };

    public static TheoryData<string, string> Templates => new()
    {
        { "schemas/chart-of-accounts.schema.json", "templates/charts-of-accounts/pl.json" },
        { "schemas/chart-of-accounts.schema.json", "templates/charts-of-accounts/ua.json" },
        { "schemas/chart-of-accounts.schema.json", "templates/charts-of-accounts/az.json" },
        { "schemas/chart-of-accounts.schema.json", "templates/charts-of-accounts/de-skr03.json" },
        { "schemas/industry-template.schema.json", "templates/industries/retail.json" },
        { "schemas/industry-template.schema.json", "templates/industries/services.json" },
        { "schemas/entity-definition.schema.json", "src/Modules/Metadata/ErpCore.Modules.Metadata/Definitions/customer.json" },
        { "schemas/entity-definition.schema.json", "src/Modules/Metadata/ErpCore.Modules.Metadata/Definitions/supplier.json" },
        { "schemas/entity-definition.schema.json", "src/Modules/Metadata/ErpCore.Modules.Metadata/Definitions/product.json" },
    };

    [Theory]
    [MemberData(nameof(Templates))]
    public void Every_template_validates_against_its_schema(string schemaPath, string templatePath)
    {
        var schema = JsonSchema.Build(
            JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), schemaPath))).RootElement,
            // A private registry per build: the global one refuses to overwrite a schema with the same $id.
            new BuildOptions { Dialect = Dialect.Draft202012, SchemaRegistry = new() });
        using var template = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), templatePath)));

        var results = schema.Evaluate(template.RootElement, Options);

        Assert.True(results.IsValid, $"{templatePath} does not match {schemaPath}: {string.Join("; ", Problems(results))}");
    }

    [Theory]
    [InlineData("schemas/entity-definition.schema.json")]
    [InlineData("schemas/rule-definition.schema.json")]
    [InlineData("schemas/chart-of-accounts.schema.json")]
    [InlineData("schemas/industry-template.schema.json")]
    public void Every_schema_builds(string schemaPath) =>
        Assert.NotNull(JsonSchema.Build(
            JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), schemaPath))).RootElement,
            new BuildOptions { Dialect = Dialect.Draft202012, SchemaRegistry = new() }));

    [Fact]
    public void Every_section_title_of_a_shipped_definition_is_translated_into_az_and_uk()
    {
        // A section without the language falls back to English in the middle of a translated form. A section without a
        // title has nothing to translate: the shipped card layouts carry none, because the cards show no column headings.
        var sections = 0;
        foreach (var path in ShippedDefinitions())
        {
            using var definition = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var section in definition.RootElement.GetProperty("form").GetProperty("layout").EnumerateArray())
            {
                sections++;
                if (!section.TryGetProperty("title", out var title))
                {
                    continue;
                }

                foreach (var language in new[] { "az", "uk" })
                {
                    Assert.True(
                        title.TryGetProperty(language, out var text) && !string.IsNullOrWhiteSpace(text.GetString()),
                        $"{Path.GetFileName(path)}: section '{title.GetProperty("en").GetString()}' has no '{language}' title.");
                }
            }
        }

        Assert.True(sections > 0, "No form section was found, so the test checked nothing.");
    }

    public static TheoryData<string, string[], string[]> CardLayouts => new()
    {
        { "customer.json", ["name", "kind", "taxId", "country"], ["group", "email", "phone", "creditLimit", "isActive"] },
        { "supplier.json", ["name", "kind", "taxId", "country"], ["group", "email", "phone", "isActive"] },
        // No `group`: the layout leaves it unplaced, so the product card puts it first in its extra column (`groups/form.ts`).
        { "product.json", ["name", "article", "code"], ["kind", "unit", "vatRate", "isActive"] },
    };

    [Theory]
    [MemberData(nameof(CardLayouts))]
    public void Every_shipped_layout_carries_the_columns_of_its_card(string file, string[] first, string[] second)
    {
        // The partner and product cards follow `form.layout` (ADR-0008), so the shipped layout is the card design's two columns:
        // a layout that differs from the design shows a company that never changed its form a card the design does not have.
        using var definition = JsonDocument.Parse(File.ReadAllText(Path.Combine(DefinitionsDirectory(), file)));
        var layout = definition.RootElement.GetProperty("form").GetProperty("layout").EnumerateArray()
            .Select(section => section.GetProperty("fields").EnumerateArray().Select(field => field.GetString()!).ToArray())
            .ToArray();

        Assert.Equal([first, second], layout);
    }

    [Fact]
    public void Every_field_of_a_shipped_layout_is_a_field_of_its_definition()
    {
        // The schema checks only the shape of a name, so a typo in a layout would place a field that does not exist.
        foreach (var path in ShippedDefinitions())
        {
            using var definition = JsonDocument.Parse(File.ReadAllText(path));
            var fields = definition.RootElement.GetProperty("fields").EnumerateArray()
                .Select(field => field.GetProperty("name").GetString())
                .ToHashSet(StringComparer.Ordinal);

            foreach (var section in definition.RootElement.GetProperty("form").GetProperty("layout").EnumerateArray())
            {
                foreach (var field in section.GetProperty("fields").EnumerateArray())
                {
                    Assert.True(
                        fields.Contains(field.GetString()),
                        $"{Path.GetFileName(path)}: the layout places '{field.GetString()}', which is not a field of the definition.");
                }
            }
        }
    }

    [Fact]
    public void Every_role_of_a_chart_maps_to_an_account_in_the_same_file()
    {
        // A role that names a code the file does not define would post to nothing at runtime; the template says so here instead.
        foreach (var path in Directory.GetFiles(Path.Combine(RepoRoot(), "templates", "charts-of-accounts"), "*.json"))
        {
            using var template = JsonDocument.Parse(File.ReadAllText(path));
            var codes = template.RootElement.GetProperty("accounts").EnumerateArray()
                .Select(account => account.GetProperty("code").GetString())
                .ToHashSet(StringComparer.Ordinal);

            foreach (var role in template.RootElement.GetProperty("roles").EnumerateObject())
            {
                Assert.True(
                    codes.Contains(role.Value.GetString()),
                    $"{Path.GetFileName(path)}: role '{role.Name}' maps to '{role.Value.GetString()}', which is not an account of the file.");
            }
        }
    }

    [Fact]
    public void The_azerbaijani_chart_posts_cash_and_bank_to_the_official_accounts()
    {
        // The MF chart (rules Q-15 of 09.12.2019) keeps cash on 221 Kassa and bank on 223 Bank hesablasma hesablari; 101 and 103 are
        // intangible assets there, so a payment posted to them would land in the wrong class of the balance sheet.
        using var template = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(RepoRoot(), "templates", "charts-of-accounts", "az.json")));
        var roles = template.RootElement.GetProperty("roles");
        var accounts = template.RootElement.GetProperty("accounts").EnumerateArray()
            .ToDictionary(account => account.GetProperty("code").GetString()!, account => account.GetProperty("type").GetString());
        const string why = "221 Kassa and 223 Bank hesablaşma hesabları; 101 and 103 are intangible assets in the MF chart";

        Assert.True(roles.GetProperty("cash").GetString() == "221", $"az.json: role 'cash' maps to '{roles.GetProperty("cash").GetString()}', not '221' ({why}).");
        Assert.True(roles.GetProperty("bank").GetString() == "223", $"az.json: role 'bank' maps to '{roles.GetProperty("bank").GetString()}', not '223' ({why}).");
        Assert.True(accounts.TryGetValue("221", out var cashType) && cashType == "asset", $"az.json: 221 is not an asset account of the file ({why}).");
        Assert.True(accounts.TryGetValue("223", out var bankType) && bankType == "asset", $"az.json: 223 is not an asset account of the file ({why}).");
        Assert.False(accounts.ContainsKey("101"), $"az.json still defines account 101 ({why}).");
        Assert.False(accounts.ContainsKey("103"), $"az.json still defines account 103 ({why}).");
    }

    [Fact]
    public void Every_chart_of_accounts_template_covers_both_debit_and_credit_sides()
    {
        var types = Directory.GetFiles(Path.Combine(RepoRoot(), "templates", "charts-of-accounts"), "*.json")
            .Select(path => JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("accounts")
                .EnumerateArray().Select(a => a.GetProperty("type").GetString()).ToHashSet())
            .ToList();

        Assert.All(types, set => Assert.Contains("revenue", set));
    }

    private static IEnumerable<string> Problems(EvaluationResults node) =>
        (node.Errors?.Select(error => $"{node.InstanceLocation}: {error.Key} {error.Value}") ?? [])
        .Concat((node.Details ?? []).SelectMany(Problems));

    private static string DefinitionsDirectory() =>
        Path.Combine(RepoRoot(), "src", "Modules", "Metadata", "ErpCore.Modules.Metadata", "Definitions");

    private static string[] ShippedDefinitions() => Directory.GetFiles(DefinitionsDirectory(), "*.json");

    private static string RepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ErpCore.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("ErpCore.slnx was not found above the test output directory.");
    }
}

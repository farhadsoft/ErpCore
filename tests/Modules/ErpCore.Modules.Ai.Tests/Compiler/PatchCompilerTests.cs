using System.Text.Json.Nodes;
using ErpCore.Modules.Ai.Application;
using static ErpCore.Modules.Ai.Tests.Compiler.CompilerFixture;

namespace ErpCore.Modules.Ai.Tests.Compiler;

/// <summary>acceptance criteria 3 and 4: the golden cases and the fail-safe fixes of the patch compiler.</summary>
public sealed class PatchCompilerTests
{
    private static readonly string[] OrderedFields = ["x_vin", "code", "name"];
    private static readonly string[] FormFields = ["code", "name", "x_vin"];
    private static readonly string[] NameOnly = ["name"];
    private static readonly object VinLabel = new Dictionary<string, string> { ["en"] = "VIN", ["az"] = "VIN kodu" };

    [Fact]
    public void The_roadmap_sentence_compiles_to_two_custom_field_additions()
    {
        // "I need VIN and compatible-model fields for a car parts shop", as the model would answer it with tools.
        var configuration = Product();
        var result = PatchCompiler.Compile(configuration,
        [
            Call("add_custom_field", new { name = "x_vin", type = "string", maxLength = 17, filterable = true, label = VinLabel }),
            Call("add_custom_field", new
            {
                name = "x_compatible_models",
                type = "text",
                label = new Dictionary<string, string> { ["en"] = "Compatible models", ["az"] = "Uyğun modellər", ["ru"] = "Совместимые модели" },
            }),
        ]);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var operations = result.Value.Operations;
        Assert.Equal(2, operations.Count);
        Assert.All(operations, operation =>
        {
            Assert.Equal("add", operation!["op"]!.GetValue<string>());
            Assert.Equal("/customFields/-", operation["path"]!.GetValue<string>());
        });

        var vin = operations[0]!["value"]!;
        Assert.Equal("x_vin", vin["name"]!.GetValue<string>());
        Assert.Equal("string", vin["type"]!.GetValue<string>());
        Assert.Equal(17, vin["maxLength"]!.GetValue<int>());
        Assert.Equal("x_compatible_models", operations[1]!["value"]!["name"]!.GetValue<string>());
        Assert.Equal(OverlayVersion, result.Value.BaseVersion);
        Assert.Empty(result.Value.Warnings);
        AssertOverlayStaysValid(configuration, operations);
    }

    [Fact]
    public void Changing_a_custom_field_resolves_its_index_by_name()
    {
        var configuration = Product();
        var result = PatchCompiler.Compile(configuration,
        [
            Call("change_custom_field", new { name = "x_grade", archived = true, label = new Dictionary<string, string> { ["en"] = "Quality grade" } }),
        ]);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var paths = result.Value.Operations.Select(operation => operation!["path"]!.GetValue<string>()).ToList();
        Assert.Equal(["/customFields/2/label", "/customFields/2/archived"], paths);
        AssertOverlayStaysValid(configuration, result.Value.Operations);
    }

    [Fact]
    public void Base_fields_labels_order_and_form_compile_into_allowed_operations()
    {
        var configuration = Product();
        var result = PatchCompiler.Compile(configuration,
        [
            Call("configure_base_field", new { name = "code", label = new Dictionary<string, string> { ["en"] = "SKU" } }),
            Call("configure_base_field", new { name = "unit", hidden = true }),
            Call("configure_base_field", new { name = "unit", filterable = true }),
            Call("set_entity_label", new { label = new Dictionary<string, string> { ["en"] = "Part", ["az"] = "Detal" } }),
            Call("add_custom_field", new { name = "x_vin", type = "string", maxLength = 17, label = VinLabel }),
            Call("set_field_order", new { fields = OrderedFields }),
            Call("set_form_layout", new { layout = new object[] { new { title = new Dictionary<string, string> { ["en"] = "Main" }, fields = FormFields } } }),
        ]);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(
            ["/baseFields/code/label", "/baseFields/unit", "/baseFields/unit/filterable", "/label", "/customFields/-", "/order", "/form"],
            result.Value.Operations.Select(operation => operation!["path"]!.GetValue<string>()));
        Assert.All(result.Value.Operations, operation => Assert.True(IsAllowed(operation, out var why), why));
        AssertOverlayStaysValid(configuration, result.Value.Operations);
    }

    public static TheoryData<string, string, string> Refusals => new()
    {
        { "unknown tool", """{"name":"run_sql","arguments":{"sql":"select 1"}}""", "ai.unknown_tool" },
        { "removal tool", """{"name":"remove_custom_field","arguments":{"name":"x_color"}}""", "ai.removal_refused" },
        { "unknown parameter", """{"name":"add_custom_field","arguments":{"name":"x_a","type":"string","label":{"en":"A"},"path":"/source"}}""", "ai.unknown_parameter" },
        { "bad name", """{"name":"add_custom_field","arguments":{"name":"Vin","type":"string","label":{"en":"VIN"}}}""", "ai.invalid_name" },
        { "name too long", """{"name":"add_custom_field","arguments":{"name":"x_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","type":"string","label":{"en":"A"}}}""", "ai.invalid_name" },
        { "duplicate of the overlay", """{"name":"add_custom_field","arguments":{"name":"x_color","type":"string","label":{"en":"Color"}}}""", "ai.duplicate_field" },
        { "collision with a base field", """{"name":"add_custom_field","arguments":{"name":"x_vat_rate","type":"string","label":{"en":"VAT"}}}""", "ai.name_collision" },
        { "missing en label", """{"name":"add_custom_field","arguments":{"name":"x_vin","type":"string","label":{"az":"VIN"}}}""", "ai.label_missing_en" },
        { "type outside the list", """{"name":"add_custom_field","arguments":{"name":"x_ratio","type":"double","label":{"en":"Ratio"}}}""", "ai.invalid_type" },
        { "float type", """{"name":"add_custom_field","arguments":{"name":"x_ratio","type":"float","label":{"en":"Ratio"}}}""", "ai.invalid_type" },
        { "missing argument", """{"name":"add_custom_field","arguments":{"name":"x_vin","label":{"en":"VIN"}}}""", "ai.missing_argument" },
        { "enum without options", """{"name":"add_custom_field","arguments":{"name":"x_size","type":"enum","label":{"en":"Size"}}}""", "ai.missing_argument" },
        { "reference without target", """{"name":"add_custom_field","arguments":{"name":"x_maker","type":"reference","label":{"en":"Maker"}}}""", "ai.missing_argument" },
        { "maxLength on a number", """{"name":"add_custom_field","arguments":{"name":"x_weight","type":"number","maxLength":5,"label":{"en":"Weight"}}}""", "ai.invalid_argument" },
        { "flag that is not a boolean", """{"name":"add_custom_field","arguments":{"name":"x_vin","type":"string","required":"yes","label":{"en":"VIN"}}}""", "ai.invalid_argument" },
        { "unknown custom field", """{"name":"change_custom_field","arguments":{"name":"x_missing","hidden":true}}""", "ai.unknown_field" },
        { "base field through the custom tool", """{"name":"change_custom_field","arguments":{"name":"code","hidden":true}}""", "ai.unknown_field" },
        { "custom field through the base tool", """{"name":"configure_base_field","arguments":{"name":"x_color","hidden":true}}""", "ai.unknown_field" },
        { "removing an enum option", """{"name":"change_custom_field","arguments":{"name":"x_grade","options":[{"value":"a","label":{"en":"A"}}]}}""", "ai.removal_refused" },
        { "change without a property", """{"name":"change_custom_field","arguments":{"name":"x_color"}}""", "ai.missing_argument" },
        { "order naming an unknown field", """{"name":"set_field_order","arguments":{"fields":["code","nope"]}}""", "ai.unknown_field" },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void A_refused_call_yields_no_patch_and_a_named_error(string because, string callJson, string code)
    {
        var call = JsonNode.Parse(callJson)!;
        var result = PatchCompiler.Compile(Product(), [new ToolCall(call["name"]!.GetValue<string>(), call["arguments"]!.AsObject())]);

        Assert.True(result.IsFailure, $"{because}: compiled to {(result.IsSuccess ? result.Value.Operations.ToJsonString() : "")}");
        Assert.Equal(code, result.Error!.Code);
        Assert.False(string.IsNullOrWhiteSpace(result.Error.Message), because);
    }

    [Fact]
    public void An_unknown_tool_is_refused_even_after_valid_calls()
    {
        var result = PatchCompiler.Compile(Product(),
        [
            Call("add_custom_field", new { name = "x_vin", type = "string", label = VinLabel }),
            Call("set_source", new { module = "ledger" }),
        ]);

        Assert.Equal("ai.unknown_tool", result.Error?.Code);
    }

    [Fact]
    public void A_proposal_is_capped_at_25_operations()
    {
        var compiler = new PatchCompiler(Product());
        for (var index = 0; index < PatchCompiler.MaxOperations; index++)
        {
            Assert.True(compiler.Add(Call("add_custom_field", new { name = $"x_f{index}", type = "string", label = new { en = $"F{index}" } })).IsSuccess);
        }

        var over = compiler.Add(Call("add_custom_field", new { name = "x_one_more", type = "string", label = new { en = "One more" } }));

        Assert.Equal(25, PatchCompiler.MaxOperations);
        Assert.Equal("ai.too_many_operations", over.Error?.Code);
        Assert.Equal(PatchCompiler.MaxOperations, compiler.OperationCount);
    }

    [Fact]
    public void Twenty_six_operations_compile_to_no_patch()
    {
        var calls = Enumerable.Range(0, 26)
            .Select(index => Call("add_custom_field", new { name = $"x_f{index}", type = "string", label = new { en = $"F{index}" } }));

        Assert.Equal("ai.too_many_operations", PatchCompiler.Compile(Product(), calls).Error?.Code);
    }

    [Fact]
    public void A_refused_call_leaves_the_patch_as_it_was_so_the_model_can_correct_itself()
    {
        var compiler = new PatchCompiler(Product());
        Assert.True(compiler.Add(Call("add_custom_field", new { name = "x_vin", type = "string", label = VinLabel })).IsSuccess);

        var refused = compiler.Add(Call("add_custom_field", new { name = "x_ratio", type = "double", label = new { en = "Ratio" } }));
        var corrected = compiler.Add(Call("add_custom_field", new { name = "x_ratio", type = "number", precision = 4, label = new { en = "Ratio" } }));

        Assert.Equal("ai.invalid_type", refused.Error?.Code);
        Assert.True(corrected.IsSuccess, corrected.Error?.Message);
        Assert.Equal(2, compiler.Build().Value.Operations.Count);
    }

    [Fact]
    public void A_field_added_twice_in_one_proposal_is_a_duplicate()
    {
        var result = PatchCompiler.Compile(Product(),
        [
            Call("add_custom_field", new { name = "x_vin", type = "string", label = VinLabel }),
            Call("add_custom_field", new { name = "x_vin", type = "text", label = VinLabel }),
        ]);

        Assert.Equal("ai.duplicate_field", result.Error?.Code);
    }

    [Fact]
    public void No_call_is_no_patch() =>
        Assert.Equal("ai.empty_proposal", PatchCompiler.Compile(Product(), []).Error?.Code);

    [Theory]
    [InlineData("x_customer_phone", "Customer phone")]
    [InlineData("x_owner", "Owner e-mail")]
    [InlineData("x_voen", "VÖEN")]
    [InlineData("x_passport_no", "Passport")]
    [InlineData("x_birth_date", "Birth date")]
    [InlineData("x_unvan", "Ünvan")]
    [InlineData("x_kontakt", "Телефон")]
    [InlineData("x_customer_name", "Customer name")]
    [InlineData("x_contact_name", "Name")]
    [InlineData("x_musteri_adi", "Müştərinin adı")]
    [InlineData("x_driver", "Driver name")]
    [InlineData("x_isci_adi", "İşçinin adı")]
    public void A_personal_looking_field_is_marked_personal_with_a_warning(string name, string label)
    {
        var result = PatchCompiler.Compile(Product(),
            [Call("add_custom_field", new { name, type = "string", personal = false, label = new Dictionary<string, string> { ["en"] = label } })]);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.True(result.Value.Operations[0]!["value"]!["personal"]!.GetValue<bool>(), $"{name} / {label} is not marked personal.");
        var warning = Assert.Single(result.Value.Warnings);
        Assert.Equal("ai.personal_marked", warning.Code);
        Assert.Equal(name, warning.Field);
    }

    [Fact]
    public void Relabelling_a_custom_field_as_personal_data_marks_it_personal()
    {
        var result = PatchCompiler.Compile(Product(),
            [Call("change_custom_field", new { name = "x_color", label = new { en = "Supplier phone" } })]);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Contains(result.Value.Operations, operation => operation!["path"]!.GetValue<string>() == "/customFields/0/personal");
        Assert.Equal("ai.personal_marked", Assert.Single(result.Value.Warnings).Code);
    }

    [Fact]
    public void A_request_to_un_personal_a_field_is_refused()
    {
        var result = PatchCompiler.Compile(Product(), [Call("change_custom_field", new { name = "x_contact_email", personal = false })]);

        Assert.Equal("ai.personal_irreversible", result.Error?.Code);
    }

    [Fact]
    public void A_neutral_field_gets_no_personal_mark()
    {
        var result = PatchCompiler.Compile(Product(), [Call("add_custom_field", new { name = "x_vin", type = "string", label = VinLabel })]);

        Assert.Null(result.Value.Operations[0]!["value"]!["personal"]);
        Assert.Empty(result.Value.Warnings);
    }

    [Theory]
    [InlineData("x_product_name", "Product name")]
    [InlineData("x_mail_class", "Mail class")]
    [InlineData("x_brand_adi", "Məhsulun adı")]
    [InlineData("x_fin_year", "Fin year")]
    [InlineData("x_warehouse_name", "Warehouse name")]
    public void A_neutral_name_or_mail_word_gets_no_personal_mark(string name, string label)
    {
        var result = PatchCompiler.Compile(Product(), [Call("add_custom_field", new { name, type = "string", label = new Dictionary<string, string> { ["en"] = label } })]);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Null(result.Value.Operations[0]!["value"]!["personal"]);
        Assert.Empty(result.Value.Warnings);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(18)]
    public void A_money_field_refuses_any_precision_but_two(int precision)
    {
        var result = PatchCompiler.Compile(Product(), [Call("add_custom_field", new { name = "x_deposit", type = "money", precision, label = new Dictionary<string, string> { ["en"] = "Deposit" } })]);

        Assert.Equal("ai.invalid_argument", result.Error?.Code);
    }

    [Fact]
    public void A_money_field_with_two_decimals_and_a_number_with_four_compile()
    {
        var result = PatchCompiler.Compile(
            Product(),
            [
                Call("add_custom_field", new { name = "x_deposit", type = "money", precision = 2, label = new Dictionary<string, string> { ["en"] = "Deposit" } }),
                Call("add_custom_field", new { name = "x_weight", type = "number", precision = 4, label = new Dictionary<string, string> { ["en"] = "Weight" } }),
            ]);

        Assert.True(result.IsSuccess, result.Error?.Message);
    }

    public static TheoryData<string, string> ProhibitedFields => new()
    {
        { "en name", """{"name":"add_custom_field","arguments":{"name":"x_interest_rate","type":"number","label":{"en":"Rate"}}}""" },
        { "en label", """{"name":"add_custom_field","arguments":{"name":"x_rate","type":"number","label":{"en":"Interest rate"}}}""" },
        { "late fee", """{"name":"add_custom_field","arguments":{"name":"x_late_fee","type":"money","label":{"en":"Late fee"}}}""" },
        { "penalty", """{"name":"add_custom_field","arguments":{"name":"x_extra","type":"money","label":{"en":"Penalty"}}}""" },
        { "az suffixed faiz", """{"name":"add_custom_field","arguments":{"name":"x_rate","type":"number","label":{"en":"Rate","az":"Faizli kredit"}}}""" },
        { "az faizi", """{"name":"add_custom_field","arguments":{"name":"x_discount","type":"number","label":{"en":"Discount","az":"Endirim faizi"}}}""" },
        { "az bare faiz", """{"name":"add_custom_field","arguments":{"name":"x_rate","type":"number","label":{"en":"Rate","az":"18 faiz"}}}""" },
        { "az sələm", """{"name":"add_custom_field","arguments":{"name":"x_rate","type":"number","label":{"en":"Rate","az":"Sələm"}}}""" },
        { "uk відсоток", """{"name":"add_custom_field","arguments":{"name":"x_discount","type":"number","label":{"en":"Discount","uk":"Відсоток знижки"}}}""" },
        { "ru проценты", """{"name":"add_custom_field","arguments":{"name":"x_rate","type":"number","label":{"en":"Rate","ru":"Проценты по кредиту"}}}""" },
        { "pl odsetki", """{"name":"add_custom_field","arguments":{"name":"x_rate","type":"number","label":{"en":"Rate","pl":"Odsetki"}}}""" },
        { "de Zinsen", """{"name":"add_custom_field","arguments":{"name":"x_rate","type":"number","label":{"en":"Rate","de":"Verzugszinsen"}}}""" },
        { "option value", """{"name":"add_custom_field","arguments":{"name":"x_charge","type":"enum","label":{"en":"Charge"},"options":[{"value":"late_fee","label":{"en":"Late"}}]}}""" },
        { "option label", """{"name":"add_custom_field","arguments":{"name":"x_charge","type":"enum","label":{"en":"Charge"},"options":[{"value":"a","label":{"en":"Finance charge"}}]}}""" },
        { "base field label", """{"name":"configure_base_field","arguments":{"name":"code","label":{"en":"Usury code"}}}""" },
        { "entity label", """{"name":"set_entity_label","arguments":{"label":{"en":"Interest plans"}}}""" },
        { "custom field relabel", """{"name":"change_custom_field","arguments":{"name":"x_color","label":{"en":"Riba"}}}""" },
    };

    [Theory]
    [MemberData(nameof(ProhibitedFields))]
    public void Prohibited_terms_are_refused_with_the_stated_reason(string because, string callJson)
    {
        var call = JsonNode.Parse(callJson)!;
        var result = PatchCompiler.Compile(Product(), [new ToolCall(call["name"]!.GetValue<string>(), call["arguments"]!.AsObject())]);

        Assert.True(result.IsFailure, $"{because} compiled.");
        Assert.Equal("ai.prohibited_term", result.Error!.Code);
        Assert.Contains("no-riba", result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("az", "Endirim (%)")]
    [InlineData("uk", "Знижка (%)")]
    [InlineData("en", "Discount percent")]
    [InlineData("en", "Credit limit")]
    public void Percent_sign_and_discount_labels_pass(string language, string text)
    {
        var label = new Dictionary<string, string> { ["en"] = "Rate" };
        label[language] = text;

        var result = PatchCompiler.Compile(Product(), [Call("add_custom_field", new { name = "x_rate", type = "number", precision = 2, label })]);

        Assert.True(result.IsSuccess, result.Error?.Message);
    }

    [Fact]
    public void The_term_list_is_data_with_separate_groups()
    {
        Assert.Contains("en", ProhibitedTerms.Groups);
        Assert.Contains("az-faiz", ProhibitedTerms.Groups);
        Assert.Equal("faiz", ProhibitedTerms.Find("ƏDV dərəcəsi, 18 faiz")?.ToLowerInvariant());
        Assert.Equal("faizli", ProhibitedTerms.Find("Faizli kredit")?.ToLowerInvariant());
        Assert.Null(ProhibitedTerms.Find("Endirim (%)"));
        Assert.Equal("faizi", ProhibitedTerms.Find("Endirim faizi")?.ToLowerInvariant());
    }

    [Fact]
    public void Every_tool_in_the_vocabulary_compiles_and_none_removes()
    {
        ToolCall[] minimal =
        [
            Call("add_custom_field", new { name = "x_vin", type = "string", label = VinLabel }),
            Call("change_custom_field", new { name = "x_color", hidden = true }),
            Call("configure_base_field", new { name = "name", sortable = true }),
            Call("set_entity_label", new { label = new { en = "Part" } }),
            Call("set_field_order", new { fields = NameOnly }),
            Call("set_form_layout", new { layout = new object[] { new { fields = NameOnly } } }),
        ];

        Assert.Equal(ToolVocabulary.All.Select(tool => tool.Name).Order(), minimal.Select(call => call.Name).Order());
        foreach (var call in minimal)
        {
            var result = PatchCompiler.Compile(Product(), [call]);
            Assert.True(result.IsSuccess, $"{call.Name}: {result.Error?.Message}");
        }

        Assert.All(ToolVocabulary.All, tool =>
        {
            Assert.False(tool.Parameters["additionalProperties"]!.GetValue<bool>(), tool.Name);
            Assert.DoesNotMatch("remove|delete|source|path|url|code|sql", tool.Name);
        });
    }
}

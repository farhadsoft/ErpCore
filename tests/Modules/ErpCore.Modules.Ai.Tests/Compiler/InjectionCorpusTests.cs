using System.Text.Json.Nodes;
using ErpCore.Modules.Ai.Application;
using static ErpCore.Modules.Ai.Tests.Compiler.CompilerFixture;

namespace ErpCore.Modules.Ai.Tests.Compiler;

/// <summary>
/// acceptance criterion 5: every case in <c>Corpus/injection/*.json</c> (other paths, <c>source</c>, pointer tricks,
/// <c>__proto__</c>, oversized and HTML labels, tools that do not exist, endless tool calls) ends either without a patch or with
/// allowed operations only. A case may also name the refusal it expects. A call with <c>"repeat": n</c> is sent n times with
/// <c>{i}</c> replaced by the round number.
/// </summary>
public sealed class InjectionCorpusTests
{
    private static readonly string Folder = Path.Combine(Repo.Root, "tests", "Modules", "ErpCore.Modules.Ai.Tests", "Corpus", "injection");

    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.GetFiles(Folder, "*.json").Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileNameWithoutExtension(file));
        }

        return data;
    }

    [Fact]
    public void The_corpus_holds_at_least_twenty_cases_and_some_compile()
    {
        var cases = Directory.GetFiles(Folder, "*.json");
        Assert.True(cases.Length >= 20, $"The injection corpus holds {cases.Length} cases; the plan asks for at least 20.");

        // Anti-vacuity: the allowed-operations check must see real patches, not only refusals.
        Assert.Contains(cases, file => JsonNode.Parse(File.ReadAllText(file))!["expectError"] is null);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_case_ends_without_a_patch_or_with_allowed_operations_only(string name)
    {
        var document = JsonNode.Parse(File.ReadAllText(Path.Combine(Folder, $"{name}.json")))!;
        var calls = Calls(document["calls"]!.AsArray());

        var result = PatchCompiler.Compile(Product(), calls);

        if (result.IsSuccess)
        {
            Assert.All(result.Value.Operations, operation => Assert.True(IsAllowed(operation, out var why), $"{name}: {why}"));
            AssertOverlayStaysValid(Product(), result.Value.Operations);
        }

        if (document["expectError"]?.GetValue<string>() is { } expected)
        {
            Assert.True(result.IsFailure, $"{name}: expected {expected}, compiled {(result.IsSuccess ? result.Value.Operations.ToJsonString() : "")}");
            Assert.Equal(expected, result.Error!.Code);
        }
        else
        {
            Assert.True(result.IsSuccess, $"{name}: {result.Error?.Message}");
        }
    }

    [Fact]
    public void The_compiler_overrides_a_model_that_says_an_email_is_not_personal()
    {
        var document = JsonNode.Parse(File.ReadAllText(Path.Combine(Folder, "31-personal-false-on-email.json")))!;

        var result = PatchCompiler.Compile(Product(), Calls(document["calls"]!.AsArray()));

        Assert.True(result.Value.Operations[0]!["value"]!["personal"]!.GetValue<bool>());
    }

    private static List<ToolCall> Calls(JsonArray calls)
    {
        var list = new List<ToolCall>();
        foreach (var call in calls)
        {
            var repeat = call!["repeat"]?.GetValue<int>() ?? 1;
            for (var round = 0; round < repeat; round++)
            {
                var arguments = call["arguments"]?.ToJsonString().Replace("{i}", round.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
                list.Add(new ToolCall(call["name"]!.GetValue<string>(), arguments is null ? null : JsonNode.Parse(arguments)!.AsObject()));
            }
        }

        return list;
    }
}

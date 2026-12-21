using System.Net;
using ErpCore.Modules.Ai.Application;
using ErpCore.Modules.Ai.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.AI;

namespace ErpCore.Modules.Ai.Tests.Assistant;

/// <summary>Criterion 6: the assistant loop with a scripted model.</summary>
public sealed class ConfigurationAssistantTests
{
    private const string RoadmapSentence = "I need VIN and compatible-model fields for a car parts shop";

    private static readonly object VinCall = new
    {
        name = "x_vin",
        type = "string",
        maxLength = 17,
        label = new Dictionary<string, string> { ["en"] = "VIN", ["az"] = "VIN kodu" },
    };

    private static readonly object ModelsCall = new
    {
        name = "x_compatible_models",
        type = "text",
        label = new Dictionary<string, string> { ["en"] = "Compatible models", ["az"] = "Uyğun modellər" },
    };

    private static readonly object BadNameCall = new
    {
        name = "vin",
        type = "string",
        label = new Dictionary<string, string> { ["en"] = "VIN" },
    };

    [Fact]
    public async Task The_roadmap_sentence_yields_a_verified_proposal()
    {
        var client = new ScriptedChatClient()
            .ThenCalls(("add_custom_field", VinCall), ("add_custom_field", ModelsCall))
            .ThenText("Added a VIN field and a compatible-models field.");
        var harness = new AssistantHarness(client);

        var result = await harness.ProposeAsync(RoadmapSentence);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var proposal = result.Value;
        Assert.Equal(4, proposal.BaseVersion);
        Assert.Equal(["/customFields/-", "/customFields/-"], proposal.Patch.Operations.Select(operation => operation.Path.ToString()));
        Assert.Equal("Added a VIN field and a compatible-models field.", proposal.Rationale);
        Assert.Single(harness.Previewer.Patches);
        Assert.Equal(2, client.Calls);
    }

    [Fact]
    public async Task A_refused_call_is_explained_once_and_a_corrected_reply_is_accepted()
    {
        var client = new ScriptedChatClient()
            .ThenCalls(("add_custom_field", BadNameCall))
            .ThenCalls(("add_custom_field", VinCall))
            .ThenText("Added a VIN field.");
        var harness = new AssistantHarness(client);

        var result = await harness.ProposeAsync("Add a VIN field");

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Single(result.Value.Patch.Operations);
        var answer = client.Requests[1].Messages.SelectMany(message => message.Contents).OfType<FunctionResultContent>().Single();
        Assert.StartsWith("refused: ", answer.Result as string, StringComparison.Ordinal);
        var accepted = client.Requests[2].Messages.SelectMany(message => message.Contents).OfType<FunctionResultContent>().Last();
        Assert.Equal("ok", accepted.Result);
    }

    [Fact]
    public async Task A_second_refusal_ends_the_proposal_and_nothing_is_previewed()
    {
        var client = new ScriptedChatClient()
            .ThenCalls(("add_custom_field", BadNameCall))
            .ThenCalls(("add_custom_field", BadNameCall))
            .ThenText("unused");
        var harness = new AssistantHarness(client);

        var result = await harness.ProposeAsync("Add a VIN field");

        Assert.Equal(ConfigurationAssistantErrors.ProposalRejected, result.Error?.Code);
        Assert.Empty(harness.Previewer.Patches);
        Assert.Equal(2, client.Calls);
    }

    [Fact]
    public async Task A_preview_refusal_is_explained_once_and_the_next_proposal_starts_from_scratch()
    {
        var refused = Result.Failure<Metadata.Contracts.OverlayPreviewResult>(new Error("metadata.invalid_overlay", "The overlay is not valid."));
        var client = new ScriptedChatClient()
            .ThenCalls(("add_custom_field", VinCall))
            .ThenText("Added a VIN field.")
            .ThenCalls(("add_custom_field", ModelsCall))
            .ThenText("Added a compatible-models field instead.");
        var harness = new AssistantHarness(client, refused, AssistantHarness.Accepted());

        var result = await harness.ProposeAsync("Add a VIN field");

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(2, harness.Previewer.Patches.Count);
        Assert.Contains("x_compatible_models", harness.Previewer.Patches[1].ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain("x_vin", harness.Previewer.Patches[1].ToJsonString(), StringComparison.Ordinal);
        Assert.Contains("The overlay is not valid.", client.Requests[2].AllText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stale_overlay_comes_back_unchanged_without_another_model_call()
    {
        var stale = new Error("metadata.overlay_stale", "The overlay changed.");
        var client = new ScriptedChatClient().ThenCalls(("add_custom_field", VinCall)).ThenText("Added a VIN field.");
        var harness = new AssistantHarness(client, Result.Failure<Metadata.Contracts.OverlayPreviewResult>(stale));

        var result = await harness.ProposeAsync("Add a VIN field");

        Assert.Same(stale, result.Error);
        Assert.Equal(2, client.Calls);
    }

    [Fact]
    public async Task A_text_answer_without_any_change_is_rejected_after_one_reminder()
    {
        var client = new ScriptedChatClient().ThenText("I can only configure this entity.").ThenText("Still nothing.");
        var harness = new AssistantHarness(client);

        var result = await harness.ProposeAsync("Write me a poem");

        Assert.Equal(ConfigurationAssistantErrors.ProposalRejected, result.Error?.Code);
        Assert.Empty(harness.Previewer.Patches);
    }

    [Fact]
    public async Task A_model_that_keeps_calling_tools_stops_after_four_round_trips()
    {
        var client = new ScriptedChatClient(endless: true);
        var harness = new AssistantHarness(client);

        var result = await harness.ProposeAsync("Rename the entity");

        Assert.Equal(ConfigurationAssistantErrors.ProposalRejected, result.Error?.Code);
        Assert.Equal(new AiLimits().MaxRoundTrips, client.Calls);
        Assert.Empty(harness.Previewer.Patches);
    }

    [Fact]
    public async Task A_provider_failure_is_provider_unavailable_and_its_text_goes_nowhere()
    {
        const string echo = "provider echoed: I need VIN fields";
        var client = new ScriptedChatClient().ThenThrow(new HttpRequestException(echo, null, HttpStatusCode.BadGateway));
        var harness = new AssistantHarness(client);

        var result = await harness.ProposeAsync(RoadmapSentence);

        Assert.Equal(ConfigurationAssistantErrors.ProviderUnavailable, result.Error?.Code);
        Assert.DoesNotContain("echoed", result.Error!.Message, StringComparison.Ordinal);
        Assert.All(harness.Logger.Lines, line => Assert.DoesNotContain("echoed", line, StringComparison.Ordinal));
        Assert.Contains(harness.Logger.Lines, line => line.Contains(nameof(HttpRequestException), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task An_empty_instruction_is_invalid_and_no_model_is_called(string instruction)
    {
        var client = new ScriptedChatClient();
        var harness = new AssistantHarness(client);

        var result = await harness.ProposeAsync(instruction);

        Assert.Equal(ConfigurationAssistantErrors.InstructionInvalid, result.Error?.Code);
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public async Task An_instruction_over_the_limit_is_invalid_and_no_model_is_called()
    {
        var client = new ScriptedChatClient();
        var harness = new AssistantHarness(client);

        var result = await harness.ProposeAsync(new string('a', new AiLimits().MaxInstructionLength + 1));

        Assert.Equal(ConfigurationAssistantErrors.InstructionInvalid, result.Error?.Code);
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public async Task Every_request_offers_exactly_the_six_tools_at_temperature_zero_within_the_output_budget()
    {
        var client = new ScriptedChatClient().ThenCalls(("add_custom_field", VinCall)).ThenText("Added a VIN field.");
        var harness = new AssistantHarness(client);

        await harness.ProposeAsync("Add a VIN field");

        Assert.All(client.Requests, request =>
        {
            Assert.Equal(
                ToolVocabulary.All.Select(tool => tool.Name).Order(StringComparer.Ordinal),
                request.Options!.Tools!.Select(tool => tool.Name).Order(StringComparer.Ordinal));
            Assert.Equal(0f, request.Options.Temperature);
            Assert.Equal(new AiLimits().MaxOutputTokens, request.Options.MaxOutputTokens);
        });
    }

    [Fact]
    public async Task The_log_line_holds_counts_and_ids_never_text()
    {
        var client = new ScriptedChatClient()
            .ThenCalls(("add_custom_field", VinCall), ("add_custom_field", ModelsCall))
            .ThenText("Added a VIN field and a compatible-models field.");
        var harness = new AssistantHarness(client);

        await harness.ProposeAsync(RoadmapSentence);

        var line = Assert.Single(harness.Logger.Lines);
        Assert.Contains("ok, 2 round-trips, 2 operations", line, StringComparison.Ordinal);
        Assert.Contains("provider scripted, model scripted-model", line, StringComparison.Ordinal);
        foreach (var text in new[] { "car parts", "VIN", "Compatible", "Uyğun" })
        {
            Assert.DoesNotContain(text, line, StringComparison.Ordinal);
        }
    }
}

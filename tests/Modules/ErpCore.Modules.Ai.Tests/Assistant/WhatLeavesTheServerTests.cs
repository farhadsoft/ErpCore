using ErpCore.Modules.Ai.Application;

namespace ErpCore.Modules.Ai.Tests.Assistant;

/// <summary>
/// Criterion 7: the model gets the parts of Design 5 and nothing else. Canaries in the instruction are masked; the
/// company, the user and their ids never appear; the prompt is pinned by a snapshot so any addition is a reviewed edit.
/// </summary>
public sealed class WhatLeavesTheServerTests
{
    private const string Email = "aysel.mammadova@example.az";
    private const string Phone = "+994 50 123 45 67";
    private const string TaxId = "1403567891";
    private const string Iban = "AZ21NABZ00000000137010001944";

    [Fact]
    public async Task Canaries_in_the_instruction_are_masked_and_no_company_or_user_id_is_sent()
    {
        var client = new ScriptedChatClient()
            .ThenCalls(("add_custom_field", new
            {
                name = "x_vin",
                type = "string",
                label = new Dictionary<string, string> { ["en"] = "VIN" },
            }))
            .ThenText("Added a VIN field.");
        var harness = new AssistantHarness(client);

        await harness.ProposeAsync($"Add a VIN field like the one {Email} ({Phone}, VÖEN {TaxId}, {Iban}) asked for");

        var sent = string.Join("\n", client.Requests.Select(request => request.AllText()));
        foreach (var canary in new[]
                 {
                     Email, "aysel", Phone, "123 45 67", TaxId, Iban,
                     AssistantHarness.Company.Value.ToString(), AssistantHarness.User.ToString(),
                 })
        {
            Assert.DoesNotContain(canary, sent, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("like the one [email] ([phone], VÖEN [number], [iban]) asked for", sent, StringComparison.Ordinal);
        Assert.All(harness.Logger.Lines, line => Assert.DoesNotContain("VÖEN", line, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_prompt_matches_its_reviewed_snapshot()
    {
        var messages = PromptBuilder.Build(
            AssistantHarness.Request("Add a VIN field"),
            await new AssistantHarness.FixedReader().ListAsync(TestContext.Current.CancellationToken),
            "Add a VIN field");
        var actual = string.Join("\n", messages.Select(message => $"## {message.Role.Value}\n{message.Text}")).ReplaceLineEndings("\n") + "\n";
        var path = Path.Combine(Compiler.Repo.Root, "tests", "Modules", "ErpCore.Modules.Ai.Tests", "Assistant", "prompt.product.snapshot.txt");

        if (Environment.GetEnvironmentVariable("ERPCORE_UPDATE_SNAPSHOTS") == "1")
        {
            await File.WriteAllTextAsync(path, actual, TestContext.Current.CancellationToken);
        }

        Assert.True(File.Exists(path), $"Snapshot missing: {path} (set ERPCORE_UPDATE_SNAPSHOTS=1 to write it, then review the diff).");
        Assert.Equal(File.ReadAllText(path).ReplaceLineEndings("\n"), actual);
        Assert.Equal("2026-12-11.1", PromptBuilder.Version);
    }
}

using System.Text.Json.Nodes;

namespace ErpCore.Modules.Ai.Application;

/// <summary>One function call the model asked for: a tool name from <see cref="ToolVocabulary"/> and its JSON arguments.</summary>
internal sealed record ToolCall(string Name, JsonObject? Arguments);

/// <summary>Something the compiler decided on the admin's behalf and wants them to see next to the diff.</summary>
internal sealed record PatchWarning(string Code, string Field, string Message);

/// <summary>
/// The overlay JSON Patch compiled from a proposal's tool calls, for the overlay version it was compiled against. It has not been
/// previewed yet: <see cref="PatchVerifier"/> runs the Studio's own checks on it.
/// </summary>
internal sealed record CompiledPatch(int BaseVersion, JsonArray Operations, IReadOnlyList<PatchWarning> Warnings);

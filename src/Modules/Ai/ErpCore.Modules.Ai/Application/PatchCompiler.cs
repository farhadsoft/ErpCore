using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ai.Application;

/// <summary>
/// Turns the model's tool calls into a JSON Patch over the entity's active overlay (Design 3). Plain code, no model and no
/// I/O. It resolves a custom field's array index by name, refuses unknown tools and parameters, bad, duplicate and colliding names,
/// anything that would remove something, and the no-riba terms, caps a proposal at <see cref="MaxOperations"/> operations, and fixes
/// what must not depend on the model: a personal-looking field is marked personal. Every argument is checked again here; the tool
/// schemas only describe them to the model.
/// <para>
/// One instance compiles one proposal. <see cref="Add"/> takes one call and answers success or the refusal the model is shown so it
/// can correct itself; a refused call leaves the patch as it was. The patch is still previewed afterwards (<see cref="PatchVerifier"/>),
/// so the Studio's own guard, schema and limits stay the backstop.
/// </para>
/// </summary>
internal sealed partial class PatchCompiler
{
    public const int MaxOperations = 25;
    public const int MoneyPrecision = 2;
    public const int MaxNameLength = 50;
    public const int MaxLabelLength = 200;
    public const int MaxLabelLanguages = 20;
    public const int MaxOptions = 100;
    public const int MaxOptionValueLength = 64;
    public const int MaxListLength = 300;
    public const int MaxFormSections = 50;
    public const int MaxTextLength = 100_000;

    private readonly EntityConfiguration _configuration;
    private readonly JsonArray _operations = [];
    private readonly List<PatchWarning> _warnings = [];

    /// <summary>Custom fields of the active overlay, by name: their array index and their current declaration.</summary>
    private readonly Dictionary<string, (int Index, JsonObject Field)> _custom = new(StringComparer.Ordinal);

    /// <summary>Fields of the base definition (the effective definition without the overlay's custom fields).</summary>
    private readonly HashSet<string> _base = new(StringComparer.Ordinal);

    /// <summary>Base fields that already have an entry under <c>/baseFields</c>, so a property can be added into it.</summary>
    private readonly HashSet<string> _baseEntries = new(StringComparer.Ordinal);

    /// <summary>Custom fields added by this proposal.</summary>
    private readonly HashSet<string> _added = new(StringComparer.Ordinal);

    public PatchCompiler(EntityConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _configuration = configuration;

        if (configuration.Overlay["customFields"] is JsonArray customFields)
        {
            for (var index = 0; index < customFields.Count; index++)
            {
                if (customFields[index] is JsonObject field && field["name"]?.GetValue<string>() is { } name)
                {
                    _custom[name] = (index, field);
                }
            }
        }

        foreach (var field in configuration.Definition["fields"] as JsonArray ?? [])
        {
            if (field?["name"]?.GetValue<string>() is { } name && !_custom.ContainsKey(name))
            {
                _base.Add(name);
            }
        }

        if (configuration.Overlay["baseFields"] is JsonObject baseFields)
        {
            foreach (var (name, _) in baseFields)
            {
                _baseEntries.Add(name);
            }
        }
    }

    public int OperationCount => _operations.Count;

    public IReadOnlyList<PatchWarning> Warnings => _warnings;

    /// <summary>Compiles all <paramref name="calls"/>; the first refusal is the result and no patch is returned.</summary>
    public static Result<CompiledPatch> Compile(EntityConfiguration configuration, IEnumerable<ToolCall> calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        var compiler = new PatchCompiler(configuration);
        foreach (var call in calls)
        {
            var applied = compiler.Add(call);
            if (applied.IsFailure)
            {
                return Result.Failure<CompiledPatch>(applied.Error!);
            }
        }

        return compiler.Build();
    }

    /// <summary>Adds one call's operations, or refuses the call and leaves the patch unchanged.</summary>
    public Result Add(ToolCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var step = new Step();
        var refusal = Compile(call, step);
        if (refusal is not null)
        {
            return Result.Failure(refusal);
        }

        if (_operations.Count + step.Operations.Count > MaxOperations)
        {
            return Result.Failure(new Error(
                "ai.too_many_operations",
                $"A proposal may hold at most {MaxOperations} operations; this call would make it {_operations.Count + step.Operations.Count}."));
        }

        foreach (var operation in step.Operations)
        {
            _operations.Add(operation);
        }

        _warnings.AddRange(step.Warnings);
        _added.UnionWith(step.Added);
        _baseEntries.UnionWith(step.BaseEntries);
        return Result.Success();
    }

    /// <summary>The patch so far, or <c>ai.empty_proposal</c> when no call produced an operation.</summary>
    public Result<CompiledPatch> Build() =>
        _operations.Count == 0
            ? Result.Failure<CompiledPatch>(new Error("ai.empty_proposal", "The proposal holds no change."))
            : Result.Success(new CompiledPatch(_configuration.Version, (JsonArray)_operations.DeepClone(), [.. _warnings]));

    private Error? Compile(ToolCall call, Step step)
    {
        var tool = ToolVocabulary.Find(call.Name ?? "");
        if (tool is null)
        {
            return RemovalTool().IsMatch(call.Name ?? "")
                ? new Error("ai.removal_refused", $"Nothing can be removed; '{call.Name}' is not a tool. Archive a custom field with change_custom_field instead.")
                : new Error("ai.unknown_tool", $"'{call.Name}' is not a tool. The tools are: {string.Join(", ", ToolVocabulary.All.Select(t => t.Name))}.");
        }

        var arguments = call.Arguments ?? [];
        var unknown = arguments.Select(argument => argument.Key).Where(key => !tool.ParameterNames.Contains(key)).Order(StringComparer.Ordinal).FirstOrDefault();
        if (unknown is not null)
        {
            return new Error("ai.unknown_parameter", $"{tool.Name} has no parameter '{unknown}'.");
        }

        var missing = tool.RequiredNames.Where(name => arguments[name] is null).Order(StringComparer.Ordinal).FirstOrDefault();
        if (missing is not null)
        {
            return new Error("ai.missing_argument", $"{tool.Name} needs '{missing}'.");
        }

        return tool.Name switch
        {
            ToolVocabulary.AddCustomField => AddCustomField(arguments, step),
            ToolVocabulary.ChangeCustomField => ChangeCustomField(arguments, step),
            ToolVocabulary.ConfigureBaseField => ConfigureBaseField(arguments, step),
            ToolVocabulary.SetEntityLabel => SetEntityLabel(arguments, step),
            ToolVocabulary.SetFieldOrder => SetFieldOrder(arguments, step),
            ToolVocabulary.SetFormLayout => SetFormLayout(arguments, step),
            _ => new Error("ai.unknown_tool", $"'{tool.Name}' has no compiler."),
        };
    }

    private Error? AddCustomField(JsonObject arguments, Step step)
    {
        if (ReadString(arguments, "name", out var name) is { } nameError)
        {
            return nameError;
        }

        if (name.Length > MaxNameLength || !CustomName().IsMatch(name))
        {
            return new Error(
                "ai.invalid_name",
                $"'{Shorten(name)}' is not a custom field name: x_ followed by lower-case words joined by underscores, at most {MaxNameLength} characters.");
        }

        if (Prohibited(name, "name") is { } term)
        {
            return term;
        }

        if (_custom.ContainsKey(name) || _added.Contains(name) || step.Added.Contains(name))
        {
            return new Error("ai.duplicate_field", $"The entity already has a custom field '{name}'; change it with change_custom_field.");
        }

        var collision = _base.FirstOrDefault(field => string.Equals(field, Comparable(name), StringComparison.OrdinalIgnoreCase));
        if (collision is not null)
        {
            return new Error("ai.name_collision", $"'{name}' collides with the built-in field '{collision}'; configure that field instead.");
        }

        if (ReadString(arguments, "type", out var type) is { } typeError)
        {
            return typeError;
        }

        if (!ToolVocabulary.FieldTypes.Contains(type, StringComparer.Ordinal))
        {
            return new Error(
                "ai.invalid_type",
                $"'{Shorten(type)}' is not a field type. The types are: {string.Join(", ", ToolVocabulary.FieldTypes)}; amounts are number or money.");
        }

        if (ReadLabel(arguments["label"], name, out var label) is { } labelError)
        {
            return labelError;
        }

        var field = new JsonObject { ["name"] = name, ["type"] = type, ["label"] = label };

        if (ReadOptionalFlag(arguments, "required", field) is { } requiredError)
        {
            return requiredError;
        }

        if (arguments["maxLength"] is not null)
        {
            if (type is not ("string" or "text"))
            {
                return new Error("ai.invalid_argument", $"maxLength applies to string and text fields, not to '{type}'.");
            }

            if (ReadInteger(arguments, "maxLength", 1, MaxTextLength, out var maxLength) is { } lengthError)
            {
                return lengthError;
            }

            field["maxLength"] = maxLength;
        }

        if (arguments["precision"] is not null)
        {
            if (type is not ("number" or "money"))
            {
                return new Error("ai.invalid_argument", $"precision applies to number and money fields, not to '{type}'.");
            }

            if (ReadInteger(arguments, "precision", 0, 18, out var precision) is { } precisionError)
            {
                return precisionError;
            }

            // Money always has two decimal places: the amount codec refuses any other scale.
            if (type == "money" && precision != MoneyPrecision)
            {
                return new Error("ai.invalid_argument", $"A money field always has {MoneyPrecision} decimal places; use a number field for another precision.");
            }

            field["precision"] = precision;
        }

        if (type == "reference")
        {
            if (arguments["reference"] is null)
            {
                return new Error("ai.missing_argument", "A reference field needs 'reference': the entity it points to.");
            }

            if (ReadString(arguments, "reference", out var reference) is { } referenceError)
            {
                return referenceError;
            }

            if (reference.Length > 64 || !EntityName().IsMatch(reference))
            {
                return new Error("ai.invalid_argument", $"'{Shorten(reference)}' is not an entity name.");
            }

            field["reference"] = reference;
        }
        else if (arguments["reference"] is not null)
        {
            return new Error("ai.invalid_argument", $"reference applies to reference fields, not to '{type}'.");
        }

        if (type == "enum")
        {
            if (arguments["options"] is null)
            {
                return new Error("ai.missing_argument", "An enum field needs 'options'.");
            }

            if (ReadOptions(arguments["options"], name, out var options) is { } optionsError)
            {
                return optionsError;
            }

            field["options"] = options;
        }
        else if (arguments["options"] is not null)
        {
            return new Error("ai.invalid_argument", $"options apply to enum fields, not to '{type}'.");
        }

        foreach (var flag in new[] { "hidden", "filterable", "sortable", "personal" })
        {
            if (ReadOptionalFlag(arguments, flag, field) is { } flagError)
            {
                return flagError;
            }
        }

        if (field["personal"]?.GetValue<bool>() != true && PersonalHint(name, label) is { } hint)
        {
            field["personal"] = true;
            step.Warnings.Add(PersonalWarning(name, hint));
        }

        step.Operations.Add(Operation("/customFields/-", field));
        step.Added.Add(name);
        return null;
    }

    private Error? ChangeCustomField(JsonObject arguments, Step step)
    {
        if (ReadString(arguments, "name", out var name) is { } nameError)
        {
            return nameError;
        }

        if (!_custom.TryGetValue(name, out var existing))
        {
            return new Error("ai.unknown_field", UnknownCustomField(name));
        }

        if (arguments.Count == 1)
        {
            return new Error("ai.missing_argument", "change_custom_field needs at least one property to change.");
        }

        var path = $"/customFields/{existing.Index.ToString(CultureInfo.InvariantCulture)}";
        var alreadyPersonal = existing.Field["personal"] is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;
        var personalNow = alreadyPersonal;

        if (arguments["personal"] is not null)
        {
            if (ReadFlag(arguments, "personal", out var personal) is { } personalError)
            {
                return personalError;
            }

            if (!personal)
            {
                return new Error(
                    "ai.personal_irreversible",
                    $"'{name}' cannot stop being personal data: the audit trail keeps blanking values that were personal.");
            }

            step.Operations.Add(Operation($"{path}/personal", true));
            personalNow = true;
        }

        JsonObject? label = null;
        if (arguments["label"] is not null)
        {
            if (ReadLabel(arguments["label"], name, out label) is { } labelError)
            {
                return labelError;
            }

            step.Operations.Add(Operation($"{path}/label", label));
        }

        if (arguments["options"] is not null)
        {
            if (existing.Field["type"]?.GetValue<string>() != "enum")
            {
                return new Error("ai.invalid_argument", $"'{name}' is not an enum field, so it has no options.");
            }

            if (ReadOptions(arguments["options"], name, out var options) is { } optionsError)
            {
                return optionsError;
            }

            var kept = options.Select(option => option!["value"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
            var dropped = (existing.Field["options"] as JsonArray ?? [])
                .Select(option => option?["value"]?.GetValue<string>())
                .FirstOrDefault(old => old is not null && !kept.Contains(old));
            if (dropped is not null)
            {
                return new Error(
                    "ai.removal_refused",
                    $"The option '{dropped}' of '{name}' cannot be removed: records may hold it. Keep it in the list.");
            }

            step.Operations.Add(Operation($"{path}/options", options));
        }

        foreach (var property in new[] { "hidden", "archived", "filterable", "sortable", "required" })
        {
            if (arguments[property] is null)
            {
                continue;
            }

            if (ReadFlag(arguments, property, out var on) is { } flagError)
            {
                return flagError;
            }

            step.Operations.Add(Operation($"{path}/{property}", on));
        }

        if (!personalNow && label is not null && PersonalHint(name, label) is { } hint)
        {
            step.Operations.Add(Operation($"{path}/personal", true));
            step.Warnings.Add(PersonalWarning(name, hint));
        }

        return null;
    }

    private Error? ConfigureBaseField(JsonObject arguments, Step step)
    {
        if (ReadString(arguments, "name", out var name) is { } nameError)
        {
            return nameError;
        }

        if (!_base.Contains(name))
        {
            return new Error(
                "ai.unknown_field",
                _custom.ContainsKey(name) || _added.Contains(name)
                    ? $"'{name}' is a custom field; change it with change_custom_field."
                    : $"The entity has no built-in field '{Shorten(name)}'.");
        }

        if (arguments.Count == 1)
        {
            return new Error("ai.missing_argument", "configure_base_field needs at least one property to change.");
        }

        var changes = new JsonObject();
        if (arguments["label"] is not null)
        {
            if (ReadLabel(arguments["label"], name, out var label) is { } labelError)
            {
                return labelError;
            }

            changes["label"] = label;
        }

        foreach (var flag in new[] { "hidden", "filterable", "sortable" })
        {
            if (ReadOptionalFlag(arguments, flag, changes) is { } flagError)
            {
                return flagError;
            }
        }

        if (_baseEntries.Contains(name) || step.BaseEntries.Contains(name))
        {
            foreach (var (property, value) in changes)
            {
                step.Operations.Add(Operation($"/baseFields/{name}/{property}", value!.DeepClone()));
            }
        }
        else
        {
            step.Operations.Add(Operation($"/baseFields/{name}", changes));
            step.BaseEntries.Add(name);
        }

        return null;
    }

    private static Error? SetEntityLabel(JsonObject arguments, Step step)
    {
        if (ReadLabel(arguments["label"], "the entity", out var label) is { } labelError)
        {
            return labelError;
        }

        step.Operations.Add(Operation("/label", label));
        return null;
    }

    private Error? SetFieldOrder(JsonObject arguments, Step step)
    {
        if (ReadNames(arguments["fields"], "fields", out var names) is { } namesError)
        {
            return namesError;
        }

        step.Operations.Add(Operation("/order", names));
        return null;
    }

    private Error? SetFormLayout(JsonObject arguments, Step step)
    {
        if (arguments["layout"] is not JsonArray sections || sections.Count == 0 || sections.Count > MaxFormSections)
        {
            return new Error("ai.invalid_argument", $"layout is a list of 1 to {MaxFormSections} sections.");
        }

        var layout = new JsonArray();
        foreach (var node in sections)
        {
            if (node is not JsonObject section)
            {
                return new Error("ai.invalid_argument", "Each layout section is an object with 'fields' and an optional 'title'.");
            }

            var extra = section.Select(property => property.Key).FirstOrDefault(key => key is not ("title" or "fields"));
            if (extra is not null)
            {
                return new Error("ai.unknown_parameter", $"A layout section has no parameter '{Shorten(extra)}'.");
            }

            var built = new JsonObject();
            if (section["title"] is not null)
            {
                if (ReadLabel(section["title"], "a form section", out var title) is { } titleError)
                {
                    return titleError;
                }

                built["title"] = title;
            }

            if (ReadNames(section["fields"], "layout fields", out var fields) is { } fieldsError)
            {
                return fieldsError;
            }

            built["fields"] = fields;
            layout.Add(built);
        }

        step.Operations.Add(Operation("/form", new JsonObject { ["layout"] = layout }));
        return null;
    }

    private Error? ReadNames(JsonNode? node, string what, out JsonArray names)
    {
        names = [];
        if (node is not JsonArray list || list.Count == 0 || list.Count > MaxListLength)
        {
            return new Error("ai.invalid_argument", $"{what} is a list of 1 to {MaxListLength} field names.");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in list)
        {
            if (item is not JsonValue value || value.GetValueKind() != JsonValueKind.String)
            {
                return new Error("ai.invalid_argument", $"{what} holds something that is not a field name.");
            }

            var name = value.GetValue<string>();
            if (!_base.Contains(name) && !_custom.ContainsKey(name) && !_added.Contains(name))
            {
                return new Error("ai.unknown_field", $"The entity has no field '{Shorten(name)}'.");
            }

            if (!seen.Add(name))
            {
                return new Error("ai.invalid_argument", $"{what} names '{name}' twice.");
            }

            names.Add(name);
        }

        return null;
    }

    private static Error? ReadLabel(JsonNode? node, string field, out JsonObject label)
    {
        label = [];
        if (node is not JsonObject texts || texts.Count == 0)
        {
            return new Error("ai.invalid_label", $"The label of {field} is an object from language tag to text.");
        }

        if (texts.Count > MaxLabelLanguages)
        {
            return new Error("ai.invalid_label", $"The label of {field} may have at most {MaxLabelLanguages} languages.");
        }

        if (texts["en"] is null)
        {
            return new Error("ai.label_missing_en", $"The label of {field} needs an English (en) text.");
        }

        foreach (var (language, value) in texts)
        {
            if (!LanguageTag().IsMatch(language))
            {
                return new Error("ai.invalid_label", $"'{Shorten(language)}' in the label of {field} is not a language tag.");
            }

            if (value is not JsonValue text || text.GetValueKind() != JsonValueKind.String)
            {
                return new Error("ai.invalid_label", $"The {language} label of {field} is not text.");
            }

            var content = text.GetValue<string>();
            if (string.IsNullOrWhiteSpace(content) || content.Length > MaxLabelLength)
            {
                return new Error("ai.invalid_label", $"The {language} label of {field} is empty or longer than {MaxLabelLength} characters.");
            }

            if (content.Any(character => character is '<' or '>' || char.IsControl(character)))
            {
                return new Error("ai.invalid_label", $"The {language} label of {field} is plain text: no markup and no control characters.");
            }

            if (Prohibited(content, $"the {language} label of {field}") is { } term)
            {
                return term;
            }

            label[language] = content.Trim();
        }

        return null;
    }

    private static Error? ReadOptions(JsonNode? node, string field, out JsonArray options)
    {
        options = [];
        if (node is not JsonArray list || list.Count == 0 || list.Count > MaxOptions)
        {
            return new Error("ai.invalid_argument", $"The options of '{field}' are a list of 1 to {MaxOptions} entries.");
        }

        var values = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in list)
        {
            if (item is not JsonObject option)
            {
                return new Error("ai.invalid_argument", $"Each option of '{field}' is an object with 'value' and 'label'.");
            }

            var extra = option.Select(property => property.Key).FirstOrDefault(key => key is not ("value" or "label"));
            if (extra is not null)
            {
                return new Error("ai.unknown_parameter", $"An option of '{field}' has no parameter '{Shorten(extra)}'.");
            }

            if (option["value"] is not JsonValue raw || raw.GetValueKind() != JsonValueKind.String)
            {
                return new Error("ai.invalid_argument", $"Each option of '{field}' needs a text 'value'.");
            }

            var value = raw.GetValue<string>();
            if (value.Length > MaxOptionValueLength || !OptionValue().IsMatch(value))
            {
                return new Error(
                    "ai.invalid_argument",
                    $"'{Shorten(value)}' is not an option value of '{field}': letters, digits, '_', '-' and '.', at most {MaxOptionValueLength} characters.");
            }

            if (!values.Add(value))
            {
                return new Error("ai.invalid_argument", $"The option '{value}' of '{field}' is listed twice.");
            }

            if (Prohibited(value, $"an option of '{field}'") is { } term)
            {
                return term;
            }

            if (ReadLabel(option["label"], $"the option '{value}' of '{field}'", out var label) is { } labelError)
            {
                return labelError;
            }

            options.Add(new JsonObject { ["value"] = value, ["label"] = label });
        }

        return null;
    }

    private static Error? ReadString(JsonObject arguments, string name, out string value)
    {
        value = "";
        if (arguments[name] is not JsonValue raw || raw.GetValueKind() != JsonValueKind.String)
        {
            return new Error("ai.invalid_argument", $"'{name}' is text.");
        }

        value = raw.GetValue<string>();
        return null;
    }

    private static Error? ReadFlag(JsonObject arguments, string name, out bool value)
    {
        value = false;
        if (arguments[name] is not JsonValue raw || raw.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
        {
            return new Error("ai.invalid_argument", $"'{name}' is true or false.");
        }

        value = raw.GetValue<bool>();
        return null;
    }

    private static Error? ReadOptionalFlag(JsonObject arguments, string name, JsonObject target)
    {
        if (arguments[name] is null)
        {
            return null;
        }

        if (ReadFlag(arguments, name, out var value) is { } error)
        {
            return error;
        }

        target[name] = value;
        return null;
    }

    private static Error? ReadInteger(JsonObject arguments, string name, int minimum, int maximum, out int value)
    {
        value = 0;
        if (arguments[name] is not JsonValue raw
            || raw.GetValueKind() != JsonValueKind.Number
            || !raw.TryGetValue(out value)
            || value < minimum
            || value > maximum)
        {
            value = 0;
            return new Error("ai.invalid_argument", $"'{name}' is a whole number from {minimum} to {maximum}.");
        }

        return null;
    }

    private static Error? Prohibited(string text, string where) =>
        ProhibitedTerms.Find(text) is { } word
            ? new Error(
                "ai.prohibited_term",
                $"'{word}' in {where} is refused: ErpCore does not generate interest, late-fee or penalty fields (no-riba rule).")
            : null;

    private static string? PersonalHint(string name, JsonObject label) =>
        PersonalDataHints.Find(name)
        ?? label.Select(text => PersonalDataHints.Find(text.Value?.GetValue<string>())).FirstOrDefault(hit => hit is not null);

    private static PatchWarning PersonalWarning(string field, string hint) =>
        new("ai.personal_marked", field, $"'{field}' looks like personal data ('{hint}'), so it is marked personal and stays personal.");

    private string UnknownCustomField(string name) =>
        _added.Contains(name)
            ? $"'{name}' is added by this proposal; set its properties in add_custom_field."
            : _base.Contains(name)
                ? $"'{name}' is a built-in field; change it with configure_base_field."
                : $"The entity has no custom field '{Shorten(name)}'.";

    /// <summary>A custom name as a base field would spell it: <c>x_tax_id</c> compares with <c>taxId</c>.</summary>
    private static string Comparable(string customName) => customName[2..].Replace("_", "", StringComparison.Ordinal);

    private static JsonObject Operation(string path, JsonNode? value) =>
        new() { ["op"] = "add", ["path"] = path, ["value"] = value };

    /// <summary>Model text is echoed back in refusals, so it is cut short there.</summary>
    private static string Shorten(string text) => text.Length <= 60 ? text : string.Concat(text.AsSpan(0, 60), "…");

    [GeneratedRegex("^x_[a-z0-9]+(?:_[a-z0-9]+)*$")]
    private static partial Regex CustomName();

    [GeneratedRegex("^(?:[a-z][A-Za-z0-9]*|x_[a-z0-9]+(?:_[a-z0-9]+)*)$")]
    private static partial Regex EntityName();

    [GeneratedRegex("^[a-z]{2,3}(-[A-Za-z0-9]+)*$")]
    private static partial Regex LanguageTag();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]*$")]
    private static partial Regex OptionValue();

    [GeneratedRegex("^(?:remove|delete|drop|clear|unset|erase|purge)(?:_|$)", RegexOptions.IgnoreCase)]
    private static partial Regex RemovalTool();

    /// <summary>What one call adds; committed only when the whole call is accepted.</summary>
    private sealed class Step
    {
        public List<JsonObject> Operations { get; } = [];

        public List<PatchWarning> Warnings { get; } = [];

        public HashSet<string> Added { get; } = new(StringComparer.Ordinal);

        public HashSet<string> BaseEntries { get; } = new(StringComparer.Ordinal);
    }
}

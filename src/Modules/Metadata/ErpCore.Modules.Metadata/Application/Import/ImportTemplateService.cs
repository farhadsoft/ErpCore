using System.Globalization;
using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.Import;
using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Application.Import;

/// <summary>
/// The workbook a company fills in, built from its own definition: a column for every field a file may carry, its own fields included,
/// and a sheet that says what each takes. The words for a choice are the ones the screen shows.
/// </summary>
internal sealed class ImportTemplateService(RecordService records, RecordSchemas schemas, ITenantProfileQuery profiles)
{
    /// <summary>Invented rows. A unit is named by its code here and written as the language's label.</summary>
    private static readonly Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>> Examples = new(StringComparer.Ordinal)
    {
        ["product"] =
        [
            new Dictionary<string, string> { ["code"] = "KAB-3x2.5", ["name"] = "Kabel 3x2.5 mm", ["unit"] = "MTR" },
            new Dictionary<string, string> { ["code"] = "ROZ-01", ["name"] = "Rozetka ikili", ["unit"] = "C62" },
        ],
        ["customer"] =
        [
            new Dictionary<string, string> { ["name"] = "Nümunə Tikinti MMC", ["taxId"] = "1234567890", ["phone"] = "(+994) 50 000 00 00" },
            new Dictionary<string, string> { ["name"] = "Pərakəndə alıcı" },
        ],
        ["supplier"] =
        [
            new Dictionary<string, string> { ["name"] = "Nümunə Topdan MMC", ["taxId"] = "1234567890", ["phone"] = "(+994) 50 000 00 00" },
            new Dictionary<string, string> { ["name"] = "Nümunə Sahibkar" },
        ],
    };

    public async Task<Result<ExportFile>> WriteAsync(ImportProfile profile, string? language, CancellationToken cancellationToken)
    {
        var schema = await schemas.GetForImportAsync(profile, cancellationToken);
        if (schema.IsFailure)
        {
            return Result.Failure<ExportFile>(schema.Error!);
        }

        var company = await profiles.GetCurrentAsync(cancellationToken)
            ?? throw new InvalidOperationException("The company of the request has no profile.");
        var provider = records.Provider(profile.Entity)
            ?? throw new InvalidOperationException($"'{profile.Entity}' has no module that stores it.");
        var (chosen, texts) = ImportTemplateTexts.For(language);
        var fields = new ImportFields(schema.Value.Definition, profile);
        ImportField[] columns = [.. fields.Loadable];
        string[] headers = [.. columns.Select(field => fields.HeaderOf(field, chosen))];

        var notes = new List<IReadOnlyList<string>> { new[] { texts.Column, texts.Required, texts.Rule } };
        for (var index = 0; index < columns.Length; index++)
        {
            var choices = await provider.ChoicesAsync(columns[index].Name, cancellationToken);

            // A field the module fills in from the company's own default is needed after all when the company has not chosen one.
            var needed = fields.IsNeeded(columns[index], choices);
            notes.Add([
                headers[index],
                needed ? texts.Yes : texts.No,
                RuleOf(profile, columns[index], choices, company, texts, chosen)]);
        }

        notes.Add([]);
        notes.Add([texts.Rules]);
        notes.Add([texts.FirstRow]);
        notes.Add([texts.Again]);
        notes.Add([texts.NoFormulas]);
        notes.Add([Format(
            texts.Bounds,
            ImportProfile.Limits.Rows,
            ImportProfile.Limits.Columns,
            ImportProfile.Limits.CellLength,
            ImportProfile.MaxBytes / (1024 * 1024))]);
        notes.Add([texts.Csv]);
        string[] left = [.. fields.All.Where(field => !field.IsSupported).Select(field => field.Label(chosen))];
        if (left.Length > 0)
        {
            notes.Add([Format(texts.NotLoaded, string.Join(", ", left))]);
        }

        notes.Add([]);
        notes.Add([texts.Examples]);
        ImportField[] shown = [.. columns.Where(field => Examples[profile.Entity].Any(row => row.ContainsKey(field.Name)))];
        notes.Add([.. shown.Select(field => fields.HeaderOf(field, chosen))]);
        notes.AddRange(Examples[profile.Entity].Select(row => (IReadOnlyList<string>)
            [.. shown.Select(field => row.TryGetValue(field.Name, out var value) ? OptionLabel(field, value, chosen) : string.Empty)]));

        // The sheet name is the entity's label in the language; the entity is one of three, so it always fits a sheet name.
        var sheet = new ImportName(profile.Entity, Labels(schema.Value.Definition)).Label(chosen);
        return Result.Success(ImportTemplateWriter.Write($"{profile.Entity}-import", sheet, headers, texts.Sheet, notes));
    }

    private static string RuleOf(
        ImportProfile profile,
        ImportField field,
        IReadOnlyList<RecordFieldChoice> choices,
        TenantProfile company,
        ImportTemplateTexts texts,
        string language)
    {
        var rules = new List<string>();
        if (field.Name == profile.Folder)
        {
            return texts.FolderPath;
        }

        if (choices.Count > 0)
        {
            rules.Add(Format(
                texts.OneOf,
                string.Join(", ", choices.Select(choice => string.IsNullOrEmpty(choice.Label) || choice.Label == choice.Value
                    ? choice.Value
                    : $"{choice.Value} ({choice.Label})"))));
            if (choices.FirstOrDefault(choice => choice.IsDefault) is { } standard)
            {
                rules.Add(Format(texts.WhenEmpty, standard.Value));
            }

            return string.Join(' ', rules);
        }

        rules.Add(field.Type switch
        {
            "number" => texts.Number,
            "money" => Format(texts.Money, company.BaseCurrency.Code),
            "date" => texts.Date,
            "boolean" => texts.Boolean,
            "enum" => Format(texts.OneOf, string.Join(", ", field.Options.Select(option => option.Label(language)))),
            _ => Format(texts.MaxLength, field.MaxLength ?? ImportProfile.Limits.CellLength),
        });

        if (field.IsTextOnly)
        {
            rules.Add(texts.AsText);
        }

        switch (profile.Entity, field.Name)
        {
            case ("product", "unit"):
                rules.Add(Format(texts.WhenEmpty, OptionLabel(field, "C62", language)));
                break;
            case ("product", "kind"):
                rules.Add(Format(texts.WhenEmpty, OptionLabel(field, "goods", language)));
                break;
            case ("product", ImportProfile.KeptBySeries):
                rules.Add(Format(texts.WhenEmpty, texts.No));
                rules.Add(texts.KeptBySeries);
                break;
            case ("customer" or "supplier", "country"):
                rules.Add(Format(texts.WhenEmpty, OptionLabel(field, company.CountryCode, language)));
                break;
            case ("customer" or "supplier", "kind"):
                rules.Add(Format(texts.KindWhenEmpty, OptionLabel(field, "legal", language), OptionLabel(field, "individual", language)));
                break;
        }

        return string.Join(' ', rules);
    }

    private static string OptionLabel(ImportField field, string value, string language) =>
        field.Options.FirstOrDefault(option => option.Name == value)?.Label(language) ?? value;

    private static Dictionary<string, string> Labels(JsonObject definition) =>
        definition["label"]!.AsObject().ToDictionary(label => label.Key, label => label.Value!.GetValue<string>(), StringComparer.Ordinal);

    private static string Format(string text, params object[] values) => string.Format(CultureInfo.InvariantCulture, text, values);
}

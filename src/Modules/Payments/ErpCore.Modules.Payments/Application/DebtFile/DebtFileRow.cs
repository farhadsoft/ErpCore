using System.Text.Json.Serialization;
using ErpCore.Infrastructure.Import;

namespace ErpCore.Modules.Payments.Application.DebtFile;

/// <summary>
/// What is wrong with a row. <c>Field</c> and <c>Column</c> say where, <c>Rows</c> names the other rows it is about, <c>Typed</c> is the
/// start of what the cell holds, <c>Nearest</c> the one name that is close to a name nobody has (a hint, never a choice),
/// <c>Standing</c> the sum written already, for a caller who may read it, and <c>Meant</c> what may have been meant: the tax IDs a
/// number may be with its zeros, or the amounts to write where one mark has three digits after it. <c>SameName</c> lists who has the
/// row's name when nobody has its tax ID, and <c>NotLoaded</c> the headers of columns that may hold what the row lacks and are not loaded.
/// </summary>
internal sealed record DebtRowError(
    string? Field,
    int? Column,
    string Code,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<int>? Rows = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Typed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Nearest = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Standing = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Meant = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SameNamedParty>? SameName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? NotLoaded = null);

/// <summary>A customer or supplier with the name a row has. The tax ID is left out where the card has none or the caller may not read cards.</summary>
internal sealed record SameNamedParty(
    string Name, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TaxId);

internal static class DebtOutcomes
{
    /// <summary>A debt a load saves.</summary>
    public const string New = "new";

    /// <summary>The row owes nothing, so there is nothing to save.</summary>
    public const string Empty = "empty";

    public const string Invalid = "invalid";
}

/// <summary>One row of a file of old debts. An empty amount is 0.</summary>
internal sealed class DebtFileRow(int number)
{
    /// <summary>How many other rows an error names: a file of one row repeated would name every row in every row.</summary>
    public const int NamedRows = 10;

    /// <summary>How many columns or parties of one name an error names.</summary>
    public const int NamedColumns = 3;

    /// <summary>The row as the spreadsheet numbers it.</summary>
    public int Number { get; } = number;

    public string? Name { get; set; }

    public string? TaxId { get; set; }

    /// <summary>The tax ID was a number in the spreadsheet, so it may have lost the zeros it starts with.</summary>
    public bool IsTaxIdNumber { get; set; }

    /// <summary>The tax IDs with zeros before the number, when somebody has each of two or more.</summary>
    public IReadOnlyList<string>? MeantTaxIds { get; set; }

    /// <summary>Who has the row's name, when nobody has its tax ID.</summary>
    public IReadOnlyList<SameNamedParty>? SameName { get; set; }

    /// <summary>The columns that may hold the name and are not loaded, when no column is read as the name.</summary>
    public IReadOnlyList<string>? NameNotLoaded { get; set; }

    /// <summary>The columns that may hold the document's number and are not loaded, when no column is read as the number.</summary>
    public IReadOnlyList<string>? NumberNotLoaded { get; set; }

    public decimal Amount { get; set; }

    /// <summary>The number of the old document; once the row is checked, the number of a total where the file had none.</summary>
    public string? DebtNumber { get; set; }

    public DateOnly? DocumentDate { get; set; }

    public DateOnly? DueDate { get; set; }

    /// <summary>The file gave neither number nor date, so the row became the customer's total.</summary>
    public bool Filled { get; set; }

    /// <summary>The row says which document the debt is from, or when it is due.</summary>
    public bool NamesDocument { get; set; }

    /// <summary>The customer or the supplier the row means.</summary>
    public Guid? PartyId { get; set; }

    public string? PartyName { get; set; }

    public List<DebtRowError> Errors { get; private set; } = [];

    public string Outcome => Errors.Count > 0 ? DebtOutcomes.Invalid : Amount == 0m ? DebtOutcomes.Empty : DebtOutcomes.New;

    /// <summary>The row as it is now, with errors of its own, so that what one check writes on it does not reach the next.</summary>
    public DebtFileRow Copy()
    {
        var copy = (DebtFileRow)MemberwiseClone();
        copy.Errors = [.. Errors];
        return copy;
    }
}

/// <summary>
/// What a file adds up to, to compare with the old program: its rows, those to save, those that owe nothing, the wrong ones, the ones that
/// became a total, how many customers or suppliers the debts are of, and their sum.
/// </summary>
internal sealed record DebtFileTotals(int Rows, int ToSave, int Empty, int Invalid, int Filled, int Parties, decimal Amount)
{
    public static DebtFileTotals Of(IReadOnlyList<DebtFileRow> rows)
    {
        var saved = rows.Where(row => row.Outcome == DebtOutcomes.New).ToList();
        return new(
            rows.Count,
            saved.Count,
            rows.Count(row => row.Outcome == DebtOutcomes.Empty),
            rows.Count(row => row.Outcome == DebtOutcomes.Invalid),
            saved.Count(row => row.Filled),
            saved.Select(row => row.PartyId).Distinct().Count(),
            saved.Sum(row => row.Amount));
    }
}

/// <summary>A checked file. <c>TotalNumber</c> and <c>TotalDate</c> are what a row without a number and a date gets; suppliers have none.</summary>
internal sealed record DebtFilePreview(
    DateOnly EntryDate,
    string Currency,
    string? TotalNumber,
    DateOnly? TotalDate,
    DebtFileTotals Totals,
    IReadOnlyList<DebtFileRow> Rows,
    DebtFileTable Table);

/// <summary>How the file was read: the row of its column names, the total rows that are not loaded, and whether an earlier choice was used.</summary>
internal sealed record DebtFileTable(int HeaderRow, IReadOnlyList<ImportTotalRow> LeftOut, bool Remembered);

/// <summary>What a load saved; the retry key keeps exactly this.</summary>
internal sealed record DebtFileLoad(DateOnly EntryDate, string Currency, DebtFileTotals Totals);

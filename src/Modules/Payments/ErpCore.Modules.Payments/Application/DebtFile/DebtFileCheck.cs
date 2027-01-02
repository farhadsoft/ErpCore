using System.Globalization;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application.DebtFile;

/// <summary>Whose debt a row is and whether it can be written. Every wrong row is found, and says what to do (decision 174).</summary>
internal static class DebtFileCheck
{
    /// <summary>The rows that need a customer or a supplier: a row that owes nothing is left out whoever it names.</summary>
    public static List<DebtFileRow> Owing(IReadOnlyList<DebtFileRow> rows) =>
        [.. rows.Where(row => row.Outcome != DebtOutcomes.Empty)];

    public static void Resolve(IReadOnlyList<DebtFileRow> rows, IReadOnlyList<PartyMatch> matches, PartyRole role)
    {
        foreach (var (row, match) in rows.Zip(matches))
        {
            Resolve(row, match, role);
        }
    }

    /// <summary>Gives a row without a number and a date the customer's total, and checks the number and the dates of the others.</summary>
    public static void Date(IReadOnlyList<DebtFileRow> rows, OpeningDebtTerms terms)
    {
        foreach (var row in rows)
        {
            var wrong = row.Errors.Select(error => error.Field).ToHashSet();
            if (!row.NamesDocument)
            {
                row.DebtNumber = OldDebtNumbers.TotalIn(terms.Country);
                row.DocumentDate = terms.Start.AddDays(-1);
                row.Filled = true;
            }
            else
            {
                if (row.DebtNumber is null && !wrong.Contains(DebtFileReader.Number))
                {
                    row.Errors.Add(new DebtRowError(
                        DebtFileReader.Number,
                        null,
                        "payments.opening_row_number_missing",
                        row.NumberNotLoaded is { } columns
                            ? $"The row has a date and no number, and these columns are not loaded: {Quoted(columns)}. Choose the one that holds the document's number, or empty the date and load the debt as one total."
                            : "The row has a date and no number. Write the document's number, or empty the date and load the debt as one total.",
                        NotLoaded: row.NumberNotLoaded));
                }
                else if (row.DebtNumber is { } number && !OldDebtRules.IsNumber(number))
                {
                    Add(row, DebtFileReader.Number, "payments.opening_debt_number_invalid",
                        $"Write the old document number (up to {OldDebtRules.MaxNumberLength} characters).", number);
                }

                if (row.DocumentDate is null && !wrong.Contains(DebtFileReader.DocumentDate))
                {
                    Add(row, DebtFileReader.DocumentDate, "payments.opening_row_date_missing",
                        "The row has a number and no date. Write the document's date, or empty the number and load the debt as one total.");
                }
                else if (row.DocumentDate is { } date && (date >= terms.Start || date < OldDebtRules.Earliest))
                {
                    Add(row, DebtFileReader.DocumentDate, "payments.opening_debt_date_invalid",
                        $"The document date must be from {Text(OldDebtRules.Earliest)} to {Text(terms.Start.AddDays(-1))}, the day before the start date.", Text(date));
                }
            }

            if (row.DueDate < row.DocumentDate)
            {
                Add(row, DebtFileReader.DueDate, "payments.opening_debt_due_date_invalid",
                    row.Filled
                        ? $"The row is a total dated {Text(row.DocumentDate!.Value)}, and a due date cannot be before it. Empty the due date, or write the document's number and date."
                        : "The due date cannot be before the document date.",
                    Text(row.DueDate!.Value));
            }
        }
    }

    /// <summary>Refuses what a customer already has, or has twice in the file.</summary>
    public static void AgainstBooks(IReadOnlyList<DebtFileRow> rows, IReadOnlyList<StandingOldDebt> standing, bool readsMoney)
    {
        var numbered = rows.Index()
            .Where(row => row.Item is { PartyId: not null, DebtNumber: not null })
            .Select(row => new NumberedDebt(row.Index, row.Item.PartyId!.Value, row.Item.PartyName!, row.Item.DebtNumber!))
            .ToList();
        foreach (var conflict in OldDebtConflicts.Find(numbered, standing, fromFile: true).ToList())
        {
            rows[conflict.Debt.Index].Errors.Add(new DebtRowError(
                DebtFileReader.Number,
                null,
                conflict.Code,
                conflict.Message,
                conflict.Others is null ? null : [.. conflict.Others.Take(DebtFileRow.NamedRows).Select(index => rows[index].Number)],
                Standing: readsMoney && conflict.Standing is { } sum ? DecimalText.Amount(sum) : null));
        }
    }

    /// <summary>A supplier has one opening debt: refuses one that has it, and a sum of rows that does not fit the books.</summary>
    public static void AgainstBooks(IReadOnlyList<DebtFileRow> rows, IReadOnlyDictionary<Guid, decimal> standing, bool readsMoney)
    {
        foreach (var own in rows.Where(row => row.PartyId is not null).GroupBy(row => row.PartyId!.Value).ToList())
        {
            var tooMuch = own.Count() > 1 && own.All(row => row.Errors.Count == 0) && !MoneyAmounts.IsAmount(own.Sum(row => row.Amount));
            foreach (var row in own.ToList())
            {
                if (standing.TryGetValue(own.Key, out var sum))
                {
                    row.Errors.Add(new DebtRowError(
                        DebtFileReader.Supplier,
                        null,
                        "payments.supplier_debt_exists",
                        $"An opening debt to {row.PartyName} is already written. Take this row out, or undo that debt first.",
                        Standing: readsMoney ? DecimalText.Amount(sum) : null));
                }
                else if (tooMuch)
                {
                    Add(row, DebtFileReader.Amount, "payments.amount_invalid", $"The rows of {row.PartyName} add up to more than the books hold.");
                }
            }
        }
    }

    private static void Resolve(DebtFileRow row, PartyMatch match, PartyRole role)
    {
        var customer = role == PartyRole.Customer;
        var column = DebtFileReader.PartyColumn(role);
        if (row.Name is null && row.TaxId is null)
        {
            if (!row.Errors.Any(error => error.Field == column || error.Field == DebtFileReader.TaxId))
            {
                row.Errors.Add(new DebtRowError(
                    column,
                    null,
                    "payments.opening_row_party_missing",
                    row.NameNotLoaded is { } columns
                        ? $"The row has no tax ID, and these columns are not loaded: {Quoted(columns)}. Choose the one that holds the {column}'s name, or write the tax ID."
                        : customer ? "The row does not say whose debt it is. Write the customer's name or tax ID."
                        : "The row does not say whom the debt is to. Write the supplier's name or tax ID.",
                    NotLoaded: row.NameNotLoaded));
            }

            return;
        }

        // A deactivated party carries no new debt, so beside one in use it is not a second answer.
        var active = match.Found.Where(party => party.IsActive).ToList();
        var found = active.Count == 1 ? active : match.Found;
        var typed = row.TaxId ?? row.Name;
        if (found.Count == 0)
        {
            // The name the row gives comes first: a tax ID alone does not tell a person whose row it is (decision 174).
            var named = row.Name is null ? "" : $" named {ImportCellRules.Typed(row.Name)}";
            var who = row.TaxId is null ? named : $"{named} with the tax ID {ImportCellRules.Typed(row.TaxId)}";
            row.Errors.Add(new DebtRowError(
                row.TaxId is null ? column : DebtFileReader.TaxId,
                null,
                customer ? "payments.customer_not_found" : "payments.supplier_not_found",
                row.SameName is { } same
                    ? $"There is no {column}{who}. The same name has: {string.Join("; ", same.Select(party => party.TaxId is null ? party.Name : $"{party.Name}, tax ID {party.TaxId}"))}. Correct the tax ID in the row, or load the {column} first."
                    : $"There is no {column}{who}. Load the {column}s first, or correct the row.",
                Typed: ImportCellRules.Typed(typed),
                Nearest: row.SameName is null ? match.Nearest : null,
                SameName: row.SameName));
        }
        else if (row.MeantTaxIds is { } meant)
        {
            row.Errors.Add(new DebtRowError(
                DebtFileReader.TaxId,
                null,
                "payments.opening_row_tax_id_two_ways",
                $"The cell holds the number {ImportCellRules.Typed(row.TaxId)}, and a number loses the zeros it starts with: it may be the tax ID {string.Join(" or ", meant)}. "
                + "Format this column as text and write the tax ID again.",
                Typed: ImportCellRules.Typed(typed),
                Meant: meant));
        }
        else if (found.Count > 1)
        {
            Add(row, row.TaxId is null ? column : DebtFileReader.TaxId, "payments.opening_row_party_ambiguous",
                row.TaxId is null
                    ? $"{found.Count} {column}s are called {found[0].Name}. Write the tax ID of the one that is meant."
                    : $"{found.Count} {column}s have the tax ID {ImportCellRules.Typed(row.TaxId)}: {string.Join(", ", found.Take(DebtFileRow.NamedRows).Select(party => party.Name))}. Enter this debt by hand.",
                typed);
        }
        else if (found[0].IsRetailBuyer)
        {
            Add(row, column, "payments.retail_buyer_no_debt",
                $"{found[0].Name}: the retail buyer of a shop never owes. Choose a named customer, or take the row out.", typed);
        }
        else if (!found[0].IsActive)
        {
            Add(row, column, customer ? "payments.customer_not_allowed" : "payments.supplier_not_allowed",
                $"The {column} {found[0].Name} is not in use. Put it back in use first, or take the row out.", typed);
        }
        else
        {
            row.PartyId = found[0].Id;
            row.PartyName = found[0].Name;
        }
    }

    private static string Quoted(IReadOnlyList<string> columns) => string.Join(", ", columns.Select(column => $"\"{column}\""));

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void Add(DebtFileRow row, string field, string code, string message, string? typed = null) =>
        row.Errors.Add(new DebtRowError(field, null, code, message, Typed: ImportCellRules.Typed(typed)));
}

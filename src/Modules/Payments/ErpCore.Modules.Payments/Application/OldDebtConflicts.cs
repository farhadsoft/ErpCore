namespace ErpCore.Modules.Payments.Application;

/// <summary>One line of a saving, or one row of a file, whose customer and number are known. <c>Index</c> is its place there.</summary>
internal sealed record NumberedDebt(int Index, Guid CustomerId, string CustomerName, string Number);

/// <summary>Why a debt cannot be written. <c>Standing</c> is the sum of the debts it meets in the books, <c>Others</c> the places it meets in the same file.</summary>
internal sealed record OldDebtConflict(
    NumberedDebt Debt, string Code, string Message, decimal? Standing = null, IReadOnlyList<int>? Others = null);

/// <summary>
/// What keeps one debt from being written twice (decision 211): a number is written once for a customer, and a customer loaded from a file
/// has either one total or separate documents. The check of a file and the saving under its lock both ask here. The messages hold no sum
/// from the books: not everybody who writes old debts may read them.
/// </summary>
internal static class OldDebtConflicts
{
    public static IEnumerable<OldDebtConflict> Find(
        IReadOnlyList<NumberedDebt> debts, IReadOnlyList<StandingOldDebt> standing, bool fromFile)
    {
        var written = standing.ToLookup(debt => debt.CustomerId);
        foreach (var own in debts.GroupBy(debt => debt.CustomerId))
        {
            var before = written[own.Key].ToList();
            var totalBefore = before.Where(debt => OldDebtNumbers.IsTotal(debt.Number)).ToList();
            var totals = own.Where(debt => OldDebtNumbers.IsTotal(debt.Number)).Select(debt => debt.Index).ToHashSet();
            foreach (var same in own.GroupBy(debt => OldDebtNumbers.Fold(debt.Number)))
            {
                var twin = before.FirstOrDefault(debt => OldDebtNumbers.Fold(debt.Number) == same.Key);
                foreach (var (place, debt) in same.Index())
                {
                    if (twin is not null)
                    {
                        yield return new(
                            debt,
                            "payments.opening_debt_duplicate",
                            $"{debt.CustomerName} already has the old debt {twin.Number}. Take this row out, or undo the written debt first.",
                            twin.Amount);
                    }

                    // Typed by hand only the second one is wrong: the first is where the person meant it to be.
                    else if (same.Count() > 1 && (fromFile || place > 0))
                    {
                        yield return new(
                            debt,
                            "payments.opening_debt_duplicate",
                            $"The old debt {debt.Number} of {debt.CustomerName} is here more than once. Keep one row of it.",
                            Others: [.. same.Where(other => other != debt).Select(other => other.Index)]);
                    }
                    else if (fromFile && totals.Contains(debt.Index) && before.Count > 0)
                    {
                        yield return new(
                            debt,
                            "payments.opening_debt_total_refused",
                            $"{debt.CustomerName} already has old debts written, so a total would count them twice. Take this row out, or undo the written debts first.",
                            before.Sum(old => old.Amount));
                    }
                    else if (fromFile && totalBefore.Count > 0)
                    {
                        yield return new(
                            debt,
                            "payments.opening_debt_total_exists",
                            $"The whole old debt of {debt.CustomerName} is already written as {totalBefore[0].Number}. Take this row out, or undo that debt first.",
                            totalBefore.Sum(old => old.Amount));
                    }
                    else if (fromFile && totals.Count > 0 && totals.Count < own.Count())
                    {
                        yield return new(
                            debt,
                            "payments.opening_debt_total_mixed",
                            $"The file has both one total and separate documents for {debt.CustomerName}. Keep the total or the documents.",
                            Others: [.. own.Where(other => totals.Contains(other.Index) != totals.Contains(debt.Index)).Select(other => other.Index)]);
                    }
                }
            }
        }
    }
}

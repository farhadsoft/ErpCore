namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// The sums the journal's day totals are made of, written once: the posting adds the entries it has just stored, the migration and the
/// rebuild add all of them, and the check makes the same sums again to compare. Every statement reads the stored rows, so a total can
/// only hold what the journal holds.
/// </summary>
internal static class JournalTotalsSql
{
    /// <summary>
    /// Stops new journal rows until the transaction ends; reading goes on. Entries before lines, the order a posting takes them in.
    /// </summary>
    public const string StopPosting = "LOCK TABLE ledger.journal_entries, ledger.journal_lines IN SHARE MODE;";

    /// <summary>Both tables from the whole journal, every company. They must be empty and posting must be stopped.</summary>
    public const string Fill =
        "INSERT INTO ledger.account_days (tenant_id, date, account_code, debit, credit, lines)\n" + AccountDays + AccountGroup + ";\n"
        + "INSERT INTO ledger.source_days (tenant_id, date, source_type, has_stock_line, entries, fingerprint)\n"
        + SourceDays + SourceGroup + ";";

    /// <summary>
    /// Adds the entry @id to what is there. The rows are written in one fixed order, and the caller holds the company's chart lock,
    /// so two postings never wait for each other's rows crosswise. <see cref="AddSourceDays"/> comes second.
    /// </summary>
    public const string AddAccountDays =
        "INSERT INTO ledger.account_days AS total (tenant_id, date, account_code, debit, credit, lines)\n" + AccountDays
        + " WHERE entry.id = @id" + AccountGroup + "\nORDER BY 1, 2, 3\n"
        + """
        ON CONFLICT (tenant_id, date, account_code) DO UPDATE
        SET debit = total.debit + excluded.debit, credit = total.credit + excluded.credit, lines = total.lines + excluded.lines
        """;

    /// <summary>The other half of <see cref="AddAccountDays"/>.</summary>
    public const string AddSourceDays =
        "INSERT INTO ledger.source_days AS total (tenant_id, date, source_type, has_stock_line, entries, fingerprint)\n" + SourceDays
        + " WHERE entry.id = @id" + SourceGroup + "\nORDER BY 1, 2, 3, 4\n"
        + """
        ON CONFLICT (tenant_id, date, source_type, has_stock_line) DO UPDATE
        SET entries = total.entries + excluded.entries, fingerprint = total.fingerprint + excluded.fingerprint
        """;

    /// <summary>
    /// How many days differ from the journal, in one statement, so that a posting in between is seen whole or not at all. Row-level
    /// security narrows both sides to the current company. Whether an entry had a stock line is left out: the journal does not say
    /// which account the role had then, so a role mapped to another account since would look like a fault.
    /// </summary>
    public const string Differences =
        "SELECT (SELECT count(*) FROM (" + AccountDays + AccountGroup + """
        ) journal
        FULL JOIN ledger.account_days total USING (tenant_id, date, account_code)
        WHERE (journal.debit, journal.credit, journal.lines) IS DISTINCT FROM (total.debit, total.credit, total.lines))
        + (SELECT count(*) FROM (
          SELECT entry.tenant_id, entry.date, entry.source_type, count(*) AS entries, sum(
        """ + Fingerprint + """
        ) AS fingerprint
          FROM ledger.journal_entries entry GROUP BY 1, 2, 3) journal
        FULL JOIN (
          SELECT tenant_id, date, source_type, sum(entries) AS entries, sum(fingerprint) AS fingerprint
          FROM ledger.source_days GROUP BY 1, 2, 3) total USING (tenant_id, date, source_type)
        WHERE (journal.entries, journal.fingerprint) IS DISTINCT FROM (total.entries, total.fingerprint)) AS "Value"
        """;

    private const string AccountDays = """
        SELECT entry.tenant_id, entry.date, line.account_code, sum(line.debit) AS debit, sum(line.credit) AS credit, count(*) AS lines
        FROM ledger.journal_lines line
        JOIN ledger.journal_entries entry ON entry.id = line.entry_id
        """;

    private const string AccountGroup = "\nGROUP BY 1, 2, 3";

    // The last 16 hex digits of a version 7 id are random but for two fixed bits.
    private const string Fingerprint = "('x' || right(replace(entry.source_event_id::text, '-', ''), 16))::bit(64)::bigint";

    // The role family of ILedgerBalanceQuery.TurnoverAsync: the role itself and its overrides.
    private const string SourceDays = """
        SELECT entry.tenant_id, entry.date, entry.source_type, EXISTS (
          SELECT 1 FROM ledger.journal_lines line
          JOIN ledger.account_roles stock ON stock.tenant_id = line.tenant_id AND stock.account_code = line.account_code
          WHERE line.entry_id = entry.id
            AND (stock.role = 'inventory' OR starts_with(stock.role, 'inventory_') OR starts_with(stock.role, 'inventory.'))),
          count(*), sum(
        """ + Fingerprint + ")\nFROM ledger.journal_entries entry";

    private const string SourceGroup = "\nGROUP BY 1, 2, 3, 4";
}

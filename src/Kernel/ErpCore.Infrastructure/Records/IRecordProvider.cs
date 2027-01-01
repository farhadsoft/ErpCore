using System.Text.Json.Nodes;
using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Records;

/// <summary>
/// The storage of an entity a module keeps in its own tables instead of <c>metadata.records</c>: the module's definition names the
/// module in <c>source.module</c>, and the module registers exactly one provider for that entity. The generic API validates the
/// submitted values against the entity's definition first, then hands them to this provider, so a bound entity is still configured
/// and presented through metadata while its rows live where the business logic can use them.
/// </summary>
public interface IRecordProvider
{
    /// <summary>The base definition this provider serves, for example <c>customer</c>.</summary>
    string Entity { get; }

    /// <summary>The module permission that reads this entity, for example <c>parties.read</c>.</summary>
    string ReadPermission { get; }

    /// <summary>The module permission that writes this entity, for example <c>parties.write</c>.</summary>
    string WritePermission { get; }

    /// <summary>
    /// A narrower right than <see cref="WritePermission"/> that adds a row and does nothing else, for example
    /// <c>parties.add_customer</c>; null, the default, when there is none. It goes with <see cref="ReadPermission"/>.
    /// </summary>
    string? AddPermission => null;

    /// <summary>
    /// <see cref="CreateAsync"/> for a caller who holds <see cref="AddPermission"/> and not <see cref="WritePermission"/>: it refuses
    /// every value that takes the write right, and a refusal says who can do what the caller cannot.
    /// </summary>
    Task<Result<RecordSnapshot>> AddAsync(
        JsonObject data,
        IReadOnlyCollection<string> personalCustomFields,
        CancellationToken ct) =>
        throw new NotSupportedException($"'{Entity}' has no right that only adds.");

    /// <summary>The row, or null when it does not exist in the current company.</summary>
    Task<RecordSnapshot?> GetAsync(Guid id, CancellationToken ct);

    /// <summary>Whether the row exists in the current company, for a reference field that points at it.</summary>
    Task<bool> ExistsAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// The first of <paramref name="values"/> that a row of this entity in the current company holds under the custom field
    /// <paramref name="field"/>, or null. The Studio asks before it removes an option of an enum field.
    /// </summary>
    Task<string?> HeldCustomValueAsync(string field, IReadOnlyCollection<string> values, CancellationToken ct);

    /// <summary>
    /// A page of rows matching the query, in the query's order, reading <paramref name="take"/> rows. <paramref name="fieldTypes"/>
    /// maps every active field name to its definition type, the same dictionary the table-backed query uses.
    /// </summary>
    Task<IReadOnlyList<RecordSnapshot>> QueryAsync(
        RecordQuerySpec spec,
        IReadOnlyDictionary<string, string> fieldTypes,
        int take,
        CancellationToken ct);

    /// <summary>Creates the row, or returns an error the generic API presents as a problem.</summary>
    Task<Result<RecordSnapshot>> CreateAsync(
        JsonObject data,
        IReadOnlyCollection<string> personalCustomFields,
        CancellationToken ct);

    /// <summary>Replaces the active values at <paramref name="version"/>; a stale version returns <c>metadata.record_stale</c>.</summary>
    Task<Result<RecordSnapshot>> UpdateAsync(
        Guid id,
        int version,
        JsonObject data,
        IReadOnlyCollection<string> personalCustomFields,
        CancellationToken ct);

    /// <summary>
    /// The names a file shows for a field that stores an internal id, keyed by that stored text, for example a group id to the group's
    /// name. Null, the default, means the field's values are written as stored.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>?> DisplayNamesAsync(string field, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, string>?>(null);

    /// <summary>
    /// Checks a new row as <see cref="CreateAsync"/> would, without saving it: fills in what the row left out with the company's
    /// defaults, then answers the completed values and every problem the module finds. <paramref name="country"/> is the company's
    /// country. Only an entity that can be imported from a file implements this.
    /// </summary>
    Task<RecordCheck> CheckAsync(JsonObject data, string country, CancellationToken ct) =>
        throw new NotSupportedException($"'{Entity}' cannot be imported from a file.");

    /// <summary>
    /// How many digits the value of a code field has when it is written with digits only, where the row's country, or without one the
    /// company's <paramref name="country"/>, fixes that. Null, the default, means nothing says it, so a number cell of a spreadsheet may
    /// have lost the zeros its value starts with and nobody would see it.
    /// </summary>
    int? DigitsOf(string field, JsonObject data, string country) => null;

    /// <summary>
    /// For each of <paramref name="rows"/>, in their order, whether the company already has the record it describes, and which other
    /// rows describe the same one. Only an entity that can be imported from a file implements this.
    /// </summary>
    Task<IReadOnlyList<RecordMatch>> FindExistingAsync(IReadOnlyList<JsonObject> rows, CancellationToken ct) =>
        throw new NotSupportedException($"'{Entity}' cannot be imported from a file.");

    /// <summary>
    /// Makes the record of a <see cref="RecordMatch.Joins"/> one of this entity too, and changes nothing else in it; false when it is
    /// one already. Only an entity that shares its rows with another one implements this.
    /// </summary>
    Task<Result<bool>> JoinAsync(Guid id, CancellationToken ct) =>
        throw new NotSupportedException($"'{Entity}' shares its records with no other entity.");

    /// <summary>
    /// The folders that <paramref name="paths"/> name, such as product groups; a path is the folder names from the top down, as a file
    /// writes them. Answers, for each path in order, its folder or what is wrong with it, and the folders the company does not have.
    /// With <paramref name="create"/> those are made, all or none; without it nothing is written, and the id of a folder that is not
    /// there yet names nothing. Only an entity whose file has a folder column implements this.
    /// </summary>
    Task<RecordFolders> FoldersAsync(IReadOnlyList<string> paths, bool create, CancellationToken ct) =>
        throw new NotSupportedException($"'{Entity}' has no folders.");

    /// <summary>
    /// The values a new row may carry in a field whose choices depend on the company, such as its VAT rates; empty, the default, means
    /// the definition says all there is to say.
    /// </summary>
    Task<IReadOnlyList<RecordFieldChoice>> ChoicesAsync(string field, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<RecordFieldChoice>>([]);

    /// <summary>
    /// Whether the company gives a new row its <c>code</c> when none is typed. It is asked on every request, so a change of the rule
    /// shows at once. Null, the default, means the entity has no such rule and its definition stands as it is.
    /// </summary>
    Task<CodeRule?> CodeRuleAsync(CancellationToken ct) => Task.FromResult<CodeRule?>(null);
}

/// <summary>The company's rule for the codes of an entity: on, and a row without a code gets one; off, and a code must be typed.</summary>
public sealed record CodeRule(bool Enabled);

/// <summary>A row that was checked and not saved: its values with the defaults filled in, and what is wrong with it.</summary>
public sealed record RecordCheck(JsonObject Data, IReadOnlyList<Error> Problems);

/// <summary>
/// What a row of a file meets: the record the company already has, or the reason it cannot be told apart from one, and the indexes of
/// the other rows of the file that describe the same record.
/// </summary>
public sealed record RecordMatch(ExistingRecord? Existing, Error? Problem, IReadOnlyList<int> SameRows)
{
    public static RecordMatch None { get; } = new(null, null, []);

    /// <summary>What else the module says of the row: a warning it may be saved with, or a reason it may not.</summary>
    public IReadOnlyList<RecordNote> Notes { get; init; } = [];

    /// <summary>The record of another entity the row describes, which can be made one of this entity as well; null for most rows.</summary>
    public RecordJoin? Joins { get; init; }
}

/// <summary>
/// A record of another entity that can be made one of this entity too: a supplier that becomes a customer as well. <c>Otherwise</c> is
/// what a row says when nobody was shown that this would happen.
/// </summary>
public sealed record RecordJoin(ExistingRecord Record, string Name, Error Otherwise);

/// <summary>
/// One thing a module says of a row of a file: whether it keeps the file from being loaded, and the indexes of the other rows it speaks of.
/// </summary>
public sealed record RecordNote(Error Error, bool Refuses, IReadOnlyList<int> Rows);

/// <summary>A record the company already has.</summary>
public sealed record ExistingRecord(Guid Id, bool IsActive, bool MarkedForDeletion);

/// <summary>One value a field may carry, the words that explain it, and whether a row that leaves the field out gets it.</summary>
public sealed record RecordFieldChoice(string Value, string? Label, bool IsDefault);

/// <summary>One row of a bound entity as the generic API presents it: the active values, plus the version for the next write.</summary>
public sealed record RecordSnapshot(
    Guid Id,
    int Version,
    JsonObject Data,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool MarkedForDeletion = false);

/// <summary>The answer for the paths of a file: one folder per path, and the paths of the folders that were not there, parents first.</summary>
public sealed record RecordFolders(IReadOnlyList<RecordFolder> Folders, IReadOnlyList<string> Missing);

/// <summary>The folder of one path as the text a record stores, or what is wrong with the path; exactly one of the two is null.</summary>
public sealed record RecordFolder(string? Id, Error? Problem);

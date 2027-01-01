using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Domain;

/// <summary>
/// What the company said a column or a word of another program's file is (ERPCO-996), so the next file of that kind is read the same way.
/// It holds a fingerprint of the column name or the word (<c>ImportRemembered.MarkOf</c>), never the text: the row a person picked as the
/// header may be a row of data (ERPCO-1056).
/// </summary>
internal sealed class RememberedImportChoice : ITenantOwned
{
    // EF Core materializes the entity through this constructor and the private setters.
    private RememberedImportChoice() => Kind = Field = Text = Value = string.Empty;

    public RememberedImportChoice(TenantId tenantId, string kind, string field, string text, string value, DateTimeOffset now)
    {
        Id = RememberedImportChoiceId.New();
        TenantId = tenantId;
        Kind = kind;
        Field = field;
        Text = text;
        Value = value;
        UpdatedAt = now;
    }

    public RememberedImportChoiceId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    /// <summary>The kind of file: each one has its own fields.</summary>
    public string Kind { get; private set; }

    /// <summary>The field whose word it is; empty for a column.</summary>
    public string Field { get; private set; }

    /// <summary>The fingerprint of the column's name or the word.</summary>
    public string Text { get; private set; }

    public string Value { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public void Change(string value, DateTimeOffset now)
    {
        Value = value;
        UpdatedAt = now;
    }
}

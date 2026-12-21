namespace ErpCore.Modules.Ledger.Domain;

/// <summary>Code of an account in the chart of accounts, for example <c>221</c> or <c>4010-01</c>.</summary>
internal readonly record struct AccountCode(string Value)
{
    public override string ToString() => Value;
}

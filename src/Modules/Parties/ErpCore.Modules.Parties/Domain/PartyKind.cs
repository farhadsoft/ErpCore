namespace ErpCore.Modules.Parties.Domain;

/// <summary>An individual or a legal entity: the tax ID format and both Ukrainian checksums depend on which.</summary>
internal enum PartyKind
{
    Individual,
    Legal,
}

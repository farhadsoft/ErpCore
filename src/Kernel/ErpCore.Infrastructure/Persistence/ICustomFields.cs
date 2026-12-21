namespace ErpCore.Infrastructure.Persistence;

/// <summary>
/// An entity that carries a company's own fields in a <c>jsonb</c> column called <c>custom</c>. The column is mapped by
/// <see cref="ModuleDbContext"/> itself (jsonb, <c>'{}'</c> by default, required), so a module cannot map it another way and the GIN
/// index a migration adds names the same column everywhere.
/// </summary>
public interface ICustomFields
{
    /// <summary>The company-defined values as a JSON document, <c>"{}"</c> when there are none.</summary>
    string Custom { get; }
}

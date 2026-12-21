using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Rules.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>rules</c>.</summary>
internal sealed class RulesDbContext(DbContextOptions<RulesDbContext> options) : ModuleDbContext(options, "rules");

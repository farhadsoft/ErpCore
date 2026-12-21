using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Ai.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>ai</c>.</summary>
internal sealed class AiDbContext(DbContextOptions<AiDbContext> options) : ModuleDbContext(options, "ai");

using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Studio.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>studio</c>.</summary>
internal sealed class StudioDbContext(DbContextOptions<StudioDbContext> options) : ModuleDbContext(options, "studio");

using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Importing.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>importing</c>.</summary>
internal sealed class ImportingDbContext(DbContextOptions<ImportingDbContext> options) : ModuleDbContext(options, "importing");

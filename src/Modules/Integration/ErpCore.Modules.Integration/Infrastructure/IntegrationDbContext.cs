using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Integration.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>integration</c>.</summary>
internal sealed class IntegrationDbContext(DbContextOptions<IntegrationDbContext> options) : ModuleDbContext(options, "integration");

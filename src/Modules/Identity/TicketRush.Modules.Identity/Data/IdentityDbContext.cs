using Microsoft.EntityFrameworkCore;

namespace TicketRush.Modules.Identity.Data;

/// <summary>
/// The Identity module's DbContext: everything it stores lives in the "identity" schema, and nothing outside this module can
/// see this type. Other modules get Identity data through TicketRush.Modules.Identity.Contracts, never through this context.
/// </summary>
internal sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options)
{
    public const string Schema = "identity";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        // Entities go here as the module gains features: one IEntityTypeConfiguration<T> per entity, next to it.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IdentityDbContext).Assembly);
    }
}

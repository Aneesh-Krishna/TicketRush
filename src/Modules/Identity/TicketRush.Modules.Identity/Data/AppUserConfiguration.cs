using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TicketRush.Modules.Identity.Data;

internal sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> builder)
    {
        // Identity's own index on the normalized email is not unique: RequireUniqueEmail is only checked in code
        // (find, then insert), so two parallel registrations could both pass. The database is the real guarantee.
        builder.HasIndex(user => user.NormalizedEmail).IsUnique();

        builder.Property(user => user.CreatedAt);
    }
}

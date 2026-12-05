using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using TicketRush.Modules.Identity.Contracts;

namespace TicketRush.Modules.Identity.Data;

/// <summary>
/// Seeds the three roles through the migration (<c>HasData</c>), so TicketRush.MigrationService creates them before the
/// Api starts and every environment has the same role ids. Ids and concurrency stamps are constants: generated
/// values would make every new migration try to re-insert the rows.
/// </summary>
internal sealed class RoleConfiguration : IEntityTypeConfiguration<IdentityRole<Guid>>
{
    public static readonly Guid CustomerId = new("0193b6f0-0000-7000-8000-000000000001");
    public static readonly Guid OrganizerId = new("0193b6f0-0000-7000-8000-000000000002");
    public static readonly Guid AdminId = new("0193b6f0-0000-7000-8000-000000000003");

    public void Configure(EntityTypeBuilder<IdentityRole<Guid>> builder) =>
        builder.HasData(
            Role(CustomerId, AppRoles.Customer),
            Role(OrganizerId, AppRoles.Organizer),
            Role(AdminId, AppRoles.Admin));

    // NormalizedName must match Identity's UpperInvariantLookupNormalizer, or RoleManager won't find the role.
    private static IdentityRole<Guid> Role(Guid id, string name) => new()
    {
        Id = id,
        Name = name,
        NormalizedName = name.ToUpperInvariant(),
        ConcurrencyStamp = id.ToString(),
    };
}

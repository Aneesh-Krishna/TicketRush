using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace TicketRush.Modules.Identity.Data;

/// <summary>
/// The Identity module's DbContext: everything it stores lives in the "identity" schema, and nothing outside this module can
/// see this type. Other modules get Identity data through TicketRush.Modules.Identity.Contracts, never through this context.
/// Derives from ASP.NET Core Identity's own context, which maps users, roles, claims, logins and tokens; the EF Core
/// stores (UserManager/RoleManager underneath) read and write through it.
/// </summary>
internal sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public const string Schema = "identity";

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<OtpCode> OtpCodes => Set<OtpCode>();

    public DbSet<ExternalLoginCode> ExternalLoginCodes => Set<ExternalLoginCode>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Identity's tables, keys and indexes first; everything below adjusts them.
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema(Schema);

        // Short names instead of Identity's "AspNetUsers" style (the schema already says "identity").
        modelBuilder.Entity<AppUser>().ToTable("users");
        modelBuilder.Entity<IdentityRole<Guid>>().ToTable("roles");
        modelBuilder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        modelBuilder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        modelBuilder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        modelBuilder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        modelBuilder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");

        // One IEntityTypeConfiguration<T> per entity, next to it.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IdentityDbContext).Assembly);
    }
}

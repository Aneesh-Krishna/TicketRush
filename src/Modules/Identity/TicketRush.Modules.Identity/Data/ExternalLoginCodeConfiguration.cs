using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TicketRush.Modules.Identity.Data;

internal sealed class ExternalLoginCodeConfiguration : IEntityTypeConfiguration<ExternalLoginCode>
{
    public const int CodeHashLength = 32; // SHA-256

    public void Configure(EntityTypeBuilder<ExternalLoginCode> builder)
    {
        builder.ToTable("external_login_codes");
        builder.HasKey(code => code.Id);

        // The exchange finds the row by the hash of the code the client sent.
        builder.HasIndex(code => code.CodeHash).IsUnique();
        builder.Property(code => code.CodeHash).HasMaxLength(CodeHashLength);

        // Issuing a code deletes the user's used and expired ones.
        builder.HasIndex(code => code.UserId);

        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(code => code.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

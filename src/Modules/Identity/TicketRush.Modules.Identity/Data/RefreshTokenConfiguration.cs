using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TicketRush.Modules.Identity.Data;

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public const int TokenHashLength = 32; // SHA-256

    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");
        builder.HasKey(token => token.Id);

        builder.Property(token => token.TokenHash).HasMaxLength(TokenHashLength);
        builder.HasIndex(token => token.TokenHash).IsUnique();

        // "Revoke the family" and "revoke everything this user has" are the two bulk updates.
        builder.HasIndex(token => token.FamilyId);
        builder.HasIndex(token => token.UserId);

        // Deleting a user deletes their tokens.
        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(token => token.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // uint + IsRowVersion = Npgsql maps it to the xmin system column; migrations never try to create it.
        // Named explicitly because the snake_case convention would otherwise call it "version".
        builder.Property(token => token.Version)
            .HasColumnName("xmin")
            .IsRowVersion();
    }
}

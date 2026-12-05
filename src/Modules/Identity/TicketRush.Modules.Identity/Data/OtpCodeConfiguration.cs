using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TicketRush.Modules.Identity.Data;

internal sealed class OtpCodeConfiguration : IEntityTypeConfiguration<OtpCode>
{
    public const int CodeHashLength = 32; // HMAC-SHA256

    public void Configure(EntityTypeBuilder<OtpCode> builder)
    {
        builder.ToTable("otp_codes");
        builder.HasKey(code => code.Id);

        // One live code per user: the database itself refuses a second row, even from two racing requests.
        builder.HasIndex(code => code.UserId).IsUnique();

        builder.Property(code => code.CodeHash).HasMaxLength(CodeHashLength);

        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(code => code.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

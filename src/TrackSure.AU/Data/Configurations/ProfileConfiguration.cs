using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TrackSure.AU.Models;

namespace TrackSure.AU.Data.Configurations;

internal sealed class ProfileConfiguration : IEntityTypeConfiguration<ProfilePicture>
{
    public const int MaxPictureBytes = 1024 * 1024;

    public void Configure(EntityTypeBuilder<ProfilePicture> picture)
    {
        picture.ToTable("ProfilePictures", table =>
        {
            table.HasCheckConstraint("CK_ProfilePictures_ContentType",
                "\"ContentType\" IN ('image/jpeg', 'image/png', 'image/webp')");
            table.HasCheckConstraint("CK_ProfilePictures_Size",
                $"octet_length(\"Content\") BETWEEN 1 AND {MaxPictureBytes}");
        });
        picture.HasKey(entity => entity.UserId);
        // A picture has no historical value, so it is removed with its account.
        picture.HasOne<ApplicationUser>().WithOne().HasForeignKey<ProfilePicture>(entity => entity.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

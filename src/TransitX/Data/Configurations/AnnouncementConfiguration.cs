using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TransitX.Models;

namespace TransitX.Data.Configurations;

internal sealed class AnnouncementConfiguration : IEntityTypeConfiguration<Announcement>
{
    public void Configure(EntityTypeBuilder<Announcement> announcement)
    {
        announcement.ToTable("Announcements", table =>
        {
            table.HasCheckConstraint("CK_Announcements_Audience", "\"Audience\" BETWEEN 0 AND 3");
            // A route is named exactly when the audience is one route. Neither side can be NULL, so the check never passes by default.
            table.HasCheckConstraint("CK_Announcements_Route", "(\"Audience\" = 3) = (\"RouteId\" IS NOT NULL)");
            table.HasCheckConstraint("CK_Announcements_Text", "length(btrim(\"Title\")) > 0 AND length(btrim(\"Body\")) > 0");
        });
        announcement.HasOne(entity => entity.Route).WithMany().HasForeignKey(entity => entity.RouteId).OnDelete(DeleteBehavior.Cascade);
        announcement.HasOne(entity => entity.CreatedBy).WithMany().HasForeignKey(entity => entity.CreatedById).OnDelete(DeleteBehavior.SetNull);
        announcement.HasIndex(entity => entity.CreatedAt).IsDescending();
    }
}

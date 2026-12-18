using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TransitX.Models;

namespace TransitX.Data.Configurations;

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> notification)
    {
        notification.ToTable("Notifications", table =>
        {
            table.HasCheckConstraint("CK_Notifications_Kind",
                $"\"Kind\" IN ({string.Join(", ", NotificationKinds.All.Select(kind => $"'{kind}'"))})");
            // Only portal paths: never an absolute or protocol-relative address.
            table.HasCheckConstraint("CK_Notifications_Link",
                @"""Link"" IS NULL OR (""Link"" LIKE '/%' AND ""Link"" NOT LIKE '//%' AND ""Link"" NOT LIKE '/\\%')");
        });
        notification.HasOne<ApplicationUser>().WithMany().HasForeignKey(entity => entity.UserId).OnDelete(DeleteBehavior.Cascade);
        notification.HasIndex(entity => new { entity.UserId, entity.CreatedAt }).IsDescending(false, true);
        notification.HasIndex(entity => entity.UserId).HasFilter("\"ReadAt\" IS NULL").HasDatabaseName("IX_Notifications_Unread");
    }
}

internal sealed class NotificationPreferenceConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> user) =>
        user.ToTable(table => table.HasCheckConstraint("CK_AspNetUsers_MutedNotifications",
            "\"MutedNotifications\" BETWEEN 0 AND 15"));
}

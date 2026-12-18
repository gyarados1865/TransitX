using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TransitX.Models;

namespace TransitX.Data.Configurations;

public sealed class RegistrationConfiguration : IEntityTypeConfiguration<RegistrationRequest>
{
    public void Configure(EntityTypeBuilder<RegistrationRequest> request)
    {
        request.ToTable("RegistrationRequests", table =>
        {
            table.HasCheckConstraint("CK_RegistrationRequests_Profile", """
                ("Role" = 'Student' AND "Department" IS NOT NULL AND "Semester" IS NOT NULL AND "Semester" > 0 AND length("Identifier") <= 40)
                OR ("Role" = 'Driver' AND "Department" IS NULL AND "Semester" IS NULL)
                """);
            table.HasCheckConstraint("CK_RegistrationRequests_Approval", """
                ("ApprovedAt" IS NULL) = ("ApprovedByUserId" IS NULL)
                """);
            table.HasCheckConstraint("CK_RegistrationRequests_Home", TransportConfiguration.Coordinates("HomeLatitude", "HomeLongitude"));
        });
        request.HasIndex(row => new { row.ApprovedAt, row.SubmittedAt });
        request.HasOne(row => row.User).WithOne().HasForeignKey<RegistrationRequest>(row => row.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        request.HasOne<ApplicationUser>().WithMany().HasForeignKey(row => row.ApprovedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

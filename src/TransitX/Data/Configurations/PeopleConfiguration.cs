using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TransitX.Models;

namespace TransitX.Data.Configurations;

internal sealed class PeopleConfiguration :
    IEntityTypeConfiguration<Student>, IEntityTypeConfiguration<Driver>
{
    public void Configure(EntityTypeBuilder<Student> student)
    {
        student.ToTable("Students", table =>
        {
            table.HasCheckConstraint("CK_Students_Semester", "\"Semester\" > 0");
            table.HasCheckConstraint("CK_Students_Home", TransportConfiguration.Coordinates("HomeLatitude", "HomeLongitude"));
        });
        student.HasIndex(entity => entity.RegistrationNumber).IsUnique();
        student.HasOne(entity => entity.User).WithOne().HasForeignKey<Student>(entity => entity.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        student.HasOne(entity => entity.Route).WithMany().HasForeignKey(entity => entity.RouteId)
            .OnDelete(DeleteBehavior.Restrict);
        student.HasOne(entity => entity.Stop).WithMany().HasForeignKey(entity => entity.StopId)
            .OnDelete(DeleteBehavior.SetNull);
    }

    public void Configure(EntityTypeBuilder<Driver> driver)
    {
        driver.ToTable("Drivers", table =>
            table.HasCheckConstraint("CK_Drivers_Home", TransportConfiguration.Coordinates("HomeLatitude", "HomeLongitude")));
        driver.HasIndex(entity => entity.LicenseNumber).IsUnique();
        // A driver plans one route of their own, and each bus has one driver.
        driver.HasIndex(entity => entity.RouteId).IsUnique();
        driver.HasIndex(entity => entity.BusId).IsUnique();
        driver.HasOne(entity => entity.Route).WithMany().HasForeignKey(entity => entity.RouteId)
            .OnDelete(DeleteBehavior.SetNull);
        driver.HasOne(entity => entity.Bus).WithMany().HasForeignKey(entity => entity.BusId)
            .OnDelete(DeleteBehavior.Restrict);
        driver.HasOne(entity => entity.User).WithOne().HasForeignKey<Driver>(entity => entity.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TrackSure.AU.Models;

namespace TrackSure.AU.Data.Configurations;

internal sealed class PeopleConfiguration :
    IEntityTypeConfiguration<Student>, IEntityTypeConfiguration<Driver>
{
    public void Configure(EntityTypeBuilder<Student> student)
    {
        student.ToTable("Students", table =>
            table.HasCheckConstraint("CK_Students_Semester", "\"Semester\" > 0"));
        student.HasIndex(entity => entity.RegistrationNumber).IsUnique();
        student.HasOne(entity => entity.User).WithOne().HasForeignKey<Student>(entity => entity.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        student.HasOne(entity => entity.Route).WithMany().HasForeignKey(entity => entity.RouteId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<Driver> driver)
    {
        driver.HasIndex(entity => entity.LicenseNumber).IsUnique();
        driver.HasOne(entity => entity.User).WithOne().HasForeignKey<Driver>(entity => entity.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TransitX.Models;

namespace TransitX.Data.Configurations;

internal sealed class TripConfiguration :
    IEntityTypeConfiguration<Trip>, IEntityTypeConfiguration<Attendance>, IEntityTypeConfiguration<TripStudent>
{
    public void Configure(EntityTypeBuilder<Trip> trip)
    {
        trip.ToTable("Trips", table =>
        {
            table.HasCheckConstraint("CK_Trips_Times", "\"StartTime\" <> \"EndTime\"");
            table.HasCheckConstraint("CK_Trips_Status", "\"Status\" IN ('Scheduled', 'InProgress', 'Completed', 'Cancelled')");
            TransportConfiguration.Review(table, "Trips", "'Pending', 'Approved', 'Rejected'");
            // Only an approved trip can run.
            table.HasCheckConstraint("CK_Trips_RunsWhenApproved", "\"Status\" IN ('Scheduled', 'Cancelled') OR \"Approval\" = 'Approved'");
        });
        trip.Property(entity => entity.Status).HasConversion<string>().HasMaxLength(20);
        TransportConfiguration.Review(trip);
        trip.HasIndex(entity => new { entity.RouteId, entity.TripDate });
        trip.HasIndex(entity => new { entity.BusId, entity.TripDate });
        trip.HasIndex(entity => new { entity.DriverId, entity.TripDate });
        trip.HasOne(entity => entity.Bus).WithMany().HasForeignKey(entity => entity.BusId)
            .OnDelete(DeleteBehavior.Restrict);
        trip.HasOne(entity => entity.Driver).WithMany().HasForeignKey(entity => entity.DriverId)
            .OnDelete(DeleteBehavior.Restrict);
        trip.HasOne(entity => entity.Route).WithMany().HasForeignKey(entity => entity.RouteId)
            .OnDelete(DeleteBehavior.Restrict);
        trip.HasOne(entity => entity.Schedule).WithMany().HasForeignKey(entity => entity.ScheduleId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<Attendance> attendance)
    {
        attendance.ToTable("Attendance", table =>
            table.HasCheckConstraint("CK_Attendance_Status", "\"Status\" IN ('Present', 'Absent')"));
        attendance.Property(entity => entity.Status).HasConversion<string>().HasMaxLength(10);
        attendance.HasIndex(entity => new { entity.TripId, entity.StudentId }).IsUnique();
        attendance.HasIndex(entity => new { entity.StudentId, entity.AttendanceDate });
        attendance.HasOne(entity => entity.Student).WithMany().HasForeignKey(entity => entity.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
        attendance.HasOne(entity => entity.Trip).WithMany().HasForeignKey(entity => entity.TripId)
            .OnDelete(DeleteBehavior.Restrict);
        attendance.HasOne(entity => entity.MarkedByDriver).WithMany().HasForeignKey(entity => entity.MarkedByDriverId)
            .OnDelete(DeleteBehavior.Restrict);
        attendance.HasOne(entity => entity.MarkedByUser).WithMany().HasForeignKey(entity => entity.MarkedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
        attendance.HasOne<TripStudent>().WithMany().HasForeignKey(entity => new { entity.TripId, entity.StudentId })
            .OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<TripStudent> roster)
    {
        roster.HasKey(entity => new { entity.TripId, entity.StudentId });
        roster.HasOne(entity => entity.Trip).WithMany().HasForeignKey(entity => entity.TripId)
            .OnDelete(DeleteBehavior.Restrict);
        roster.HasOne(entity => entity.Student).WithMany().HasForeignKey(entity => entity.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

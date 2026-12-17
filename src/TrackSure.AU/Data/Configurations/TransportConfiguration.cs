using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TrackSure.AU.Models;

namespace TrackSure.AU.Data.Configurations;

internal sealed class TransportConfiguration :
    IEntityTypeConfiguration<Bus>, IEntityTypeConfiguration<RouteStop>, IEntityTypeConfiguration<Schedule>
{
    public void Configure(EntityTypeBuilder<Bus> bus)
    {
        bus.ToTable("Buses", table =>
        {
            table.HasCheckConstraint("CK_Buses_Capacity", "\"Capacity\" > 0");
            table.HasCheckConstraint("CK_Buses_Status", "\"Status\" IN ('Active', 'Maintenance', 'Inactive')");
        });
        bus.HasIndex(entity => entity.RegistrationNumber).IsUnique();
        bus.Property(entity => entity.Status).HasConversion<string>().HasMaxLength(20);
    }

    public void Configure(EntityTypeBuilder<RouteStop> stop)
    {
        stop.ToTable("RouteStops", table =>
            table.HasCheckConstraint("CK_RouteStops_StopOrder", "\"StopOrder\" > 0"));
        stop.HasIndex(entity => new { entity.RouteId, entity.StopOrder }).IsUnique();
        stop.HasOne(entity => entity.Route).WithMany(route => route.Stops).HasForeignKey(entity => entity.RouteId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<Schedule> schedule)
    {
        schedule.ToTable("Schedules", table =>
        {
            table.HasCheckConstraint("CK_Schedules_OperatingDays", "\"OperatingDays\" BETWEEN 1 AND 127");
            table.HasCheckConstraint("CK_Schedules_Times", "\"DepartureTime\" <> \"ExpectedArrivalTime\"");
        });
        schedule.HasOne(entity => entity.Route).WithMany().HasForeignKey(entity => entity.RouteId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

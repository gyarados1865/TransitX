using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TransitX.Models;

namespace TransitX.Data.Configurations;

internal sealed class TransportConfiguration :
    IEntityTypeConfiguration<Bus>, IEntityTypeConfiguration<RouteStop>, IEntityTypeConfiguration<Schedule>,
    IEntityTypeConfiguration<TransportRoute>
{
    public void Configure(EntityTypeBuilder<TransportRoute> route)
    {
        route.ToTable("Routes", table =>
        {
            table.HasCheckConstraint("CK_Routes_TimingSource", "\"TimingSource\" IS NULL OR \"TimingSource\" IN ('road', 'estimate')");
            table.HasCheckConstraint("CK_Routes_Legs",
                "(\"LegSeconds\" IS NULL) = (\"LegMeters\" IS NULL) AND (\"LegSeconds\" IS NULL OR " +
                "(cardinality(\"LegSeconds\") = cardinality(\"LegMeters\") AND cardinality(\"LegSeconds\") > 0))");
            Review(table, "Routes", "'Draft', 'Pending', 'Approved', 'Rejected'");
        });
        Review(route);
    }

    /// <summary>Stores the approval as text, and keeps a record in service only while it is approved.</summary>
    internal static void Review<T>(TableBuilder<T> table, string name, string allowed) where T : class
    {
        table.HasCheckConstraint($"CK_{name}_Approval", $"\"Approval\" IN ({allowed})");
        if (name != "Trips") table.HasCheckConstraint($"CK_{name}_ActiveWhenApproved", "NOT \"IsActive\" OR \"Approval\" = 'Approved'");
    }

    internal static void Review<T>(EntityTypeBuilder<T> entity) where T : class, IReviewed
    {
        entity.Property(record => record.Approval).HasConversion<string>().HasMaxLength(10);
        entity.HasIndex(record => record.Approval);
    }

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
        {
            table.HasCheckConstraint("CK_RouteStops_StopOrder", "\"StopOrder\" > 0");
            table.HasCheckConstraint("CK_RouteStops_Location", Coordinates("Latitude", "Longitude"));
        });
        stop.HasIndex(entity => new { entity.RouteId, entity.StopOrder }).IsUnique();
        stop.HasOne(entity => entity.Route).WithMany(route => route.Stops).HasForeignKey(entity => entity.RouteId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    /// <summary>
    /// Both coordinates or neither, each within its valid range. Written so it never evaluates to NULL,
    /// because PostgreSQL accepts a row whose check is NULL.
    /// </summary>
    internal static string Coordinates(string latitude, string longitude) =>
        $"(\"{latitude}\" IS NULL) = (\"{longitude}\" IS NULL) AND " +
        $"(\"{latitude}\" IS NULL OR (\"{latitude}\" BETWEEN -90 AND 90 AND \"{longitude}\" BETWEEN -180 AND 180))";

    public void Configure(EntityTypeBuilder<Schedule> schedule)
    {
        schedule.ToTable("Schedules", table =>
        {
            table.HasCheckConstraint("CK_Schedules_OperatingDays", "\"OperatingDays\" BETWEEN 1 AND 127");
            table.HasCheckConstraint("CK_Schedules_Times", "\"DepartureTime\" <> \"ExpectedArrivalTime\"");
            table.HasCheckConstraint("CK_Schedules_Direction", "\"Direction\" IN (0, 1)");
            Review(table, "Schedules", "'Pending', 'Approved', 'Rejected'");
        });
        Review(schedule);
        schedule.HasOne(entity => entity.Route).WithMany().HasForeignKey(entity => entity.RouteId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

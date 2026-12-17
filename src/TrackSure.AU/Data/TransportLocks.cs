using Microsoft.EntityFrameworkCore;

namespace TrackSure.AU.Data;

internal static class TransportLocks
{
    // Call inside a transaction before checking or changing assignments.
    public static Task BusAsync(ApplicationDbContext db, int id) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM tracksure."Buses" WHERE "Id" = {id} FOR UPDATE""");

    public static Task DriverAsync(ApplicationDbContext db, int id) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM tracksure."Drivers" WHERE "Id" = {id} FOR UPDATE""");

    public static Task RouteAsync(ApplicationDbContext db, int id) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM tracksure."Routes" WHERE "Id" = {id} FOR UPDATE""");

    public static Task ScheduleAsync(ApplicationDbContext db, int id) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM tracksure."Schedules" WHERE "Id" = {id} FOR UPDATE""");

    public static Task TripAsync(ApplicationDbContext db, int id) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM tracksure."Trips" WHERE "Id" = {id} FOR UPDATE""");
}

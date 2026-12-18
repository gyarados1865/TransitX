using Microsoft.EntityFrameworkCore;
using TransitX.Data;
using TransitX.Models;

namespace TransitX.Services;

/// <summary>
/// Gives each active driver one bus of their own. A driver is given the first free bus in service when their account is
/// approved, and drivers still waiting get one as soon as a bus is added, returns to service or is released.
/// </summary>
internal static class BusAssignment
{
    /// <summary>Gives the driver the first free bus in service if they have none, and returns its registration.</summary>
    public static async Task<string?> AssignAsync(ApplicationDbContext db, int driverId)
    {
        // SKIP LOCKED lets two approvals at once take different buses instead of waiting for, and then sharing, the same one.
        var busId = (await db.Database.SqlQuery<int?>($"""
            UPDATE tracksure."Drivers" SET "BusId" = (
                SELECT bus."Id" FROM tracksure."Buses" bus
                WHERE bus."Status" = 'Active'
                  AND NOT EXISTS (SELECT 1 FROM tracksure."Drivers" holder WHERE holder."BusId" = bus."Id")
                ORDER BY bus."Id" LIMIT 1 FOR UPDATE SKIP LOCKED)
            WHERE "Id" = {driverId} AND "BusId" IS NULL
            RETURNING "BusId" AS "Value"
            """).ToListAsync()).SingleOrDefault();
        return busId is int id ? await db.Buses.Where(bus => bus.Id == id).Select(bus => bus.RegistrationNumber).SingleAsync() : null;
    }

    /// <summary>
    /// Gives free buses to active drivers who have none, longest waiting first, and tells each driver. A driver the office
    /// has just left without a bus is skipped.
    /// </summary>
    public static async Task AssignWaitingDriversAsync(ApplicationDbContext db, int? except = null)
    {
        var waiting = await db.Drivers.Where(driver => driver.BusId == null && driver.IsActive && driver.User.IsActive && driver.Id != except)
            .OrderBy(driver => driver.Id).Select(driver => new { driver.Id, driver.UserId }).ToListAsync();
        foreach (var driver in waiting)
        {
            if (await AssignAsync(db, driver.Id) is not { } bus) break;
            await NotificationService.QueueAsync(db, [driver.UserId], NotificationKinds.Account, "Bus assigned",
                $"You now drive {bus}. Your trips use this bus.", "/driver");
        }
    }

    /// <summary>The warning shown to the office when an approved driver is left without a bus.</summary>
    public static string NoBusWarning(string driver) =>
        $"No bus is free for {driver}: every bus in service already has a driver. Add a bus or return one to service on the Buses page, " +
        $"and it is given to {driver} automatically.";

    /// <summary>Tells every administrator that an approved driver has no bus, so they can add or free one.</summary>
    public static Task WarnNoBusAsync(ApplicationDbContext db, string driver) =>
        NotificationService.QueueForRoleAsync(db, TransitX.Authorization.PortalRoles.Admin, NotificationKinds.Account, "No bus for a driver",
            NoBusWarning(driver), "/admin/buses");

    /// <summary>Takes a bus away from whichever driver holds it, telling them why.</summary>
    public static async Task ReleaseBusAsync(ApplicationDbContext db, int busId, string reason)
    {
        var holder = await db.Drivers.Where(driver => driver.BusId == busId)
            .Select(driver => new { driver.Id, driver.UserId, Bus = driver.Bus!.RegistrationNumber }).SingleOrDefaultAsync();
        if (holder is null) return;
        await db.Drivers.Where(driver => driver.Id == holder.Id).ExecuteUpdateAsync(update => update.SetProperty(driver => driver.BusId, (int?)null));
        await NotificationService.QueueAsync(db, [holder.UserId], NotificationKinds.Account, "Bus changed",
            $"{holder.Bus} {reason}. You are given another bus as soon as one is free.", "/driver");
    }
}

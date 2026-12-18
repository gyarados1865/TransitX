using Microsoft.EntityFrameworkCore;
using Npgsql;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

public sealed class BusManagement(PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts)
{
    public async Task<TablePage<BusRow>> ListAsync(string? search, BusStatus? status, int page)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        var buses = db.Buses.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = TableQueries.ContainsPattern(search);
            buses = buses.Where(bus => EF.Functions.ILike(bus.RegistrationNumber, pattern) ||
                EF.Functions.ILike(bus.Model, pattern));
        }
        if (status is BusStatus filter) buses = buses.Where(bus => bus.Status == filter);

        return await buses.OrderBy(bus => bus.RegistrationNumber).ThenBy(bus => bus.Id)
            .Select(bus => new BusRow(bus.Id, bus.RegistrationNumber, bus.Model, bus.Capacity, bus.Status,
                db.Drivers.Where(driver => driver.BusId == bus.Id).Select(driver => driver.User.FullName).FirstOrDefault()))
            .GetPageAsync(page);
    }

    public async Task<BusInput?> FindAsync(int id)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        return await db.Buses.AsNoTracking().Where(bus => bus.Id == id)
            .Select(bus => new BusInput
            {
                Id = bus.Id, RegistrationNumber = bus.RegistrationNumber, Model = bus.Model,
                Capacity = bus.Capacity, Status = bus.Status, Description = bus.Description
            }).SingleOrDefaultAsync();
    }

    public async Task<IReadOnlyList<DashboardTrip>> GetAssignmentsAsync(int id)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        return await db.Trips.AsNoTracking().Where(trip => trip.BusId == id)
            .OrderByDescending(trip => trip.TripDate).ThenByDescending(trip => trip.StartTime).ThenByDescending(trip => trip.Id)
            .Take(12).Select(trip => new DashboardTrip(trip.Route.RouteName, trip.Bus.RegistrationNumber,
                trip.Driver.User.FullName, trip.TripDate, trip.StartTime, trip.Status)).ToListAsync();
    }

    public async Task<IReadOnlyList<string>> SaveAsync(BusInput input)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        var errors = InputValidation.GetErrors(input);
        if (errors.Count > 0) return errors;

        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var number = input.RegistrationNumber.Trim().ToUpperInvariant();
        var leavingService = false;
        Bus? bus;
        if (input.Id == 0)
        {
            bus = new Bus { RegistrationNumber = number, Model = input.Model.Trim() };
            db.Buses.Add(bus);
        }
        else
        {
            await TransportLocks.BusAsync(db, input.Id);
            bus = await db.Buses.FindAsync(input.Id);
            if (bus is null) return ["The bus record could not be found."];
            if (bus.Status != input.Status && input.Status != BusStatus.Active &&
                await db.Trips.AnyAsync(trip => trip.BusId == bus.Id && trip.Approval != ApprovalStatus.Rejected &&
                    (trip.Status == TripStatus.Scheduled || trip.Status == TripStatus.InProgress)))
            {
                return ["Disapprove or delete this bus's upcoming trips and let ongoing trips finish before taking it out of service."];
            }

            leavingService = bus.Status == BusStatus.Active && input.Status != BusStatus.Active;
        }

        bus.RegistrationNumber = number;
        bus.Model = input.Model.Trim();
        bus.Capacity = input.Capacity;
        bus.Status = input.Status;
        bus.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        try
        {
            await db.SaveChangesAsync();
            // A bus out of service is released from its driver; a new or returning bus goes to a driver who has none.
            if (leavingService) await BusAssignment.ReleaseBusAsync(db, bus.Id, "is out of service");
            await BusAssignment.AssignWaitingDriversAsync(db);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return [];
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return ["That bus registration number is already in use."];
        }
    }
}

public sealed record BusRow(int Id, string Registration, string Model, int Capacity, BusStatus Status, string? Driver);

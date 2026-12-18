using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Models;
using TransitX.Services;
using TransitX.ViewModels;
using Xunit;

namespace TransitX.Tests;

[Collection("Portal workflow tests")]
public sealed class FleetTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [DatabaseFact]
    public async Task FleetChangesRespectExistingTripAssignments()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var buses = new BusManagement(session.Access, session.Contexts);
        var drivers = new DriverManagement(session.Access, session.Contexts, session.Scopes);
        var provisioning = new AccountProvisioning(session.Access, session.Scopes);
        var db = session.Database;
        var token = Guid.NewGuid().ToString("N");
        var email = $"fleet-test-{token}@example.test";
        int? busId = null;
        TransportRoute? route = null;
        Trip? trip = null;

        try
        {
            var busInput = new BusInput { Model = "Temporary fleet vehicle", RegistrationNumber = token };
            Assert.NotEmpty(await buses.SaveAsync(busInput));
            busInput.Capacity = 40;
            Assert.Empty(await buses.SaveAsync(busInput));
            var bus = Assert.Single((await buses.ListAsync(token, BusStatus.Active, 1)).Items);
            busId = bus.Id;
            Assert.NotEmpty(await buses.SaveAsync(busInput));

            var driverInput = new AccountInput
            {
                Role = PortalRoles.Driver,
                FullName = "Temporary fleet driver",
                Email = email,
                Password = $"Test!{Guid.NewGuid():N}9a",
                LicenseNumber = token
            };
            Assert.Empty(await provisioning.CreateAsync(driverInput));
            driverInput.Email = $"fleet-duplicate-{token}@example.test";
            Assert.NotEmpty(await provisioning.CreateAsync(driverInput));
            Assert.Null(await session.Users.FindByEmailAsync(driverInput.Email));
            var driver = Assert.Single((await drivers.ListAsync(token, true, 1)).Items);
            // The new bus was the only free one, so the new driver was given it.
            Assert.Equal(token.ToUpperInvariant(), driver.Bus);
            Assert.Equal(driver.Name, Assert.Single((await buses.ListAsync(token, null, 1)).Items).Driver);
            var editor = await drivers.FindAsync(driver.Id);
            Assert.NotNull(editor);
            Assert.Equal(bus.Id, editor.BusId);
            Assert.Contains(await drivers.ListBusesAsync(driver.Id), choice => choice.Id == bus.Id);
            editor.FullName = "Updated fleet driver";
            Assert.Empty(await drivers.UpdateAsync(editor));

            route = new TransportRoute { RouteName = $"Fleet test route {token}", StartPoint = "Campus", EndPoint = "Station" };
            trip = new Trip
            {
                BusId = bus.Id, DriverId = driver.Id, Route = route,
                TripDate = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(1)), StartTime = new(8, 0), EndTime = new(9, 0)
            };
            db.Trips.Add(trip);
            await db.SaveChangesAsync();

            var busEditor = await buses.FindAsync(bus.Id);
            Assert.NotNull(busEditor);
            busEditor.Status = BusStatus.Maintenance;
            Assert.NotEmpty(await buses.SaveAsync(busEditor));
            Assert.NotEmpty(await drivers.SetActiveAsync(driver.Id, false));

            Assert.NotEmpty(await drivers.UpdateAsync(WithBus(editor, 0)));

            trip.Status = TripStatus.Completed;
            await db.SaveChangesAsync();
            // A bus leaving service is taken from its driver, and given back when it returns.
            Assert.Empty(await buses.SaveAsync(busEditor));
            Assert.Null(await BusOfAsync(driver.Id));
            Assert.Equal("Bus changed", await LatestTitleAsync());
            busEditor.Status = BusStatus.Active;
            Assert.Empty(await buses.SaveAsync(busEditor));
            Assert.Equal(bus.Id, await BusOfAsync(driver.Id));
            Assert.Equal("Bus assigned", await LatestTitleAsync());
            Assert.Empty(await drivers.UpdateAsync(WithBus(editor, 0)));
            Assert.Null(await BusOfAsync(driver.Id));
            Assert.Empty(await drivers.UpdateAsync(WithBus(editor, bus.Id)));
            Assert.Equal(bus.Id, await BusOfAsync(driver.Id));

            // Disapproving a driver frees their bus; one with trip history cannot be deleted.
            Assert.Empty(await drivers.SetActiveAsync(driver.Id, false));
            Assert.Null(await BusOfAsync(driver.Id));
            Assert.Single((await drivers.ListAsync(token, false, 1)).Items);
            Assert.Contains("history", Assert.Single(await drivers.DeleteAsync(driver.Id)));
            Assert.Empty(await drivers.SetActiveAsync(driver.Id, true));
            Assert.Equal(bus.Id, await BusOfAsync(driver.Id));
            Assert.Equal(TripStatus.Completed, Assert.Single(await buses.GetAssignmentsAsync(bus.Id)).Status);
        }
        finally
        {
            if (trip is { Id: > 0 }) db.Trips.Remove(trip);
            if (route is { Id: > 0 }) db.Routes.Remove(route);
            await db.SaveChangesAsync();
            var user = await session.Users.FindByEmailAsync(email);
            if (user is not null)
            {
                await db.Drivers.Where(driver => driver.UserId == user.Id).ExecuteDeleteAsync();
                Assert.True((await session.Users.DeleteAsync(user)).Succeeded);
            }

            if (busId is int id) await db.Buses.Where(bus => bus.Id == id).ExecuteDeleteAsync();
        }

        Task<int?> BusOfAsync(int driverId) =>
            db.Drivers.AsNoTracking().Where(driver => driver.Id == driverId).Select(driver => driver.BusId).SingleAsync();

        Task<string> LatestTitleAsync() => db.Notifications.Where(notice => db.Users.Any(user => user.Id == notice.UserId && user.Email == email))
            .OrderByDescending(notice => notice.Id).Select(notice => notice.Title).FirstAsync();
    }

    private static DriverInput WithBus(DriverInput input, int busId) => new()
    {
        Id = input.Id, FullName = input.FullName, Email = input.Email, Phone = input.Phone, LicenseNumber = input.LicenseNumber, BusId = busId
    };
}

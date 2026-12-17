using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using TrackSure.AU.Authorization;
using TrackSure.AU.Models;
using TrackSure.AU.Services;
using TrackSure.AU.ViewModels;
using Xunit;

namespace TrackSure.AU.Tests;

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
            var editor = await drivers.FindAsync(driver.Id);
            Assert.NotNull(editor);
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

            trip.Status = TripStatus.Completed;
            await db.SaveChangesAsync();
            Assert.Empty(await buses.SaveAsync(busEditor));
            Assert.Empty(await drivers.SetActiveAsync(driver.Id, false));
            Assert.Single((await drivers.ListAsync(token, false, 1)).Items);
            Assert.Equal(TripStatus.Completed, Assert.Single(await buses.GetAssignmentsAsync(bus.Id)).Status);
        }
        finally
        {
            if (trip is { Id: > 0 }) db.Trips.Remove(trip);
            if (route is { Id: > 0 }) db.Routes.Remove(route);
            await db.SaveChangesAsync();
            if (busId is int id) await db.Buses.Where(bus => bus.Id == id).ExecuteDeleteAsync();
            var user = await session.Users.FindByEmailAsync(email);
            if (user is not null)
            {
                await db.Drivers.Where(driver => driver.UserId == user.Id).ExecuteDeleteAsync();
                Assert.True((await session.Users.DeleteAsync(user)).Succeeded);
            }
        }
    }
}

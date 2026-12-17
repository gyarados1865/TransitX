using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using TrackSure.AU.Authorization;
using TrackSure.AU.Models;
using TrackSure.AU.Services;
using TrackSure.AU.ViewModels;
using Xunit;

namespace TrackSure.AU.Tests;

[Collection("Portal workflow tests")]
public sealed class TripTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [DatabaseFact]
    public async Task TripsEnforceConcurrentAssignmentsAndDriverOwnership()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var provisioning = new AccountProvisioning(session.Access, session.Scopes);
        var trips = new TripManagement(session.Access, session.Contexts);
        var db = session.Database;
        var token = Guid.NewGuid().ToString("N");
        var route = new TransportRoute { RouteName = $"Trip test route {token}", StartPoint = "Campus", EndPoint = "Station" };
        var firstBus = new Bus { RegistrationNumber = $"A-{token}", Model = "Trip test bus", Capacity = 40 };
        var otherBus = new Bus { RegistrationNumber = $"B-{token}", Model = "Trip test bus", Capacity = 40 };
        db.AddRange(route, firstBus, otherBus);
        await db.SaveChangesAsync();
        var firstEmail = $"trip-a-{token}@example.test";
        var otherEmail = $"trip-b-{token}@example.test";
        var date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7));

        try
        {
            foreach (var (email, license) in new[] { (firstEmail, $"A-{token}"), (otherEmail, $"B-{token}") })
            {
                Assert.Empty(await provisioning.CreateAsync(new AccountInput
                {
                    Role = PortalRoles.Driver, FullName = "Trip test driver", Email = email,
                    Password = $"Test!{Guid.NewGuid():N}9a", LicenseNumber = license
                }));
            }

            var first = await db.Drivers.AsNoTracking().Include(driver => driver.User).SingleAsync(driver => driver.User.Email == firstEmail);
            var other = await db.Drivers.AsNoTracking().Include(driver => driver.User).SingleAsync(driver => driver.User.Email == otherEmail);
            var driverTrips = new TripManagement(await session.AccessForAsync(first.User), session.Contexts);
            var otherTrips = new TripManagement(await session.AccessForAsync(other.User), session.Contexts);

            var results = await Task.WhenAll(
                trips.SaveAsync(Input(firstBus.Id, first.Id, date, new(23, 0), new(1, 0))),
                trips.SaveAsync(Input(firstBus.Id, first.Id, date, new(23, 0), new(1, 0))));
            Assert.Single(results, errors => errors.Count == 0);
            Assert.Single(results, errors => errors.Count > 0);
            Assert.Contains("bus", Assert.Single(await trips.SaveAsync(Input(firstBus.Id, other.Id, date.AddDays(1), new(0, 0), new(0, 30)))));
            Assert.Contains("driver", Assert.Single(await trips.SaveAsync(Input(otherBus.Id, first.Id, date.AddDays(1), new(0, 0), new(0, 30)))));
            Assert.Empty(await trips.SaveAsync(Input(firstBus.Id, first.Id, date.AddDays(1), new(1, 0), new(2, 0))));

            var assignments = await driverTrips.ListForDriverAsync(null, 1);
            var overnight = Assert.Single(assignments.Items, trip => trip.Date == date);
            var next = Assert.Single(assignments.Items, trip => trip.Date == date.AddDays(1));
            Assert.Empty((await otherTrips.ListForDriverAsync(null, 1)).Items);
            Assert.NotEmpty(await otherTrips.StartAsync(overnight.Id));
            Assert.Empty(await driverTrips.StartAsync(overnight.Id));
            Assert.NotEmpty(await driverTrips.StartAsync(next.Id));
            Assert.Empty(await driverTrips.CompleteAsync(overnight.Id));
            Assert.NotEmpty(await driverTrips.StartAsync(overnight.Id));
            Assert.Empty(await trips.CancelAsync(next.Id));
            Assert.NotEmpty(await driverTrips.StartAsync(next.Id));
        }
        finally
        {
            await db.Trips.Where(trip => trip.RouteId == route.Id).ExecuteDeleteAsync();
            await db.Routes.Where(record => record.Id == route.Id).ExecuteDeleteAsync();
            await db.Buses.Where(bus => bus.Id == firstBus.Id || bus.Id == otherBus.Id).ExecuteDeleteAsync();
            foreach (var email in new[] { firstEmail, otherEmail })
            {
                var user = await session.Users.FindByEmailAsync(email);
                if (user is null) continue;
                await db.Drivers.Where(driver => driver.UserId == user.Id).ExecuteDeleteAsync();
                Assert.True((await session.Users.DeleteAsync(user)).Succeeded);
            }
        }

        TripInput Input(int bus, int driver, DateOnly day, TimeOnly start, TimeOnly end) =>
            new() { BusId = bus, DriverId = driver, RouteId = route.Id, Date = day, Start = start, End = end };
    }
}

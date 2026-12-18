using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Models;
using TransitX.Services;
using TransitX.ViewModels;
using Xunit;

namespace TransitX.Tests;

[Collection("Portal workflow tests")]
public sealed class RouteApprovalTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [DatabaseFact]
    public async Task TheOfficePlansRoutesAndAssignsDriversWhoOnlyViewThem()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var db = session.Database;
        var token = Guid.NewGuid().ToString("N");
        var email = $"route-driver-{token}@example.test";
        var name = $"Office route {token}";
        var office = new RouteManagement(session.Access, session.Contexts);
        var planner = RouteMapTesting.Create(session.Access, session.Contexts);
        int? routeId = null;

        try
        {
            Assert.Empty(await new AccountProvisioning(session.Access, session.Scopes).CreateAsync(new AccountInput
            {
                Role = PortalRoles.Driver, FullName = $"Route driver {token}", Email = email,
                Password = $"Test!{Guid.NewGuid():N}9a", LicenseNumber = $"R-{token}"
            }));
            var driver = await db.Drivers.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == email);
            var driverAccess = await session.AccessForAsync(driver.User);
            var driving = RouteMapTesting.Create(driverAccess, session.Contexts);
            Assert.Null(await driving.GetDriverRouteAsync());

            // Only the office creates routes; a new route is planned before it goes into service.
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                driving.CreateRouteAsync(new RouteDetailsInput { Name = name, StartArea = "G-11" }));
            Assert.NotEmpty((await planner.CreateRouteAsync(new RouteDetailsInput { Name = "", StartArea = "G-11" })).Errors);
            Assert.Contains(await planner.ListDriverChoicesAsync(null), choice => choice.Id == driver.Id);
            var created = await planner.CreateRouteAsync(new RouteDetailsInput { Name = name, StartArea = "G-11 Markaz", DriverId = driver.Id });
            Assert.Empty(created.Errors);
            routeId = created.RouteId;
            var id = Assert.IsType<int>(routeId);
            var draft = (await planner.GetAsync(id))!;
            Assert.Equal((ApprovalStatus.Draft, false, true), (draft.Approval, draft.IsActive, draft.CanEdit));
            Assert.Equal((driver.Id, driver.User.FullName), (draft.DriverId, draft.DriverName));
            Assert.True(await db.Notifications.AnyAsync(notice => notice.UserId == driver.UserId && notice.Title == "Route assigned"));

            // A driver has one route: they are no longer offered for another one.
            Assert.DoesNotContain(await planner.ListDriverChoicesAsync(null), choice => choice.Id == driver.Id);
            var second = await planner.CreateRouteAsync(new RouteDetailsInput { Name = $"{name} second", StartArea = "G-9", DriverId = driver.Id });
            Assert.Contains("already drives", Assert.Single(second.Errors));
            Assert.False(await db.Routes.AnyAsync(route => route.RouteName == $"{name} second"));

            // The office adds and orders the stops; the run starts at the first stop and ends at campus.
            Assert.Empty(await planner.AddStopAsync(id, RouteMapTesting.Stop("G-9 Markaz", 33.6866, 73.0290)));
            Assert.Empty(await planner.AddStopAsync(id, RouteMapTesting.Stop("G-10 Markaz", 33.6766, 73.0130)));
            Assert.NotEmpty(await planner.AddStopAsync(id, new StopDraft { Name = "" }));
            Assert.Equal(2, (await planner.GetAsync(id))!.LegSeconds!.Count);
            Assert.Equal(3, RouteMapService.RoadPoints((await planner.GetAsync(id))!)!.Count);

            // Find best order: G-10 is farther from campus, so the shortest run picks it up first.
            Assert.Empty(await planner.ArrangeStopsAsync(id));
            var arranged = (await planner.GetAsync(id))!;
            Assert.Equal(["G-10 Markaz", "G-9 Markaz"], arranged.Stops.Select(stop => stop.Name));
            Assert.Equal(2, arranged.LegSeconds!.Count);

            // The driver sees their route but cannot change it or decide on it.
            var driverView = (await driving.GetDriverRouteAsync())!;
            Assert.Equal((id, MapViewer.Driver, false), (driverView.RouteId, driverView.Viewer, driverView.CanEdit));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => driving.AddStopAsync(id, RouteMapTesting.Stop("Driver stop", 33.69, 73.02)));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => driving.ArrangeStopsAsync(id));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => driving.UpdateRouteAsync(id, new RouteDetailsInput { Name = "Mine", StartArea = "Here" }));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new RouteManagement(driverAccess, session.Contexts).ApproveAsync(id));

            // Putting the route in service needs every stop on the map.
            Assert.Empty(await planner.AddStopAsync(id, RouteMapTesting.Stop("Metro", 33.6900, 73.0200)));
            Assert.Empty(await office.ApproveAsync(id));
            Assert.NotEmpty(await office.ApproveAsync(id));
            var approved = await db.Routes.AsNoTracking().SingleAsync(route => route.Id == id);
            Assert.Equal((ApprovalStatus.Approved, true), (approved.Approval, approved.IsActive));
            Assert.True(await db.Notifications.AnyAsync(notice => notice.UserId == driver.UserId && notice.Title == "Route in service"));
            var row = Assert.Single((await office.ListAsync(name, ApprovalStatus.Approved, 1)).Items);
            Assert.Equal((driver.User.FullName, 3), (row.Driver, row.StopCount));

            // The office can keep editing a route in service, and take it out of service.
            Assert.Empty(await planner.UpdateRouteAsync(id, new RouteDetailsInput { Name = $"{name} renamed", StartArea = "G-10", DriverId = driver.Id }));
            Assert.Equal($"{name} renamed", (await driving.GetDriverRouteAsync())!.Name);
            Assert.Empty(await office.DisapproveAsync(id, null));
            var withdrawn = await db.Routes.AsNoTracking().SingleAsync(route => route.Id == id);
            Assert.Equal((ApprovalStatus.Rejected, false), (withdrawn.Approval, withdrawn.IsActive));

            // Taking the driver off the route tells them, and frees them for another route.
            Assert.Empty(await planner.UpdateRouteAsync(id, new RouteDetailsInput { Name = $"{name} renamed", StartArea = "G-10" }));
            Assert.Null(await driving.GetDriverRouteAsync());
            Assert.True(await db.Notifications.AnyAsync(notice => notice.UserId == driver.UserId && notice.Title == "Route changed"));
            Assert.Contains(await planner.ListDriverChoicesAsync(null), choice => choice.Id == driver.Id);

            Assert.Empty(await office.DeleteAsync(id));
            Assert.False(await db.Routes.AnyAsync(route => route.Id == id));
            Assert.False(await db.RouteStops.AnyAsync(stop => stop.RouteId == id));
            routeId = null;
        }
        finally
        {
            // Office notices name the route; remove them so real administrators never see test routes.
            await db.Notifications.Where(notice => notice.Body.Contains(token)).ExecuteDeleteAsync();
            await db.Routes.Where(route => route.RouteName.Contains(token) && route.Id != routeId).ExecuteDeleteAsync();
            if (routeId is int leftover)
            {
                await db.Drivers.Where(record => record.RouteId == leftover).ExecuteUpdateAsync(update => update.SetProperty(record => record.RouteId, (int?)null));
                await db.RouteStops.Where(stop => stop.RouteId == leftover).ExecuteDeleteAsync();
                await db.Routes.Where(route => route.Id == leftover).ExecuteDeleteAsync();
            }

            var user = await session.Users.FindByEmailAsync(email);
            if (user is not null)
            {
                await db.Drivers.Where(record => record.UserId == user.Id).ExecuteDeleteAsync();
                Assert.True((await session.Users.DeleteAsync(user)).Succeeded);
            }
        }
    }
}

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
    public async Task DriversPlanTheirOwnRouteAndTheOfficeReviewsIt()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var db = session.Database;
        var token = Guid.NewGuid().ToString("N");
        var email = $"route-driver-{token}@example.test";
        var name = $"Approval route {token}";
        var office = new RouteManagement(session.Access, session.Contexts);
        int? routeId = null;

        try
        {
            Assert.Empty(await new AccountProvisioning(session.Access, session.Scopes).CreateAsync(new AccountInput
            {
                Role = PortalRoles.Driver, FullName = "Route approval driver", Email = email,
                Password = $"Test!{Guid.NewGuid():N}9a", LicenseNumber = $"R-{token}"
            }));
            var driver = await db.Drivers.AsNoTracking().Include(record => record.User).SingleAsync(record => record.User.Email == email);
            var driverAccess = await session.AccessForAsync(driver.User);
            var maps = RouteMapTesting.Create(driverAccess, session.Contexts);

            // A driver starts with no route and creates one draft of their own.
            Assert.Null((await maps.GetDriverSetupAsync()).RouteId);
            Assert.NotEmpty(await maps.CreateDriverRouteAsync(new DriverRouteInput { Name = "", StartArea = "G-11" }));
            Assert.Empty(await maps.CreateDriverRouteAsync(new DriverRouteInput { Name = name, StartArea = "G-11 Markaz" }));
            Assert.NotEmpty(await maps.CreateDriverRouteAsync(new DriverRouteInput { Name = $"{name} again", StartArea = "G-11" }));
            routeId = (await maps.GetDriverSetupAsync()).RouteId;
            var id = Assert.IsType<int>(routeId);
            var draft = (await maps.GetAsync(id))!;
            Assert.Equal(ApprovalStatus.Draft, draft.Approval);
            Assert.False(draft.IsActive);
            Assert.True(draft.CanEdit);

            // Stops keep their order, and the route cannot be submitted without the driver's home.
            Assert.Empty(await maps.AddStopAsync(id, RouteMapTesting.Stop("G-10 Markaz", 33.6766, 73.0130)));
            Assert.Empty(await maps.AddStopAsync(id, RouteMapTesting.Stop("G-9 Markaz", 33.6866, 73.0290)));
            Assert.NotEmpty(await maps.AddStopAsync(id, new StopDraft { Name = "" }));
            var stops = (await maps.GetAsync(id))!.Stops;
            Assert.Empty(await maps.MoveStopAsync(id, stops[1].Id, earlier: true));
            Assert.NotEmpty(await maps.MoveStopAsync(id, stops[1].Id, earlier: true));
            Assert.Equal(["G-9 Markaz", "G-10 Markaz"], (await maps.GetAsync(id))!.Stops.Select(stop => stop.Name));
            Assert.Equal(2, (await maps.GetAsync(id))!.LegSeconds!.Count);
            Assert.Contains(await maps.SubmitRouteAsync(id), error => error.Contains("home", StringComparison.Ordinal));
            Assert.Contains("home", Assert.Single(await maps.ArrangeStopsAsync(id)));

            // The home starts the route: one more leg, and the first stop is reached after leaving home.
            Assert.NotEmpty(await maps.SetDriverHomeAsync(31.52, 74.35));
            Assert.Empty(await maps.SetDriverHomeAsync(33.6680, 72.9960));
            var planned = (await maps.GetAsync(id))!;
            Assert.True(planned.HasStart);
            Assert.NotNull(planned.Start);
            Assert.Equal(3, planned.LegSeconds!.Count);
            Assert.Equal(4, RouteMapService.RoadPoints(planned)!.Count);
            Assert.Equal(new GeoPoint(33.668, 72.996), RouteMapService.RoadPoints(planned)![0]);

            // Find best order: G-10 lies between the home and G-9 on the way to campus, so it comes first.
            Assert.Empty(await maps.ArrangeStopsAsync(id));
            var arranged = (await maps.GetAsync(id))!;
            Assert.Equal(["G-10 Markaz", "G-9 Markaz"], arranged.Stops.Select(stop => stop.Name));
            Assert.Equal(3, arranged.LegSeconds!.Count);

            Assert.Empty(await maps.SubmitRouteAsync(id));
            var pending = (await maps.GetAsync(id))!;
            Assert.Equal(ApprovalStatus.Pending, pending.Approval);
            Assert.False(pending.CanEdit);
            Assert.NotEmpty(await maps.AddStopAsync(id, RouteMapTesting.Stop("Late stop", 33.69, 73.02)));
            Assert.NotEmpty(await maps.SetDriverHomeAsync(33.6690, 72.9970));
            Assert.True(await db.Notifications.AnyAsync(notice => notice.Title == "Route waiting for approval" &&
                notice.Body.Contains(name)));

            // Only the office decides, and it sees the driver's home.
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new RouteManagement(driverAccess, session.Contexts).ApproveAsync(id));
            var row = Assert.Single((await office.ListAsync(name, ApprovalStatus.Pending, 1)).Items);
            Assert.Equal("Route approval driver", row.Driver);
            Assert.Equal(2, row.StopCount);
            var officeView = await RouteMapTesting.Create(session.Access, session.Contexts).GetAsync(id);
            Assert.Equal(MapViewer.Office, officeView!.Viewer);
            Assert.NotNull(officeView.Start);
            Assert.False(officeView.CanEdit);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                RouteMapTesting.Create(session.Access, session.Contexts).AddStopAsync(id, RouteMapTesting.Stop("Office stop", 33.69, 73.02)));

            Assert.Empty(await office.DisapproveAsync(id, "  Add a stop near the metro.  "));
            var rejected = await db.Routes.AsNoTracking().SingleAsync(route => route.Id == id);
            Assert.Equal((ApprovalStatus.Rejected, false, "Add a stop near the metro."), (rejected.Approval, rejected.IsActive, rejected.ReviewNote));
            Assert.True(await db.Notifications.AnyAsync(notice => notice.UserId == driver.UserId && notice.Title == "Route not approved"));
            Assert.NotEmpty(await office.ApproveAsync(id));

            // A disapproved route opens for changes and goes back for review.
            Assert.Empty(await maps.AddStopAsync(id, RouteMapTesting.Stop("Metro", 33.6900, 73.0200)));
            Assert.Empty(await maps.SubmitRouteAsync(id));
            Assert.Empty(await office.ApproveAsync(id));
            var approved = await db.Routes.AsNoTracking().SingleAsync(route => route.Id == id);
            Assert.Equal((ApprovalStatus.Approved, true, null), (approved.Approval, approved.IsActive, approved.ReviewNote));
            Assert.NotEmpty(await maps.AddStopAsync(id, RouteMapTesting.Stop("After approval", 33.69, 73.02)));

            // Changing an approved route takes it out of service until it is approved again.
            Assert.Empty(await maps.ReopenRouteAsync(id));
            var reopened = await db.Routes.AsNoTracking().SingleAsync(route => route.Id == id);
            Assert.Equal((ApprovalStatus.Draft, false), (reopened.Approval, reopened.IsActive));

            Assert.Empty(await office.DeleteAsync(id));
            Assert.False(await db.Routes.AnyAsync(route => route.Id == id));
            Assert.False(await db.RouteStops.AnyAsync(stop => stop.RouteId == id));
            Assert.Null((await maps.GetDriverSetupAsync()).RouteId);
            routeId = null;
        }
        finally
        {
            // Office notices name the route; remove them so real administrators never see test routes.
            await db.Notifications.Where(notice => notice.Body.Contains(token)).ExecuteDeleteAsync();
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

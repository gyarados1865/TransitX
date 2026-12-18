using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;

namespace TransitX.Services;

/// <summary>
/// Route maps: stops placed on the map, the road plan and timetable worked out from them, and each student's private home pin
/// with the nearest stop it assigns. Each driver plans one route of their own, from their home through the stops to campus,
/// and submits it to the transport office. Administrators view every route but never edit one.
/// </summary>
public sealed class RouteMapService(
    PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts, IRouteDirections directions,
    IOptions<CampusOptions> campusOptions, IOptions<RoutingOptions> routingOptions)
{
    public const int MaxStops = 25;

    private CampusOptions Campus => campusOptions.Value;
    private GeoPoint CampusPoint => new(Campus.Latitude, Campus.Longitude);
    public int DwellSeconds => routingOptions.Value.DwellSeconds;

    public async Task<RouteMapData?> GetAsync(int routeId)
    {
        var (userId, role) = await access.RequireAnyRoleAsync(PortalRoles.Admin, PortalRoles.Driver, PortalRoles.Student);
        await using var db = await contexts.CreateDbContextAsync();
        var owns = role == PortalRoles.Driver && await DrivesAsync(db, userId, routeId);
        if (role != PortalRoles.Admin && !owns && !(role == PortalRoles.Student &&
            await db.Students.AnyAsync(student => student.UserId == userId && student.RouteId == routeId)))
        {
            return null;
        }

        return await ReadAsync(db, routeId, owns ? MapViewer.Owner : role == PortalRoles.Admin ? MapViewer.Office : MapViewer.Rider);
    }

    /// <summary>The signed-in driver's own route, or null before they create one.</summary>
    public async Task<RouteMapData?> GetDriverRouteAsync()
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        var routeId = await db.Drivers.Where(driver => driver.UserId == userId && driver.IsActive)
            .Select(driver => driver.RouteId).SingleOrDefaultAsync();
        return routeId is int id ? await ReadAsync(db, id, MapViewer.Owner) : null;
    }

    /// <summary>The signed-in driver's home pin and bus, shown before and beside their route.</summary>
    public async Task<DriverSetup> GetDriverSetupAsync()
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        return await db.Drivers.AsNoTracking().Where(driver => driver.UserId == userId)
            .Select(driver => new DriverSetup(driver.RouteId,
                driver.HomeLatitude == null ? null : new MapPoint(driver.HomeLatitude.Value, driver.HomeLongitude!.Value),
                driver.Bus == null ? null : driver.Bus.RegistrationNumber, driver.Bus == null ? null : driver.Bus.Status))
            .SingleOrDefaultAsync() ?? throw new UnauthorizedAccessException();
    }

    /// <summary>Starts the signed-in driver's route as a draft they can plan before submitting it.</summary>
    public async Task<IReadOnlyList<string>> CreateDriverRouteAsync(DriverRouteInput input)
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Driver);
        var errors = InputValidation.GetErrors(input);
        if (errors.Count > 0) return errors;
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var driver = await db.Drivers.SingleOrDefaultAsync(record => record.UserId == userId && record.IsActive)
            ?? throw new UnauthorizedAccessException();
        await TransportLocks.DriverAsync(db, driver.Id);
        await db.Entry(driver).ReloadAsync();
        if (driver.RouteId is not null) return ["You already have a route. Plan it on this page."];

        var route = new TransportRoute
        {
            RouteName = input.Name.Trim(), StartPoint = input.StartArea.Trim(), EndPoint = Campus.Name,
            Description = Clean(input.Description), Approval = ApprovalStatus.Draft, IsActive = false
        };
        db.Routes.Add(route);
        await db.SaveChangesAsync();
        driver.RouteId = route.Id;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    /// <summary>Renames the driver's route or changes its description while it can be edited.</summary>
    public Task<IReadOnlyList<string>> UpdateDriverRouteAsync(int routeId, DriverRouteInput input) => EditAsync(routeId, async db =>
    {
        var errors = InputValidation.GetErrors(input);
        if (errors.Count > 0) return errors;
        var route = await db.Routes.SingleAsync(record => record.Id == routeId);
        route.RouteName = input.Name.Trim();
        route.StartPoint = input.StartArea.Trim();
        route.Description = Clean(input.Description);
        return [];
    });

    /// <summary>
    /// Saves the signed-in driver's home, where their morning run starts and their evening run ends. When they have a route
    /// it must be open for editing, because moving the start changes the route the office approves.
    /// </summary>
    public async Task<IReadOnlyList<string>> SetDriverHomeAsync(double latitude, double longitude)
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Driver);
        var errors = ValidatePoint(latitude, longitude);
        if (errors.Count > 0) return errors;
        await using var db = await contexts.CreateDbContextAsync();
        var routeId = await db.Drivers.Where(driver => driver.UserId == userId && driver.IsActive)
            .Select(driver => driver.RouteId).SingleOrDefaultAsync();
        if (routeId is int id) return await EditAsync(id, edit => SaveHomeAsync(edit));

        await SaveHomeAsync(db);
        await db.SaveChangesAsync();
        return [];

        async Task<IReadOnlyList<string>> SaveHomeAsync(ApplicationDbContext target)
        {
            var driver = await target.Drivers.SingleAsync(record => record.UserId == userId);
            driver.HomeLatitude = Round(latitude);
            driver.HomeLongitude = Round(longitude);
            return [];
        }
    }

    /// <summary>Sends the driver's planned route to the transport office for approval.</summary>
    public Task<IReadOnlyList<string>> SubmitRouteAsync(int routeId) => EditAsync(routeId, async db =>
    {
        var route = await db.Routes.SingleAsync(record => record.Id == routeId);
        var stops = await db.RouteStops.Where(stop => stop.RouteId == routeId).Select(stop => new { stop.Latitude }).ToListAsync();
        var driver = await db.Drivers.Where(record => record.RouteId == routeId)
            .Select(record => new { record.HomeLatitude, record.User.FullName }).SingleAsync();
        if (driver.HomeLatitude is null) return ["Set your home on the map first. Your morning run starts there."];
        if (stops.Count == 0) return ["Add at least one stop before submitting the route."];
        if (stops.Any(stop => stop.Latitude is null)) return ["Place every stop on the map before submitting the route."];

        route.Approval = ApprovalStatus.Pending;
        route.SubmittedAt = DateTimeOffset.UtcNow;
        route.ReviewNote = null;
        route.ReviewedAt = null;
        await NotificationService.QueueForRoleAsync(db, PortalRoles.Admin, NotificationKinds.Route, "Route waiting for approval",
            $"{driver.FullName} submitted {route.RouteName} with {stops.Count} {(stops.Count == 1 ? "stop" : "stops")}.", "/admin/routes");
        return [];
    }, submitting: true);

    /// <summary>
    /// Opens the driver's route for changes again: a waiting route is withdrawn, and an approved one leaves service until the
    /// office approves the changes. An approved route with upcoming trips stays as it is.
    /// </summary>
    public async Task<IReadOnlyList<string>> ReopenRouteAsync(int routeId)
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.RouteAsync(db, routeId);
        if (!await DrivesAsync(db, userId, routeId)) throw new UnauthorizedAccessException();
        var route = await db.Routes.SingleAsync(record => record.Id == routeId);
        if (route.Approval is ApprovalStatus.Draft or ApprovalStatus.Rejected) return [];
        if (route.Approval == ApprovalStatus.Approved && await db.Trips.AnyAsync(trip => trip.RouteId == routeId &&
            trip.Approval != ApprovalStatus.Rejected && (trip.Status == TripStatus.Scheduled || trip.Status == TripStatus.InProgress)))
        {
            return ["Your route has upcoming trips. Cancel or finish them before changing the route."];
        }

        var wasApproved = route.Approval == ApprovalStatus.Approved;
        route.Approval = ApprovalStatus.Draft;
        route.IsActive = false;
        route.SubmittedAt = null;
        if (wasApproved)
        {
            await NotificationService.QueueForRoleAsync(db, PortalRoles.Admin, NotificationKinds.Route, "Route taken out of service",
                $"{route.RouteName} is being changed by its driver and will need approval again.", "/admin/routes");
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    public Task<IReadOnlyList<string>> AddStopAsync(int routeId, StopDraft draft) => EditAsync(routeId, async db =>
    {
        var errors = Validate(draft, requirePoint: true);
        if (errors.Count > 0) return errors;
        var orders = await db.RouteStops.Where(stop => stop.RouteId == routeId).Select(stop => stop.StopOrder).ToListAsync();
        if (orders.Count >= MaxStops) return [$"A route can have at most {MaxStops} stops."];
        db.RouteStops.Add(new RouteStop
        {
            RouteId = routeId,
            StopName = draft.Name.Trim(),
            LocationDescription = Clean(draft.Location),
            StopOrder = orders.Count == 0 ? 1 : orders.Max() + 1,
            Latitude = Round(draft.Latitude),
            Longitude = Round(draft.Longitude)
        });
        return [];
    });

    public Task<IReadOnlyList<string>> UpdateStopAsync(int routeId, StopDraft draft) => EditAsync(routeId, async db =>
    {
        var errors = Validate(draft, requirePoint: false);
        if (errors.Count > 0) return errors;
        var stop = await db.RouteStops.SingleOrDefaultAsync(record => record.RouteId == routeId && record.Id == draft.Id);
        if (stop is null) return ["The stop was not found on this route."];
        stop.StopName = draft.Name.Trim();
        stop.LocationDescription = Clean(draft.Location);
        if (draft.Latitude is not null)
        {
            stop.Latitude = Round(draft.Latitude);
            stop.Longitude = Round(draft.Longitude);
        }

        return [];
    });

    public Task<IReadOnlyList<string>> MoveStopPointAsync(int routeId, int stopId, double latitude, double longitude) =>
        EditAsync(routeId, async db =>
        {
            var errors = ValidatePoint(latitude, longitude);
            if (errors.Count > 0) return errors;
            var stop = await db.RouteStops.SingleOrDefaultAsync(record => record.RouteId == routeId && record.Id == stopId);
            if (stop is null) return ["The stop was not found on this route."];
            stop.Latitude = Round(latitude);
            stop.Longitude = Round(longitude);
            return [];
        });

    public Task<IReadOnlyList<string>> MoveStopAsync(int routeId, int stopId, bool earlier) => EditAsync(routeId, async db =>
    {
        var stops = await db.RouteStops.Where(stop => stop.RouteId == routeId).OrderBy(stop => stop.StopOrder).ToListAsync();
        var index = stops.FindIndex(stop => stop.Id == stopId);
        if (index < 0) return ["The stop was not found on this route."];
        var otherIndex = earlier ? index - 1 : index + 1;
        if (otherIndex < 0 || otherIndex >= stops.Count) return [earlier ? "The stop is already first." : "The stop is already last."];

        // Positions are unique within a route, so swap through a free position.
        var stop = stops[index];
        var neighbor = stops[otherIndex];
        var used = stops.Select(item => item.StopOrder).ToHashSet();
        var spare = Enumerable.Range(1, stops.Count + 1).First(position => !used.Contains(position));
        var (position, neighborPosition) = (stop.StopOrder, neighbor.StopOrder);
        stop.StopOrder = spare;
        await db.SaveChangesAsync();
        neighbor.StopOrder = position;
        await db.SaveChangesAsync();
        stop.StopOrder = neighborPosition;
        return [];
    });

    /// <summary>
    /// Puts the driver's stops in the shortest order from their home to campus, then plans the road route again through
    /// that order.
    /// </summary>
    public Task<IReadOnlyList<string>> ArrangeStopsAsync(int routeId) => EditAsync(routeId, async db =>
    {
        if (await HomeAsync(db, routeId) is not { } home) return ["Set your home first. The best order starts from it."];
        var stops = await db.RouteStops.Where(stop => stop.RouteId == routeId).OrderBy(stop => stop.StopOrder).ToListAsync();
        if (stops.Count < 2) return ["Add at least two stops to arrange them."];
        if (stops.Any(stop => stop.Latitude is null || stop.Longitude is null)) return ["Place every stop on the map first."];

        var order = StopOrdering.Shortest(home, [.. stops.Select(stop => new GeoPoint(stop.Latitude!.Value, stop.Longitude!.Value))], CampusPoint);
        // Positions are unique within a route, so move every stop out of the way before numbering them again.
        var offset = stops.Max(stop => stop.StopOrder);
        foreach (var stop in stops) stop.StopOrder += offset;
        await db.SaveChangesAsync();
        for (var position = 0; position < order.Length; position++) stops[order[position]].StopOrder = position + 1;
        return [];
    });

    public Task<IReadOnlyList<string>> DeleteStopAsync(int routeId, int stopId) => EditAsync(routeId, async db =>
    {
        var deleted = await db.RouteStops.Where(stop => stop.RouteId == routeId && stop.Id == stopId).ExecuteDeleteAsync();
        return deleted == 0 ? ["The stop was not found on this route."] : [];
    });

    /// <summary>Plans the route again, for example after the road service was unavailable.</summary>
    public Task<IReadOnlyList<string>> RecalculateAsync(int routeId) => EditAsync(routeId, _ => Task.FromResult<IReadOnlyList<string>>([]));

    /// <summary>The OSRM server a browser may ask when this server cannot reach it, or null when road routing is off.</summary>
    public string? RoadServiceUrl => string.IsNullOrWhiteSpace(routingOptions.Value.OsrmUrl) ? null : routingOptions.Value.OsrmUrl.TrimEnd('/');

    /// <summary>
    /// The points a road plan for this map must follow: the driver's home, every stop in order, then campus. Null until all
    /// are placed, and for viewers who are not shown the driver's home.
    /// </summary>
    public static IReadOnlyList<GeoPoint>? RoadPoints(RouteMapData map) =>
        map.Stops.Count == 0 || map.Stops.Any(stop => !stop.IsPlaced) || (map.HasStart && map.Start is null) ? null
            : [.. map.Start is { } start ? [new GeoPoint(start.Latitude, start.Longitude)] : Array.Empty<GeoPoint>(),
                .. map.Stops.Select(stop => new GeoPoint(stop.Latitude!.Value, stop.Longitude!.Value)),
                new(map.Campus.Latitude, map.Campus.Longitude)];

    /// <summary>
    /// Saves a road plan that the editor's browser fetched from OSRM after this server could not. The response is checked
    /// before use, and it is accepted only while the route's stops are still the points it was planned for.
    /// </summary>
    public async Task<IReadOnlyList<string>> UseBrowserRoadPlanAsync(int routeId, IReadOnlyList<GeoPoint> points, string response)
    {
        const string unusable = "The road route could not be used, so times stay estimated from distance.";
        RoutePlan plan;
        try
        {
            if (response.Length > 32_000) return [unusable];
            using var json = JsonDocument.Parse(response, new JsonDocumentOptions { MaxDepth = 8 });
            plan = Osrm.Parse(json.RootElement, points.Count, routingOptions.Value.BusTimeFactor);
        }
        catch (Exception exception) when (Osrm.IsBadResponse(exception))
        {
            return [unusable];
        }

        if (!Osrm.IsPlausible(points, plan, CampusPoint, Campus.ServiceRadiusKm)) return [unusable];
        return await EditAsync(routeId, async db =>
        {
            var current = await PlanPointsAsync(db, routeId) ?? [];
            return current.SequenceEqual(points) ? [] : (IReadOnlyList<string>)["The stops changed while the road route was loading. Try again."];
        }, plan);
    }

    public async Task<StudentRouteData?> GetStudentAsync()
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Student);
        await using var db = await contexts.CreateDbContextAsync();
        var student = await db.Students.AsNoTracking().Where(record => record.UserId == userId)
            .Select(record => new { record.RouteId, record.HomeLatitude, record.HomeLongitude, record.StopId }).SingleOrDefaultAsync();
        if (student is null) return null;
        var map = await ReadAsync(db, student.RouteId, MapViewer.Rider);
        if (map is null) return null;

        var home = student.HomeLatitude is double latitude ? new MapPoint(latitude, student.HomeLongitude!.Value) : null;
        var stop = map.Stops.FirstOrDefault(record => record.Id == student.StopId);
        int? walk = home is not null && stop is { Latitude: double stopLatitude, Longitude: double stopLongitude }
            ? (int)Math.Round(Geo.DistanceMeters(new(home.Latitude, home.Longitude), new(stopLatitude, stopLongitude)))
            : null;
        return new(map, home, stop, walk);
    }

    public async Task<HomeResult> SetHomeAsync(double latitude, double longitude)
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Student);
        var errors = ValidatePoint(latitude, longitude);
        if (errors.Count > 0) return new(errors, null);

        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var student = await db.Students.SingleOrDefaultAsync(record => record.UserId == userId) ?? throw new UnauthorizedAccessException();
        student.HomeLatitude = Round(latitude);
        student.HomeLongitude = Round(longitude);
        var home = new GeoPoint(student.HomeLatitude.Value, student.HomeLongitude.Value);
        var nearest = Nearest(await LocatedStopsAsync(db), home);
        if (nearest is not null)
        {
            var walk = Walk(Geo.DistanceMeters(home, nearest.Point));
            if (nearest.Id != student.StopId)
            {
                await NotificationService.QueueAsync(db, [userId], NotificationKinds.Route, "Stop assigned",
                    $"{nearest.Name} on {nearest.Route} is your nearest stop, about {walk} from home.", "/student/route");
            }

            student.StopId = nearest.Id;
            student.RouteId = nearest.RouteId;
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return nearest is null
            ? new([], "Your home was saved. No stops are on the map yet, so your stop will be assigned when the transport team adds them.")
            : new([], $"Your home was saved. Your nearest stop is {nearest.Name} on {nearest.Route}.");
    }

    public async Task ClearHomeAsync()
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Student);
        await using var db = await contexts.CreateDbContextAsync();
        await db.Students.Where(record => record.UserId == userId).ExecuteUpdateAsync(update => update
            .SetProperty(record => record.HomeLatitude, (double?)null)
            .SetProperty(record => record.HomeLongitude, (double?)null)
            .SetProperty(record => record.StopId, (int?)null));
    }

    /// <summary>The nearest placed stop on the given route, used when an administrator moves a student to another route.</summary>
    internal static async Task<int?> NearestStopOnRouteAsync(ApplicationDbContext db, int routeId, double? latitude, double? longitude)
    {
        if (latitude is not double lat || longitude is not double lng) return null;
        var stops = await db.RouteStops.Where(stop => stop.RouteId == routeId && stop.Latitude != null)
            .Select(stop => new { stop.Id, Latitude = stop.Latitude!.Value, Longitude = stop.Longitude!.Value }).ToListAsync();
        return stops.OrderBy(stop => Geo.DistanceMeters(new(lat, lng), new(stop.Latitude, stop.Longitude)))
            .Select(stop => (int?)stop.Id).FirstOrDefault();
    }

    /// <summary>A walking distance to the nearest 10 m, or to 0.1 km from 1 km up.</summary>
    public static string Walk(double meters)
    {
        var rounded = Math.Max(10, Math.Round(meters / 10) * 10);
        return rounded < 1000 ? $"{rounded:0} m" : $"{meters / 1000:0.0} km";
    }

    /// <summary>Changes the signed-in driver's own route while it is a draft or was not approved, then plans it again.</summary>
    private async Task<IReadOnlyList<string>> EditAsync(int routeId, Func<ApplicationDbContext, Task<IReadOnlyList<string>>> change,
        RoutePlan? plan = null, bool submitting = false)
    {
        var userId = await access.RequireRoleAsync(PortalRoles.Driver);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.RouteAsync(db, routeId);
        if (!await DrivesAsync(db, userId, routeId)) throw new UnauthorizedAccessException();
        var approval = await db.Routes.Where(route => route.Id == routeId).Select(route => (ApprovalStatus?)route.Approval).SingleOrDefaultAsync();
        if (approval is null) return ["The route was not found."];
        if (approval == ApprovalStatus.Pending)
        {
            return [submitting ? "Your route is already waiting for approval." : "Your route is waiting for approval. Withdraw it to make changes."];
        }

        if (approval == ApprovalStatus.Approved)
        {
            return [submitting ? "Your route is already approved." : "Your route is approved and in service. Choose Edit route to change it; the office then approves it again."];
        }

        var errors = await change(db);
        if (errors.Count > 0) return errors;
        await db.SaveChangesAsync();
        await RefreshAsync(db, routeId, plan);
        await transaction.CommitAsync();
        return [];
    }

    /// <summary>
    /// The points the morning run passes in order: the driver's home when it is set, every stop, then campus. Null while a
    /// stop is not on the map or there are no stops.
    /// </summary>
    private async Task<GeoPoint[]?> PlanPointsAsync(ApplicationDbContext db, int routeId)
    {
        var stops = await db.RouteStops.AsNoTracking().Where(stop => stop.RouteId == routeId).OrderBy(stop => stop.StopOrder)
            .Select(stop => new { stop.Latitude, stop.Longitude }).ToListAsync();
        if (stops.Count == 0 || stops.Any(stop => stop.Latitude is null || stop.Longitude is null)) return null;
        var home = await HomeAsync(db, routeId);
        return [.. home is { } start ? [start] : Array.Empty<GeoPoint>(),
            .. stops.Select(stop => new GeoPoint(stop.Latitude!.Value, stop.Longitude!.Value)), CampusPoint];
    }

    private static async Task<GeoPoint?> HomeAsync(ApplicationDbContext db, int routeId)
    {
        var home = await db.Drivers.AsNoTracking().Where(driver => driver.RouteId == routeId && driver.HomeLatitude != null)
            .Select(driver => new { Latitude = driver.HomeLatitude!.Value, Longitude = driver.HomeLongitude!.Value }).FirstOrDefaultAsync();
        return home is null ? null : new GeoPoint(home.Latitude, home.Longitude);
    }

    /// <summary>
    /// The route's leg times while they still match its stops and its driver's home: one leg per stop, plus one from the
    /// home when it is set. Null when the route needs planning again.
    /// </summary>
    internal static async Task<int[]?> CurrentLegsAsync(ApplicationDbContext db, int routeId)
    {
        var legs = await db.Routes.Where(route => route.Id == routeId).Select(route => route.LegSeconds).SingleOrDefaultAsync();
        var stopCount = await db.RouteStops.CountAsync(stop => stop.RouteId == routeId);
        var hasStart = await HomeAsync(db, routeId) is not null;
        return legs is { Length: > 0 } && stopCount > 0 && legs.Length == stopCount + (hasStart ? 1 : 0) ? legs : null;
    }

    /// <summary>
    /// Plans the morning run from the driver's home through every placed stop to campus, or uses a checked plan the caller
    /// supplies, then updates schedule arrivals. Students are reassigned only while the route is in service.
    /// </summary>
    private async Task RefreshAsync(ApplicationDbContext db, int routeId, RoutePlan? supplied = null)
    {
        var route = await db.Routes.SingleAsync(record => record.Id == routeId);
        var points = await PlanPointsAsync(db, routeId);
        if (points is null)
        {
            route.PathJson = null;
            route.LegSeconds = null;
            route.LegMeters = null;
            route.TimingSource = null;
            route.TimingUpdatedAt = null;
        }
        else
        {
            var plan = supplied ?? await directions.PlanAsync(points);
            route.PathJson = JsonSerializer.Serialize(plan.Path);
            route.LegSeconds = [.. plan.LegSeconds];
            route.LegMeters = [.. plan.LegMeters];
            route.TimingSource = plan.Source;
            route.TimingUpdatedAt = DateTimeOffset.UtcNow;
            foreach (var schedule in await db.Schedules.Where(schedule => schedule.RouteId == routeId).ToListAsync())
            {
                var arrival = RouteTimetable.Build(schedule.DepartureTime, schedule.Direction, route.LegSeconds, DwellSeconds).Arrival;
                if (arrival != schedule.DepartureTime) schedule.ExpectedArrivalTime = arrival;
            }
        }

        await db.SaveChangesAsync();
        if (route.IsActive) await ReassignStudentsAsync(db, routeId);
    }

    /// <summary>
    /// Gives each student on the route with a home pin the nearest placed stop on a route in service. Students on other
    /// routes keep their assignment until they move their own pin, so changing one route never pulls riders off another.
    /// </summary>
    internal static async Task ReassignStudentsAsync(ApplicationDbContext db, int routeId)
    {
        var candidates = await LocatedStopsAsync(db);
        // A consistent order keeps concurrent route edits from locking student rows in opposite orders.
        var students = await db.Students.Where(student => student.RouteId == routeId && student.HomeLatitude != null && student.User.IsActive)
            .OrderBy(student => student.Id).ToListAsync();
        foreach (var student in students)
        {
            var home = new GeoPoint(student.HomeLatitude!.Value, student.HomeLongitude!.Value);
            var nearest = Nearest(candidates, home);
            if (nearest is null || nearest.Id == student.StopId) continue;
            student.StopId = nearest.Id;
            student.RouteId = nearest.RouteId;
            await NotificationService.QueueAsync(db, [student.UserId], NotificationKinds.Route, "Your stop changed",
                $"Your nearest stop is now {nearest.Name} on {nearest.Route}, about {Walk(Geo.DistanceMeters(home, nearest.Point))} from home.",
                "/student/route");
        }

        await db.SaveChangesAsync();
    }

    private static Task<List<StopCandidate>> LocatedStopsAsync(ApplicationDbContext db) =>
        db.RouteStops.AsNoTracking().Where(stop => stop.Latitude != null && stop.Longitude != null && stop.Route.IsActive)
            .OrderBy(stop => stop.Id)
            .Select(stop => new StopCandidate(stop.Id, stop.RouteId, stop.StopName, stop.Route.RouteName,
                new GeoPoint(stop.Latitude!.Value, stop.Longitude!.Value)))
            .ToListAsync();

    private static StopCandidate? Nearest(IEnumerable<StopCandidate> stops, GeoPoint home) =>
        stops.MinBy(stop => Geo.DistanceMeters(home, stop.Point));

    private async Task<RouteMapData?> ReadAsync(ApplicationDbContext db, int routeId, MapViewer viewer)
    {
        var route = await db.Routes.AsNoTracking().Where(record => record.Id == routeId)
            .Select(record => new
            {
                record.Id, record.RouteName, record.IsActive, record.PathJson, record.LegSeconds, record.LegMeters,
                record.TimingSource, record.TimingUpdatedAt, record.Approval, record.ReviewNote, record.StartPoint, record.Description
            }).SingleOrDefaultAsync();
        if (route is null) return null;
        var driver = await db.Drivers.AsNoTracking().Where(record => record.RouteId == routeId)
            .Select(record => new { record.User.FullName, record.HomeLatitude, record.HomeLongitude }).FirstOrDefaultAsync();
        var hasStart = driver?.HomeLatitude is not null;
        // Riders see the road line but not a pin on the driver's home.
        var start = hasStart && viewer != MapViewer.Rider ? new MapPoint(driver!.HomeLatitude!.Value, driver.HomeLongitude!.Value) : null;
        var stops = await db.RouteStops.AsNoTracking().Where(stop => stop.RouteId == routeId).OrderBy(stop => stop.StopOrder)
            .Select(stop => new { stop.Id, stop.StopName, stop.LocationDescription, stop.Latitude, stop.Longitude }).ToListAsync();
        var schedules = await db.Schedules.AsNoTracking().Where(schedule => schedule.RouteId == routeId && schedule.IsActive)
            .OrderBy(schedule => schedule.Direction).ThenBy(schedule => schedule.DepartureTime)
            .Select(schedule => new { schedule.Id, schedule.Direction, schedule.OperatingDays, schedule.DepartureTime, schedule.ExpectedArrivalTime })
            .ToListAsync();

        // Cached timing only counts while it still matches the stops and the driver's home.
        var legs = route.LegSeconds is { } seconds && stops.Count > 0 && seconds.Length == stops.Count + (hasStart ? 1 : 0) ? seconds : null;
        var timetables = schedules.Select(schedule =>
        {
            if (legs is null)
            {
                return new RouteSchedule(schedule.Id, schedule.Direction, schedule.OperatingDays, schedule.DepartureTime,
                    schedule.ExpectedArrivalTime, []);
            }

            var times = RouteTimetable.Build(schedule.DepartureTime, schedule.Direction, legs, DwellSeconds);
            // With a home start, the first time is the driver's home; riders only need the stops.
            var stopTimes = hasStart ? times.Stops.Skip(1).ToArray() : times.Stops;
            return new RouteSchedule(schedule.Id, schedule.Direction, schedule.OperatingDays, schedule.DepartureTime, times.Arrival, stopTimes);
        }).ToList();
        var morning = timetables.FirstOrDefault(schedule => schedule.Direction == TripDirection.ToCampus && schedule.StopTimes.Count > 0);
        var mapStops = stops.Select((stop, index) => new MapStop(stop.Id, index + 1, stop.StopName, stop.LocationDescription,
            stop.Latitude, stop.Longitude, morning?.StopTimes[index])).ToList();
        var canEdit = viewer == MapViewer.Owner && (route.Approval is ApprovalStatus.Draft or ApprovalStatus.Rejected);
        return new(route.Id, route.RouteName, route.IsActive, Campus.Name, new(Campus.Latitude, Campus.Longitude), mapStops,
            legs is null ? null : route.PathJson, legs, legs is null ? null : route.LegMeters, legs is null ? null : route.TimingSource,
            route.TimingUpdatedAt, timetables, canEdit, DwellSeconds)
        {
            Approval = route.Approval, ReviewNote = route.ReviewNote, HasStart = hasStart, Start = start, Viewer = viewer,
            DriverName = driver?.FullName, StartArea = route.StartPoint, Description = route.Description
        };
    }

    private static Task<bool> DrivesAsync(ApplicationDbContext db, string userId, int routeId) =>
        db.Drivers.AnyAsync(driver => driver.UserId == userId && driver.IsActive && driver.RouteId == routeId);

    private IReadOnlyList<string> Validate(StopDraft draft, bool requirePoint)
    {
        var errors = InputValidation.GetErrors(draft);
        if (errors.Count > 0) return errors;
        if (draft.Latitude is null != draft.Longitude is null) return ["Place the stop on the map."];
        if (draft.Latitude is not double latitude) return requirePoint ? ["Place the stop on the map."] : [];
        return ValidatePoint(latitude, draft.Longitude!.Value);
    }

    private IReadOnlyList<string> ValidatePoint(double latitude, double longitude) => CheckPoint(Campus, latitude, longitude);

    /// <summary>A map point must be a real position within the service radius around campus.</summary>
    public static IReadOnlyList<string> CheckPoint(CampusOptions campus, double latitude, double longitude)
    {
        if (!Geo.IsValid(latitude, longitude)) return ["Choose a point on the map."];
        return Geo.DistanceMeters(new(latitude, longitude), new(campus.Latitude, campus.Longitude)) > campus.ServiceRadiusKm * 1000
            ? [$"Choose a point within {campus.ServiceRadiusKm:0} km of {campus.Name}."]
            : [];
    }

    /// <summary>The placed stop nearest a home on any route in service, or null when no such route has a placed stop.</summary>
    internal static async Task<StopMatch?> NearestServedStopAsync(ApplicationDbContext db, double latitude, double longitude)
    {
        var stops = await db.RouteStops.AsNoTracking().Where(stop => stop.Route.IsActive && stop.Latitude != null && stop.Longitude != null)
            .Select(stop => new { stop.Id, stop.StopName, stop.RouteId, stop.Route.RouteName, Latitude = stop.Latitude!.Value, Longitude = stop.Longitude!.Value })
            .ToListAsync();
        var home = new GeoPoint(latitude, longitude);
        return stops.Select(stop => new StopMatch(stop.Id, stop.StopName, stop.RouteId, stop.RouteName,
                Geo.DistanceMeters(home, new(stop.Latitude, stop.Longitude))))
            .OrderBy(match => match.Meters).ThenBy(match => match.StopId).FirstOrDefault();
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    private static double? Round(double? value) => value is double number ? Math.Round(number, 6) : null;
    private static double Round(double value) => Math.Round(value, 6);

    private sealed record StopCandidate(int Id, int RouteId, string Name, string Route, GeoPoint Point);
}

/// <summary>The stop that serves a home: the nearest placed stop on a route in service, and how far it is.</summary>
public sealed record StopMatch(int StopId, string Stop, int RouteId, string Route, double Meters)
{
    public string Walk => RouteMapService.Walk(Meters);
}

public sealed class StopDraft
{
    public int Id { get; init; }
    [Required(ErrorMessage = "Enter a stop name."), StringLength(120)] public string Name { get; set; } = "";
    [StringLength(250)] public string? Location { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
}

public sealed record MapPoint(double Latitude, double Longitude);

/// <summary>A stop in route order; Time is the arrival on the first morning run when the route is planned.</summary>
public sealed record MapStop(int Id, int Position, string Name, string? Location, double? Latitude, double? Longitude, TimeOnly? Time)
{
    public bool IsPlaced => Latitude is not null && Longitude is not null;
}

/// <summary>An active schedule; StopTimes follow route order and are empty until every stop is on the map.</summary>
public sealed record RouteSchedule(int Id, TripDirection Direction, OperatingDays Days, TimeOnly Departure, TimeOnly Arrival,
    IReadOnlyList<TimeOnly> StopTimes);

public sealed record RouteMapData(int RouteId, string Name, bool IsActive, string CampusName, MapPoint Campus,
    IReadOnlyList<MapStop> Stops, string? PathJson, IReadOnlyList<int>? LegSeconds, IReadOnlyList<int>? LegMeters, string? TimingSource,
    DateTimeOffset? TimingUpdatedAt, IReadOnlyList<RouteSchedule> Schedules, bool CanEdit, int DwellSeconds)
{
    public ApprovalStatus Approval { get; init; } = ApprovalStatus.Approved;
    public string? ReviewNote { get; init; }

    /// <summary>Whether the morning run starts at the driver's home; Start is that home, for its driver and the office only.</summary>
    public bool HasStart { get; init; }
    public MapPoint? Start { get; init; }
    public MapViewer Viewer { get; init; } = MapViewer.Rider;
    public string? DriverName { get; init; }
    public string? StartArea { get; init; }
    public string? Description { get; init; }

    public bool IsPlanned => LegSeconds is not null;
    public double TotalKilometres => (LegMeters?.Sum() ?? 0) / 1000.0;

    /// <summary>Minutes from the start of the run to campus, including stops along the way.</summary>
    public int TotalMinutes => LegSeconds is null ? 0
        : (int)Math.Round((LegSeconds.Sum() + DwellSeconds * Math.Max(0, LegSeconds.Count - 1)) / 60.0);
}

public sealed record StudentRouteData(RouteMapData Map, MapPoint? Home, MapStop? Stop, int? WalkMeters);

/// <summary>Who is looking at a route map: its driver, the transport office, or a student who rides it.</summary>
public enum MapViewer
{
    Owner,
    Office,
    Rider
}

public sealed record DriverSetup(int? RouteId, MapPoint? Home, string? Bus, BusStatus? BusStatus);

public sealed class DriverRouteInput
{
    [Required(ErrorMessage = "Enter a route name."), StringLength(100)] public string Name { get; set; } = "";
    [Required(ErrorMessage = "Enter the area your route starts from."), StringLength(120)] public string StartArea { get; set; } = "";
    [StringLength(400)] public string? Description { get; set; }
}
public sealed record HomeResult(IReadOnlyList<string> Errors, string? Notice);

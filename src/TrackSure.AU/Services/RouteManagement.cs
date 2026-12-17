using Microsoft.EntityFrameworkCore;
using TrackSure.AU.Authorization;
using TrackSure.AU.Data;
using TrackSure.AU.Models;
using TrackSure.AU.ViewModels;

namespace TrackSure.AU.Services;

public sealed class RouteManagement(PortalAccess access, IDbContextFactory<ApplicationDbContext> contexts)
{
    public async Task<TablePage<RouteRow>> ListAsync(string? search, int page)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        var routes = db.Routes.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = TableQueries.ContainsPattern(search);
            routes = routes.Where(route => EF.Functions.ILike(route.RouteName, pattern) ||
                EF.Functions.ILike(route.StartPoint, pattern) || EF.Functions.ILike(route.EndPoint, pattern));
        }

        return await routes.OrderBy(route => route.RouteName).ThenBy(route => route.Id)
            .Select(route => new RouteRow(route.Id, route.RouteName, route.StartPoint, route.EndPoint,
                route.Description, route.IsActive, route.Stops.Count)).GetPageAsync(page);
    }

    public async Task<IReadOnlyList<StopInput>> GetStopsAsync(int routeId)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        return await db.RouteStops.Where(stop => stop.RouteId == routeId).OrderBy(stop => stop.StopOrder)
            .Select(stop => new StopInput { Id = stop.Id, Name = stop.StopName, Location = stop.LocationDescription, Order = stop.StopOrder })
            .ToListAsync();
    }

    public async Task<IReadOnlyList<string>> SaveAsync(RouteInput input)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        var errors = InputValidation.GetErrors(input);
        if (errors.Count > 0) return errors;

        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        TransportRoute? route;
        if (input.Id == 0)
        {
            route = new TransportRoute { RouteName = input.Name.Trim(), StartPoint = input.Start.Trim(), EndPoint = input.End.Trim() };
            db.Routes.Add(route);
        }
        else
        {
            await TransportLocks.RouteAsync(db, input.Id);
            route = await db.Routes.FindAsync(input.Id);
            if (route is null) return ["The route was not found."];
            if (route.IsActive && !input.IsActive && await db.Trips.AnyAsync(trip => trip.RouteId == route.Id &&
                (trip.Status == TripStatus.Scheduled || trip.Status == TripStatus.InProgress)))
            {
                return ["Resolve the scheduled and ongoing trips before deactivating this route."];
            }
        }

        route.RouteName = input.Name.Trim();
        route.StartPoint = input.Start.Trim();
        route.EndPoint = input.End.Trim();
        route.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        route.IsActive = input.IsActive;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    public async Task<IReadOnlyList<string>> SaveStopAsync(int routeId, StopInput input)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        var errors = InputValidation.GetErrors(input);
        if (errors.Count > 0) return errors;

        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.RouteAsync(db, routeId);
        if (!await db.Routes.AnyAsync(route => route.Id == routeId)) return ["The route was not found."];
        if (await db.RouteStops.AnyAsync(stop => stop.RouteId == routeId && stop.Id != input.Id && stop.StopOrder == input.Order))
        {
            return ["Another stop already uses that position on this route."];
        }

        RouteStop? stop;
        if (input.Id == 0)
        {
            stop = new RouteStop { RouteId = routeId, StopName = input.Name.Trim() };
            db.RouteStops.Add(stop);
        }
        else
        {
            stop = await db.RouteStops.SingleOrDefaultAsync(record => record.RouteId == routeId && record.Id == input.Id);
            if (stop is null) return ["The stop was not found on this route."];
        }

        stop.StopName = input.Name.Trim();
        stop.LocationDescription = string.IsNullOrWhiteSpace(input.Location) ? null : input.Location.Trim();
        stop.StopOrder = input.Order;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    public async Task<IReadOnlyList<string>> MoveStopAsync(int routeId, int stopId, bool earlier)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.RouteAsync(db, routeId);
        var stops = await db.RouteStops.Where(stop => stop.RouteId == routeId).OrderBy(stop => stop.StopOrder).ToListAsync();
        var index = stops.FindIndex(stop => stop.Id == stopId);
        if (index < 0) return ["The stop was not found on this route."];
        var otherIndex = earlier ? index - 1 : index + 1;
        if (otherIndex < 0 || otherIndex >= stops.Count) return [earlier ? "The stop is already first." : "The stop is already last."];
        var stop = stops[index];
        var neighbor = stops[otherIndex];
        var used = stops.Select(item => item.StopOrder).ToHashSet();
        var spare = Enumerable.Range(1, stops.Count + 1).First(position => !used.Contains(position));
        var oldPosition = stop.StopOrder;
        var neighborPosition = neighbor.StopOrder;
        stop.StopOrder = spare;
        await db.SaveChangesAsync();
        neighbor.StopOrder = oldPosition;
        await db.SaveChangesAsync();
        stop.StopOrder = neighborPosition;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    public async Task<IReadOnlyList<string>> DeleteStopAsync(int routeId, int stopId)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TransportLocks.RouteAsync(db, routeId);
        var deleted = await db.RouteStops.Where(stop => stop.RouteId == routeId && stop.Id == stopId).ExecuteDeleteAsync();
        await transaction.CommitAsync();
        return deleted == 0 ? ["The stop was not found on this route."] : [];
    }
}

public sealed record RouteRow(int Id, string Name, string Start, string End, string? Description, bool IsActive, int StopCount);
public sealed record RouteChoice(int Id, string Name, bool IsActive);

using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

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
}

public sealed record RouteRow(int Id, string Name, string Start, string End, string? Description, bool IsActive, int StopCount);
public sealed record RouteChoice(int Id, string Name, bool IsActive);

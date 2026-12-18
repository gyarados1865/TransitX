using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace TransitX.Services;

/// <summary>The campus every route serves: the last stop in the morning and the first on the way back.</summary>
public sealed class CampusOptions
{
    public const string Section = "Campus";
    public string Name { get; set; } = "Air University";
    public double Latitude { get; set; } = 33.713944;
    public double Longitude { get; set; } = 73.025864;

    /// <summary>Students can pin a home no farther than this from campus.</summary>
    public double ServiceRadiusKm { get; set; } = 60;

    /// <summary>Every morning run reaches campus at this time.</summary>
    public TimeOnly MorningArrival { get; set; } = new(9, 0);

    /// <summary>Every evening run leaves campus at this time.</summary>
    public TimeOnly EveningDeparture { get; set; } = new(16, 0);

    /// <summary>A morning run that would need a pickup before this is too long to keep to the university's hours.</summary>
    public TimeOnly EarliestPickup { get; set; } = new(6, 0);

    /// <summary>An evening run that would drop someone off after this is too long to keep to the university's hours.</summary>
    public TimeOnly LatestDropOff { get; set; } = new(19, 0);
}

public sealed class RoutingOptions
{
    public const string Section = "Routing";

    /// <summary>An OSRM server. Leave empty to estimate travel times from straight-line distance only.</summary>
    public string? OsrmUrl { get; set; } = "https://router.project-osrm.org";

    /// <summary>OSRM reports car times; a loaded bus is slower.</summary>
    public double BusTimeFactor { get; set; } = 1.25;

    /// <summary>Used when the road service is unavailable.</summary>
    public double EstimateSpeedKmh { get; set; } = 24;
    public double EstimateDetourFactor { get; set; } = 1.35;

    /// <summary>Time the bus waits at each intermediate stop.</summary>
    public int DwellSeconds { get; set; } = 60;

    /// <summary>A Nominatim server for the stop editor's place search. Leave empty to turn search off.</summary>
    public string? GeocoderUrl { get; set; } = "https://nominatim.openstreetmap.org";
}

public readonly record struct GeoPoint(double Latitude, double Longitude);

/// <summary>Travel from each point to the next, and the line to draw.</summary>
public sealed record RoutePlan(IReadOnlyList<int> LegSeconds, IReadOnlyList<int> LegMeters, IReadOnlyList<double[]> Path, string Source);

public interface IRouteDirections
{
    Task<RoutePlan> PlanAsync(IReadOnlyList<GeoPoint> points, CancellationToken cancellationToken = default);
}

/// <summary>Road routing through OSRM, falling back to a distance estimate when the service fails.</summary>
public sealed class RoadDirections(HttpClient http, IOptions<RoutingOptions> options, ILogger<RoadDirections> logger) : IRouteDirections
{
    public async Task<RoutePlan> PlanAsync(IReadOnlyList<GeoPoint> points, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (points.Count < 2 || string.IsNullOrWhiteSpace(settings.OsrmUrl)) return EstimatedDirections.Plan(points, settings);
        try
        {
            var coordinates = string.Join(';', points.Select(point =>
                string.Create(CultureInfo.InvariantCulture, $"{point.Longitude:0.######},{point.Latitude:0.######}")));
            var url = $"{settings.OsrmUrl.TrimEnd('/')}/route/v1/driving/{coordinates}?overview=full&geometries=geojson";
            using var response = await http.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
            return Osrm.Parse(json.RootElement, points.Count, settings.BusTimeFactor);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException || Osrm.IsBadResponse(exception))
        {
            // Windows 10 cannot negotiate TLS 1.3, which the public OSRM servers require; the editor then asks the browser.
            logger.LogWarning(exception, "Road routing failed; using distance estimates.");
            return EstimatedDirections.Plan(points, settings);
        }
    }
}

/// <summary>Reads OSRM route responses, whether the server fetched them or a browser did.</summary>
public static class Osrm
{
    /// <summary>
    /// Builds a plan from an OSRM response for the given number of points. The geometry may be GeoJSON coordinates or an
    /// encoded polyline (precision 5). Car durations are scaled for a bus.
    /// </summary>
    public static RoutePlan Parse(JsonElement root, int pointCount, double busTimeFactor)
    {
        if (root.GetProperty("code").GetString() != "Ok") throw new InvalidOperationException("The road service found no route.");
        var route = root.GetProperty("routes")[0];
        var legs = route.GetProperty("legs").EnumerateArray().ToArray();
        if (legs.Length != pointCount - 1) throw new InvalidOperationException("The road service returned the wrong number of legs.");
        var seconds = legs.Select(leg => Whole(leg.GetProperty("duration").GetDouble() * busTimeFactor)).ToArray();
        var meters = legs.Select(leg => Whole(leg.GetProperty("distance").GetDouble())).ToArray();
        var geometry = route.GetProperty("geometry");
        var path = geometry.ValueKind == JsonValueKind.String
            ? Decode(geometry.GetString()!)
            : geometry.GetProperty("coordinates").EnumerateArray()
                .Select(pair => new[] { Math.Round(pair[0].GetDouble(), 5), Math.Round(pair[1].GetDouble(), 5) }).ToArray();
        return new(seconds, meters, path, "road");
    }

    public static bool IsBadResponse(Exception exception) => exception is JsonException or InvalidOperationException
        or KeyNotFoundException or IndexOutOfRangeException or FormatException or OverflowException;

    /// <summary>
    /// Checks a plan that came from a browser before it is trusted: one leg per pair of points, road distances that fit the
    /// straight-line distance, believable bus speeds and a line that stays near campus.
    /// </summary>
    public static bool IsPlausible(IReadOnlyList<GeoPoint> points, RoutePlan plan, GeoPoint campus, double radiusKm)
    {
        if (points.Count < 2 || plan.LegSeconds.Count != points.Count - 1 || plan.LegMeters.Count != points.Count - 1) return false;
        for (var index = 0; index < plan.LegSeconds.Count; index++)
        {
            var straight = Geo.DistanceMeters(points[index], points[index + 1]);
            double meters = plan.LegMeters[index], seconds = plan.LegSeconds[index];
            if (meters < straight * 0.5 - 500 || meters > straight * 5 + 5000 || seconds > 4 * 3600) return false;
            if (meters > 200 && meters / Math.Max(seconds, 1) is > 40 or < 0.8) return false;
        }

        var limit = radiusKm * 1000 * 1.5;
        return plan.Path.Count is >= 2 and <= 20_000 && plan.Path.All(pair =>
            pair.Length == 2 && Geo.IsValid(pair[1], pair[0]) && Geo.DistanceMeters(new(pair[1], pair[0]), campus) <= limit);
    }

    /// <summary>Decodes a Google encoded polyline into [longitude, latitude] pairs.</summary>
    public static double[][] Decode(string encoded)
    {
        var points = new List<double[]>();
        int index = 0, latitude = 0, longitude = 0;
        while (index < encoded.Length)
        {
            latitude += Next(encoded, ref index);
            longitude += Next(encoded, ref index);
            points.Add([Math.Round(longitude / 1e5, 5), Math.Round(latitude / 1e5, 5)]);
        }

        return [.. points];
    }

    private static int Next(string encoded, ref int index)
    {
        int result = 0, shift = 0, chunk;
        do
        {
            if (index >= encoded.Length || shift > 25) throw new FormatException("The route line is malformed.");
            chunk = encoded[index++] - 63;
            if (chunk is < 0 or > 63) throw new FormatException("The route line is malformed.");
            result |= (chunk & 0x1f) << shift;
            shift += 5;
        }
        while (chunk >= 0x20);

        return (result & 1) != 0 ? ~(result >> 1) : result >> 1;
    }

    private static int Whole(double value) =>
        double.IsFinite(value) && value is >= 0 and <= int.MaxValue ? (int)Math.Round(value) : throw new FormatException("The route has an invalid value.");
}

/// <summary>Straight-line distance with a detour factor at an average bus speed.</summary>
public sealed class EstimatedDirections(IOptions<RoutingOptions> options) : IRouteDirections
{
    public Task<RoutePlan> PlanAsync(IReadOnlyList<GeoPoint> points, CancellationToken cancellationToken = default) =>
        Task.FromResult(Plan(points, options.Value));

    public static RoutePlan Plan(IReadOnlyList<GeoPoint> points, RoutingOptions settings)
    {
        var seconds = new List<int>();
        var meters = new List<int>();
        for (var index = 1; index < points.Count; index++)
        {
            var distance = Geo.DistanceMeters(points[index - 1], points[index]) * settings.EstimateDetourFactor;
            meters.Add((int)Math.Round(distance));
            seconds.Add((int)Math.Round(distance / (settings.EstimateSpeedKmh * 1000 / 3600)));
        }

        var path = points.Select(point => new[] { Math.Round(point.Longitude, 5), Math.Round(point.Latitude, 5) }).ToArray();
        return new(seconds, meters, path, "estimate");
    }
}

public static class Geo
{
    private const double EarthRadiusMeters = 6_371_008.8;

    public static double DistanceMeters(GeoPoint from, GeoPoint to)
    {
        var lat1 = Radians(from.Latitude);
        var lat2 = Radians(to.Latitude);
        var dLat = lat2 - lat1;
        var dLng = Radians(to.Longitude - from.Longitude);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(lat1) * Math.Cos(lat2) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return 2 * EarthRadiusMeters * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    public static bool IsValid(double latitude, double longitude) =>
        double.IsFinite(latitude) && double.IsFinite(longitude) && latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;

    private static double Radians(double degrees) => degrees * Math.PI / 180;
}

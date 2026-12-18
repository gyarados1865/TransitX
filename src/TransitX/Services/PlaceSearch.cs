using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using TransitX.Authorization;

namespace TransitX.Services;

/// <summary>A place found by name or at a map point: a short name for a stop, its address, and its position.</summary>
public sealed record PlaceMatch(string Name, string Address, double Latitude, double Longitude);

/// <summary>Places that match a search, or the reason there are none to show.</summary>
public sealed record PlaceSearchResult(IReadOnlyList<PlaceMatch> Places, string? Error);

/// <summary>Finds places by name and names map points, using the OpenStreetMap data the maps already show.</summary>
public interface IPlaceSearch
{
    Task<PlaceSearchResult> SearchAsync(string query, CancellationToken cancellationToken = default);
    Task<PlaceMatch?> DescribeAsync(double latitude, double longitude, CancellationToken cancellationToken = default);
}

/// <summary>
/// Place search for the office's stop editor. Searches stay inside the service area around campus, and only administrators
/// can use them, so the server is never an open geocoding proxy.
/// </summary>
public sealed class PlaceFinder(PortalAccess access, IPlaceSearch search)
{
    public const int MaxQueryLength = 120;

    public async Task<PlaceSearchResult> SearchAsync(string? query)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        var text = query?.Trim() ?? "";
        if (text.Length < 2) return new([], "Type at least two letters of a place, road, area or landmark.");
        if (text.Length > MaxQueryLength) return new([], $"Keep the search under {MaxQueryLength} characters.");
        return await search.SearchAsync(text);
    }

    public async Task<PlaceMatch?> DescribeAsync(double latitude, double longitude)
    {
        await access.RequireRoleAsync(PortalRoles.Admin);
        return Geo.IsValid(latitude, longitude) ? await search.DescribeAsync(latitude, longitude) : null;
    }
}

/// <summary>
/// OpenStreetMap's Nominatim geocoder. Following its usage policy, requests identify the app, run at most once a second,
/// are cached, and are made only when the office submits a search or places a stop: never as someone types.
/// </summary>
public sealed class NominatimPlaceSearch(
    HttpClient http, IOptions<RoutingOptions> routing, IOptions<CampusOptions> campus, IMemoryCache cache, ILogger<NominatimPlaceSearch> logger)
    : IPlaceSearch
{
    public const string Unavailable = "Place search is unavailable right now. Click the map to add the stop instead.";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTimeOffset lastRequest = DateTimeOffset.MinValue;

    public async Task<PlaceSearchResult> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        if (BaseUrl is not { } service) return new([], "Place search is turned off. Click the map to add the stop instead.");
        var key = $"place-search:{query.ToLowerInvariant()}";
        if (cache.TryGetValue(key, out IReadOnlyList<PlaceMatch>? cached)) return new(cached!, null);

        var area = campus.Value;
        var (latitudeSpan, longitudeSpan) = Nominatim.Span(area);
        var viewbox = string.Create(CultureInfo.InvariantCulture,
            $"{area.Longitude - longitudeSpan:0.####},{area.Latitude + latitudeSpan:0.####},{area.Longitude + longitudeSpan:0.####},{area.Latitude - latitudeSpan:0.####}");
        var url = $"{service}/search?q={Uri.EscapeDataString(query)}&format=jsonv2&limit=10&accept-language=en&viewbox={viewbox}&bounded=1";
        using var json = await GetAsync(url, cancellationToken);
        if (json is null) return new([], Unavailable);
        var places = Nominatim.ParseSearch(json.RootElement, area);
        cache.Set(key, places, TimeSpan.FromHours(12));
        return new(places, null);
    }

    public async Task<PlaceMatch?> DescribeAsync(double latitude, double longitude, CancellationToken cancellationToken = default)
    {
        if (BaseUrl is not { } service) return null;
        var point = string.Create(CultureInfo.InvariantCulture, $"lat={latitude:0.#####}&lon={longitude:0.#####}");
        var key = $"place-describe:{point}";
        if (cache.TryGetValue(key, out PlaceMatch? cached)) return cached;
        using var json = await GetAsync($"{service}/reverse?{point}&format=jsonv2&zoom=18&accept-language=en", cancellationToken);
        if (json is null) return null;
        var place = Nominatim.ParseReverse(json.RootElement, latitude, longitude);
        cache.Set(key, place, TimeSpan.FromHours(12));
        return place;
    }

    private string? BaseUrl => string.IsNullOrWhiteSpace(routing.Value.GeocoderUrl) ? null : routing.Value.GeocoderUrl.TrimEnd('/');

    private async Task<JsonDocument?> GetAsync(string url, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            var wait = lastRequest + TimeSpan.FromSeconds(1.1) - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancellationToken);
            lastRequest = DateTimeOffset.UtcNow;
            using var response = await http.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            return await JsonDocument.ParseAsync(body, new JsonDocumentOptions { MaxDepth = 16 }, cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(exception, "Place search failed.");
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }
}

/// <summary>Reads Nominatim responses into places a stop can be named after.</summary>
public static class Nominatim
{
    public const int MaxResults = 8;

    /// <summary>Half the height and width, in degrees, of the box around the service area.</summary>
    public static (double Latitude, double Longitude) Span(CampusOptions campus) =>
        (campus.ServiceRadiusKm / 111.0, campus.ServiceRadiusKm / (111.0 * Math.Cos(campus.Latitude * Math.PI / 180)));

    /// <summary>Search results inside the service area, at most <see cref="MaxResults"/>, without repeats.</summary>
    public static IReadOnlyList<PlaceMatch> ParseSearch(JsonElement root, CampusOptions campus)
    {
        if (root.ValueKind != JsonValueKind.Array) return [];
        var places = new List<PlaceMatch>();
        foreach (var item in root.EnumerateArray())
        {
            if (Read(item, null, null) is not { } place) continue;
            if (RouteMapService.CheckPoint(campus, place.Latitude, place.Longitude).Count > 0) continue;
            if (places.Any(known => known.Name == place.Name && known.Address == place.Address)) continue;
            places.Add(place);
            if (places.Count == MaxResults) break;
        }

        return places;
    }

    /// <summary>The place at a clicked point, keeping the clicked position rather than the matched building's.</summary>
    public static PlaceMatch? ParseReverse(JsonElement root, double latitude, double longitude) =>
        root.ValueKind == JsonValueKind.Object && !root.TryGetProperty("error", out _) ? Read(root, latitude, longitude) : null;

    private static PlaceMatch? Read(JsonElement item, double? latitude, double? longitude)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        var display = Text(item, "display_name");
        var parts = display?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [];
        var address = item.TryGetProperty("address", out var details) && details.ValueKind == JsonValueKind.Object ? details : default;
        var name = Text(item, "name") ?? First(address, "amenity", "shop", "building", "road", "neighbourhood", "suburb", "quarter")
            ?? parts.FirstOrDefault();
        if (name is null) return null;

        double lat, lng;
        if (latitude is double clickedLatitude && longitude is double clickedLongitude)
        {
            (lat, lng) = (clickedLatitude, clickedLongitude);
        }
        else if (!double.TryParse(Text(item, "lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out lat) ||
                 !double.TryParse(Text(item, "lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out lng) || !Geo.IsValid(lat, lng))
        {
            return null;
        }

        // A short address: the first few parts, without postcodes and the country.
        var shortAddress = string.Join(", ", parts.Where(part => !part.All(character => char.IsDigit(character) || character == ' '))
            .Where(part => part != "Pakistan").Take(4));
        return new(Limit(name, 120), Limit(shortAddress.Length == 0 ? name : shortAddress, 250), Math.Round(lat, 6), Math.Round(lng, 6));
    }

    private static string? First(JsonElement address, params string[] keys) =>
        address.ValueKind != JsonValueKind.Object ? null : keys.Select(key => Text(address, key)).FirstOrDefault(value => value is not null);

    private static string? Text(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text.Trim()
            : null;

    private static string Limit(string text, int length) => text.Length <= length ? text : text[..length].TrimEnd();
}

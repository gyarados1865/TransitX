using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TransitX.Models;
using TransitX.Services;
using Xunit;

namespace TransitX.Tests;

public sealed class NominatimTests
{
    private static readonly CampusOptions Campus = new();

    private const string SearchResponse = """
        [
          {"lat":"33.6958973","lon":"73.0124707","name":"F-10 Markaz","display_name":"F-10 Markaz, F-10, Islamabad, Zone 1, Islamabad Capital Territory, 44000, Pakistan"},
          {"lat":"33.6958973","lon":"73.0124707","name":"F-10 Markaz","display_name":"F-10 Markaz, F-10, Islamabad, Zone 1, Islamabad Capital Territory, 44000, Pakistan"},
          {"lat":"31.5204","lon":"74.3587","name":"Liberty Market","display_name":"Liberty Market, Gulberg, Lahore, Pakistan"},
          {"lat":"not a number","lon":"73.0","name":"Broken"},
          {"lat":"33.7","lon":"73.05","name":"","display_name":"Street 5, G-7/1, Islamabad, 44000, Pakistan"}
        ]
        """;

    [Fact]
    public void SearchKeepsDistinctPlacesInsideTheServiceArea()
    {
        using var json = JsonDocument.Parse(SearchResponse);
        var places = Nominatim.ParseSearch(json.RootElement, Campus);
        Assert.Equal(2, places.Count);
        Assert.Equal(new PlaceMatch("F-10 Markaz", "F-10 Markaz, F-10, Islamabad, Zone 1", 33.695897, 73.012471), places[0]);
        // Without a name, the first part of the address names the place; postcodes and the country are left out.
        Assert.Equal(("Street 5", "Street 5, G-7/1, Islamabad"), (places[1].Name, places[1].Address));
    }

    [Fact]
    public void AClickedPointIsNamedFromItsAddressAndKeepsItsPosition()
    {
        using var json = JsonDocument.Parse("""
            {"lat":"33.7101","lon":"73.0601","name":"","display_name":"Jinnah Avenue, Blue Area, Islamabad, 44000, Pakistan",
             "address":{"road":"Jinnah Avenue","suburb":"Blue Area","country":"Pakistan"}}
            """);
        var place = Nominatim.ParseReverse(json.RootElement, 33.71, 73.06);
        Assert.Equal(new PlaceMatch("Jinnah Avenue", "Jinnah Avenue, Blue Area, Islamabad", 33.71, 73.06), place);

        using var error = JsonDocument.Parse("""{"error":"Unable to geocode"}""");
        Assert.Null(Nominatim.ParseReverse(error.RootElement, 33.71, 73.06));
        using var notAnObject = JsonDocument.Parse("[]");
        Assert.Empty(Nominatim.ParseSearch(JsonDocument.Parse("{}").RootElement, Campus));
        Assert.Null(Nominatim.ParseReverse(notAnObject.RootElement, 33.71, 73.06));
    }

    [Fact]
    public async Task SearchesStayInTheServiceAreaAreCachedAndFailQuietly()
    {
        var handler = new RecordingHandler(SearchResponse);
        var search = Create(handler);
        var first = await search.SearchAsync("F-10 Markaz");
        Assert.Null(first.Error);
        Assert.Equal(2, first.Places.Count);
        var url = Assert.Single(handler.Requests);
        Assert.StartsWith("https://geocoder.test/search?q=F-10%20Markaz&", url);
        Assert.Contains("bounded=1", url);
        Assert.Contains("accept-language=en", url);
        Assert.Contains("viewbox=72.", url);

        // The same search again is answered from the cache.
        Assert.Equal(first.Places, (await search.SearchAsync("f-10 markaz")).Places);
        Assert.Single(handler.Requests);

        handler.Fail = true;
        var failed = await search.SearchAsync("G-9 Markaz");
        Assert.Equal((0, NominatimPlaceSearch.Unavailable), (failed.Places.Count, failed.Error));
        Assert.Null(await search.DescribeAsync(33.7, 73.05));

        var off = Create(handler, geocoder: null);
        Assert.Contains("turned off", (await off.SearchAsync("F-10")).Error);
    }

    private static NominatimPlaceSearch Create(RecordingHandler handler, string? geocoder = "https://geocoder.test") =>
        new(new HttpClient(handler), Options.Create(new RoutingOptions { GeocoderUrl = geocoder }), Options.Create(Campus),
            new MemoryCache(new MemoryCacheOptions()), NullLogger<NominatimPlaceSearch>.Instance);

    private sealed class RecordingHandler(string body) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public bool Fail { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(Fail
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}

[Collection("Portal workflow tests")]
public sealed class PlaceFinderTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [DatabaseFact]
    public async Task OnlyTheOfficeSearchesAndQueriesAreChecked()
    {
        await using var session = await AdminTestSession.CreateAsync(application.Services);
        var fake = new FakeSearch();
        var office = new PlaceFinder(session.Access, fake);

        Assert.Contains("two letters", (await office.SearchAsync(" F ")).Error);
        Assert.Contains("under", (await office.SearchAsync(new string('a', PlaceFinder.MaxQueryLength + 1))).Error);
        Assert.Null(await office.DescribeAsync(95, 73));
        Assert.Empty(fake.Calls);

        Assert.Equal("Blue Area", Assert.Single((await office.SearchAsync("  Blue Area ")).Places).Name);
        Assert.Equal("Clicked", (await office.DescribeAsync(33.7, 73.05))!.Name);
        Assert.Equal(["search:Blue Area", "describe"], fake.Calls);

        // Anyone else is refused before the geocoder is asked.
        var email = $"place-search-{Guid.NewGuid():N}@example.test";
        var user = new ApplicationUser { FullName = "Place search outsider", Email = email, UserName = email };
        Assert.True((await session.Users.CreateAsync(user, $"Test!{Guid.NewGuid():N}9a")).Succeeded);
        try
        {
            var outsider = new PlaceFinder(await session.AccessForAsync(user), fake);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => outsider.SearchAsync("Blue Area"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => outsider.DescribeAsync(33.7, 73.05));
            Assert.Equal(2, fake.Calls.Count);
        }
        finally
        {
            Assert.True((await session.Users.DeleteAsync(user)).Succeeded);
        }
    }

    private sealed class FakeSearch : IPlaceSearch
    {
        public List<string> Calls { get; } = [];

        public Task<PlaceSearchResult> SearchAsync(string query, CancellationToken cancellationToken = default)
        {
            Calls.Add($"search:{query}");
            return Task.FromResult(new PlaceSearchResult([new("Blue Area", "Blue Area, Islamabad", 33.71, 73.06)], null));
        }

        public Task<PlaceMatch?> DescribeAsync(double latitude, double longitude, CancellationToken cancellationToken = default)
        {
            Calls.Add("describe");
            return Task.FromResult<PlaceMatch?>(new("Clicked", "Somewhere, Islamabad", latitude, longitude));
        }
    }
}

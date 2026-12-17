using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace TransitX.Tests;

public sealed class ThemeTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public async Task TheSavedThemeIsRenderedOnTheServer(string theme)
    {
        var html = await GetHomeAsync($"tx-theme={theme}");
        Assert.Contains($"<html lang=\"en\" data-bs-theme=\"{theme}\">", html);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("tx-theme=%22%3E%3Cscript%3E")]
    [InlineData("tx-theme=sepia")]
    [InlineData("tx-theme=system")]
    public async Task UnknownThemesFallBackToTheDevicePreference(string? cookie)
    {
        var html = await GetHomeAsync(cookie);
        Assert.Contains("<html lang=\"en\">", html);
        Assert.DoesNotContain("<script>", html.Split("<head>")[0]);
    }

    [Fact]
    public async Task PagesIncludeTheLogoToggleAndFavicon()
    {
        var html = await GetHomeAsync(null);
        Assert.Matches("<link rel=\"icon\" type=\"image/svg(\\+|&#x2B;)xml\" href=\"favicon\\.[a-z0-9]+\\.svg\"", html);
        Assert.Contains("class=\"brand-mark\"", html);
        Assert.Contains("data-theme-toggle", html);
        using var client = application.CreateClient();
        using var favicon = await client.GetAsync("/favicon.svg");
        Assert.Equal(HttpStatusCode.OK, favicon.StatusCode);
        Assert.Equal("image/svg+xml", favicon.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task TheLandingPageShowsPhotosSectionsAndMotionHooks()
    {
        var html = await GetHomeAsync(null);
        Assert.Matches("<script src=\"js/site\\.[a-z0-9]+\\.js\" defer>", html);
        foreach (var section in new[] { "id=\"about\"", "id=\"how\"", "id=\"features\"", "id=\"portals\"" })
        {
            Assert.Contains(section, html);
        }

        Assert.Contains("data-reveal", html);
        using var client = application.CreateClient();
        foreach (var image in new[] { "hero-bus", "coaster-bus", "students-walking", "driver-at-wheel", "bus-stop", "transport-office",
                     "road-bus", "bus-interior", "campus-arch", "coach-sunrise" })
        {
            using var response = await client.GetAsync($"/images/{image}.webp");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("image/webp", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Theory]
    [InlineData("/login/student", 1)]
    [InlineData("/signup/driver", 2)]
    public async Task PasswordFieldsOfferAShowPasswordButton(string path, int expected)
    {
        using var client = application.CreateClient();
        var html = await client.GetStringAsync(path);
        Assert.Equal(expected, System.Text.RegularExpressions.Regex.Matches(html, "data-password-toggle").Count);
        Assert.Contains("aria-label=\"Show password\"", html);
    }

    private async Task<string> GetHomeAsync(string? cookie)
    {
        using var client = application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }
}

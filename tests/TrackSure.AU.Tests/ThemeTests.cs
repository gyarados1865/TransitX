using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace TrackSure.AU.Tests;

public sealed class ThemeTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public async Task TheSavedThemeIsRenderedOnTheServer(string theme)
    {
        var html = await GetHomeAsync($"ts-theme={theme}");
        Assert.Contains($"<html lang=\"en\" data-bs-theme=\"{theme}\">", html);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ts-theme=%22%3E%3Cscript%3E")]
    [InlineData("ts-theme=sepia")]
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

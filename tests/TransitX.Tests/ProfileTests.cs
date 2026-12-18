using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.Services;
using Xunit;

namespace TransitX.Tests;

[Collection("Portal workflow tests")]
public sealed class ProfileTests(WebApplicationFactory<Program> application) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0 }, "image/jpeg")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0 }, "image/png")]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 1, 2, 3, 4, 0x57, 0x45, 0x42, 0x50, 0 }, "image/webp")]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, null)]
    [InlineData(new byte[] { 0x3C, 0x73, 0x76, 0x67, 0x3E }, null)]
    [InlineData(new byte[] { }, null)]
    public void OnlyJpegPngAndWebpContentIsAccepted(byte[] bytes, string? expected) =>
        Assert.Equal(expected, ProfileService.DetectImageType(bytes));

    [Theory]
    [InlineData("Ali Khan", "AK")]
    [InlineData("muhammad ali raza", "MA")]
    [InlineData("ali", "A")]
    [InlineData("   ", "?")]
    public void InitialsComeFromTheFirstTwoWords(string name, string expected) =>
        Assert.Equal(expected, ProfileService.Initials(name));

    [Theory]
    [InlineData("/profile")]
    [InlineData("/account/avatar")]
    public async Task AnonymousVisitorsCannotOpenProfiles(string path)
    {
        using var client = CreateClient();
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/login?", response.Headers.Location?.ToString());
    }

    [Fact]
    public void EveryPresetAvatarHasALabelledImage()
    {
        var images = application.Services.GetRequiredService<AvatarImages>();
        Assert.Equal(AvatarPresets.All.Count, AvatarPresets.All.Select(preset => preset.Key).Distinct().Count());
        foreach (var preset in AvatarPresets.All)
        {
            var (content, tag) = images.Get(preset);
            var svg = System.Text.Encoding.UTF8.GetString(content);
            Assert.StartsWith("<svg xmlns=\"http://www.w3.org/2000/svg\"", svg);
            Assert.Contains($"<title>{preset.Label}</title>", svg);
            Assert.DoesNotContain("<script", svg, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("href", svg, StringComparison.OrdinalIgnoreCase);
            Assert.Matches("^\"a[0-9A-F]{16}\"$", tag);
        }
    }

    [DatabaseFact]
    public async Task MembersManageTheirProfilePictureAndPassword()
    {
        using var client = CreateClient();
        await using var scope = application.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (!await roles.RoleExistsAsync(PortalRoles.Student))
        {
            Assert.True((await roles.CreateAsync(new IdentityRole(PortalRoles.Student))).Succeeded);
        }

        var email = $"profile-test-{Guid.NewGuid():N}@example.test";
        var password = $"Test!{Guid.NewGuid():N}9a";
        var user = new ApplicationUser { FullName = "Profile Test Member", Email = email, UserName = email };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        try
        {
            Assert.True((await users.AddToRoleAsync(user, PortalRoles.Student)).Succeeded);
            using var login = await PostLoginAsync(client, email, password, "/login/student");
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

            var page = await client.GetStringAsync("/profile");
            Assert.Contains("My profile", page);
            Assert.Contains("href=\"/settings\"", page);
            Assert.Contains("data-confirm=\"logout-dialog\"", page);
            Assert.Contains("id=\"logout-dialog\"", page);
            Assert.Contains("Profile Test Member", page);
            Assert.Contains("href=\"/profile\"", page);
            Assert.DoesNotContain("class=\"role-tabs\"", page);
            var trips = await client.GetStringAsync("/student/trips");
            Assert.Contains("class=\"role-tabs\"", trips);
            Assert.Matches("""<a [^>]*class="role-tab active"[^>]*href="/student/trips"[^>]*>|<a [^>]*href="/student/trips"[^>]*class="role-tab active"[^>]*>""", trips);
            Assert.Contains("Your student profile is unavailable", trips);
            var token = HiddenInput(page, "__RequestVerificationToken");

            using var initials = await client.GetAsync("/account/avatar");
            Assert.Equal("image/svg+xml", initials.Content.Headers.ContentType?.MediaType);
            Assert.Contains(">PT<", await initials.Content.ReadAsStringAsync());
            using var revalidate = new HttpRequestMessage(HttpMethod.Get, "/account/avatar");
            revalidate.Headers.IfNoneMatch.Add(initials.Headers.ETag!);
            using var cached = await client.SendAsync(revalidate);
            Assert.Equal(HttpStatusCode.NotModified, cached.StatusCode);

            using var missingToken = await client.PostAsync("/account/avatar", Upload(null, Png));
            Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
            AssertRedirect(await client.PostAsync("/account/avatar", Upload(token, "<svg/>"u8.ToArray())), "/profile?picture=unsupported");
            AssertRedirect(await client.PostAsync("/account/avatar",
                Upload(token, [.. Png, .. new byte[ProfileService.MaxPictureBytes]])), "/profile?picture=too-large");
            AssertRedirect(await client.PostAsync("/account/avatar", Upload(token, Png)), "/profile?picture=updated");

            using var picture = await client.GetAsync("/account/avatar");
            Assert.Equal("image/png", picture.Content.Headers.ContentType?.MediaType);
            Assert.Equal(Png, await picture.Content.ReadAsByteArrayAsync());
            Assert.Contains("Remove picture", await client.GetStringAsync("/profile"));

            AssertRedirect(await client.PostAsync("/account/avatar/remove",
                new FormUrlEncodedContent([new("__RequestVerificationToken", token)])), "/profile?picture=removed");
            using var afterRemoval = await client.GetAsync("/account/avatar");
            Assert.Equal("image/svg+xml", afterRemoval.Content.Headers.ContentType?.MediaType);

            // Illustrated avatars: one choice at a time, and the photo and the avatar replace each other.
            var picker = await client.GetStringAsync("/profile");
            Assert.Contains("Pick an avatar", picker);
            Assert.Matches("title=\"Your initials\" aria-pressed=\"true\"", picker);
            Assert.All(AvatarPresets.All, preset => Assert.Contains($"src=\"{preset.ImagePath}\"", picker));
            FormUrlEncodedContent Choose(string key) => new([new("__RequestVerificationToken", token), new("avatar", key)]);
            using var unprotected = await client.PostAsync("/account/avatar/preset", new FormUrlEncodedContent([new("avatar", "cap")]));
            Assert.Equal(HttpStatusCode.BadRequest, unprotected.StatusCode);
            AssertRedirect(await client.PostAsync("/account/avatar/preset", Choose("dragon")), "/profile?picture=unknown");
            AssertRedirect(await client.PostAsync("/account/avatar/preset", Choose("hijab")), "/profile?picture=chosen");
            using var chosen = await client.GetAsync("/account/avatar");
            Assert.Equal("image/svg+xml", chosen.Content.Headers.ContentType?.MediaType);
            Assert.Contains("<title>Woman in a hijab</title>", await chosen.Content.ReadAsStringAsync());
            using var revalidateChosen = new HttpRequestMessage(HttpMethod.Get, "/account/avatar");
            revalidateChosen.Headers.IfNoneMatch.Add(chosen.Headers.ETag!);
            Assert.Equal(HttpStatusCode.NotModified, (await client.SendAsync(revalidateChosen)).StatusCode);
            var withAvatar = await client.GetStringAsync("/profile?picture=chosen");
            Assert.Contains("Your avatar was updated.", withAvatar);
            Assert.Matches("value=\"hijab\"[^>]*aria-pressed=\"true\"", withAvatar);
            Assert.DoesNotMatch("title=\"Your initials\" aria-pressed=\"true\"", withAvatar);

            AssertRedirect(await client.PostAsync("/account/avatar", Upload(token, Png)), "/profile?picture=updated");
            await db.Entry(user).ReloadAsync();
            Assert.Null(user.AvatarKey);
            Assert.DoesNotContain("aria-pressed=\"true\"", await client.GetStringAsync("/profile"));
            AssertRedirect(await client.PostAsync("/account/avatar/preset", Choose("cap")), "/profile?picture=chosen");
            Assert.False(await db.ProfilePictures.AnyAsync(row => row.UserId == user.Id));
            using var cap = await client.GetAsync("/account/avatar");
            Assert.Contains("<title>Man in a cap</title>", await cap.Content.ReadAsStringAsync());
            AssertRedirect(await client.PostAsync("/account/avatar/preset", Choose("")), "/profile?picture=initials");
            using var backToInitials = await client.GetAsync("/account/avatar");
            Assert.Contains(">PT<", await backToInitials.Content.ReadAsStringAsync());
            await db.Entry(user).ReloadAsync();
            Assert.Null(user.AvatarKey);
            var invalid = await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
                db.Users.Where(row => row.Id == user.Id).ExecuteUpdateAsync(update => update.SetProperty(row => row.AvatarKey, "dragon")));
            Assert.Equal("CK_AspNetUsers_AvatarKey", invalid.ConstraintName);

            using var details = await client.PostAsync("/profile", new FormUrlEncodedContent(
            [
                new("__RequestVerificationToken", token),
                new("_handler", "profile-details"),
                new("Details.FullName", "Renamed Member"),
                new("Details.Phone", "0300 1234567")
            ]));
            Assert.Equal(HttpStatusCode.Redirect, details.StatusCode);
            Assert.EndsWith("/profile?saved=details", details.Headers.Location!.OriginalString);
            Assert.Contains("Your contact details were saved.", await client.GetStringAsync("/profile?saved=details"));
            await db.Entry(user).ReloadAsync();
            Assert.Equal(("Renamed Member", "0300 1234567"), (user.FullName, user.PhoneNumber));

            var newPassword = $"Next!{Guid.NewGuid():N}7b";
            var settings = await client.GetStringAsync("/settings");
            Assert.Contains("data-theme-set=\"system\"", settings);
            Assert.Contains("data-password-toggle", settings);
            Assert.Contains("name=\"NotificationForm.Trip\"", settings);
            using var quiet = await client.PostAsync("/settings", new FormUrlEncodedContent(
            [
                new("__RequestVerificationToken", token),
                new("_handler", "settings-notifications"),
                new("NotificationForm.Attendance", "true"),
                new("NotificationForm.Route", "true")
            ]));
            Assert.Equal(HttpStatusCode.Redirect, quiet.StatusCode);
            Assert.EndsWith("/settings?saved=notifications", quiet.Headers.Location!.OriginalString);
            await db.Entry(user).ReloadAsync();
            Assert.Equal(NotificationMute.Trip | NotificationMute.Announcement, user.MutedNotifications);
            Assert.Contains("Your notification settings were saved.", await client.GetStringAsync("/settings?saved=notifications"));

            using var wrongCurrent = await PostPasswordAsync(client, token, password + "x", newPassword);
            Assert.Equal(HttpStatusCode.OK, wrongCurrent.StatusCode);
            Assert.Contains("The current password is incorrect.", await wrongCurrent.Content.ReadAsStringAsync());

            using var changed = await PostPasswordAsync(client, token, password, newPassword);
            Assert.Equal(HttpStatusCode.Redirect, changed.StatusCode);
            Assert.EndsWith("/settings?saved=password", changed.Headers.Location!.OriginalString);
            using var stillSignedIn = await client.GetAsync("/profile");
            Assert.Equal(HttpStatusCode.OK, stillSignedIn.StatusCode);
            var inbox = await client.GetStringAsync("/notifications");
            Assert.Contains("Password changed", inbox);
            Assert.Contains("data-notification-count", inbox);
            Assert.Contains("\"unread\":1", await client.GetStringAsync("/account/notifications/summary"));

            using var freshClient = CreateClient();
            using var oldPassword = await PostLoginAsync(freshClient, email, password, "/login/student");
            Assert.Equal(HttpStatusCode.OK, oldPassword.StatusCode);
            using var newLogin = await PostLoginAsync(freshClient, email, newPassword, "/login/student");
            Assert.Equal(HttpStatusCode.Redirect, newLogin.StatusCode);
        }
        finally
        {
            await db.Entry(user).ReloadAsync();
            Assert.True((await users.DeleteAsync(user)).Succeeded);
        }
    }

    private HttpClient CreateClient() => application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static void AssertRedirect(HttpResponseMessage response, string location)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal(location, response.Headers.Location?.OriginalString);
        }
    }

    private static MultipartFormDataContent Upload(string? token, byte[] bytes)
    {
        var content = new MultipartFormDataContent();
        if (token is not null) content.Add(new StringContent(token), "__RequestVerificationToken");
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Add(file, "picture", "picture.png");
        return content;
    }

    private static Task<HttpResponseMessage> PostPasswordAsync(HttpClient client, string token, string current, string next) =>
        client.PostAsync("/settings", new FormUrlEncodedContent(
        [
            new("__RequestVerificationToken", token),
            new("_handler", "settings-password"),
            new("PasswordForm.Current", current),
            new("PasswordForm.New", next),
            new("PasswordForm.Confirm", next)
        ]));

    private static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string email, string password, string path)
    {
        var form = await client.GetStringAsync(path);
        return await client.PostAsync(path, new FormUrlEncodedContent(
        [
            new("__RequestVerificationToken", HiddenInput(form, "__RequestVerificationToken")),
            new("_handler", HiddenInput(form, "_handler")),
            new("Input.Email", email),
            new("Input.Password", password)
        ]));
    }

    private static string HiddenInput(string html, string name)
    {
        var input = Regex.Match(html, $"""<input\b[^>]*\bname="{Regex.Escape(name)}"[^>]*>""");
        Assert.True(input.Success, $"The form field {name} was missing.");
        var value = Regex.Match(input.Value, @"\bvalue=""([^""]*)""");
        Assert.True(value.Success, $"The form field {name} had no value.");
        return WebUtility.HtmlDecode(value.Groups[1].Value);
    }
}

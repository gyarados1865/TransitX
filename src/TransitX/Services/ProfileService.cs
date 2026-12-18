using System.Security;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Data.Configurations;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

/// <summary>
/// Self-service profile operations. Every method acts only on the account in the verified sign-in;
/// no method accepts a user id from the client.
/// </summary>
public sealed class ProfileService(
    UserManager<ApplicationUser> users, IDbContextFactory<ApplicationDbContext> contexts, IOptions<IdentityOptions> options,
    AvatarImages presets)
{
    public const int MaxPictureBytes = ProfileConfiguration.MaxPictureBytes;

    public async Task<ApplicationUser> RequireUserAsync(ClaimsPrincipal principal)
    {
        var claims = options.Value.ClaimsIdentity;
        var userId = principal.FindFirstValue(claims.UserIdClaimType);
        var stamp = principal.FindFirstValue(claims.SecurityStampClaimType);
        var user = userId is null || stamp is null ? null : await users.FindByIdAsync(userId);
        if (user is not { IsActive: true } || user.SecurityStamp != stamp)
        {
            throw new UnauthorizedAccessException();
        }

        return user;
    }

    public async Task<ProfileView> GetAsync(ClaimsPrincipal principal)
    {
        var user = await RequireUserAsync(principal);
        await using var db = await contexts.CreateDbContextAsync();
        var student = await db.Students.AsNoTracking().Where(row => row.UserId == user.Id)
            .Select(row => new StudentDetails(row.RegistrationNumber, row.Department, row.Semester, row.Route.RouteName))
            .SingleOrDefaultAsync();
        var license = await db.Drivers.AsNoTracking().Where(row => row.UserId == user.Id)
            .Select(row => row.LicenseNumber).SingleOrDefaultAsync();
        var hasPicture = await db.ProfilePictures.AnyAsync(row => row.UserId == user.Id);
        var roles = await users.GetRolesAsync(user);
        var role = roles.Contains(PortalRoles.Admin) ? "Administrator" : roles.FirstOrDefault() ?? "Account";
        return new ProfileView(user.FullName, user.Email ?? "", user.PhoneNumber, role, student, license, hasPicture,
            hasPicture ? null : user.AvatarKey);
    }

    public async Task<IReadOnlyList<string>> UpdateDetailsAsync(ClaimsPrincipal principal, ProfileInput input)
    {
        var errors = InputValidation.GetErrors(input);
        if (errors.Count > 0) return errors;
        var user = await RequireUserAsync(principal);
        user.FullName = input.FullName.Trim();
        user.PhoneNumber = input.Phone;
        var result = await users.UpdateAsync(user);
        return result.Errors.Select(error => error.Description).ToArray();
    }

    public async Task<(IReadOnlyList<string> Errors, ApplicationUser User)> ChangePasswordAsync(
        ClaimsPrincipal principal, PasswordChangeInput input)
    {
        var user = await RequireUserAsync(principal);
        var errors = InputValidation.GetErrors(input);
        if (errors.Count > 0) return (errors, user);
        var result = await users.ChangePasswordAsync(user, input.Current, input.New);
        if (result.Succeeded)
        {
            await using var db = await contexts.CreateDbContextAsync();
            await NotificationService.QueueAsync(db, [user.Id], NotificationKinds.Security, "Password changed",
                "Your TransitX password was changed. If you did not do this, contact the transport office.", "/settings");
            await db.SaveChangesAsync();
        }

        return (result.Errors.Select(error => error.Code == "PasswordMismatch"
            ? "The current password is incorrect." : error.Description).ToArray(), user);
    }

    public async Task<PictureOutcome> SavePictureAsync(ClaimsPrincipal principal, Stream content)
    {
        var user = await RequireUserAsync(principal);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + read > MaxPictureBytes) return PictureOutcome.TooLarge;
            buffer.Write(chunk, 0, read);
        }

        var bytes = buffer.ToArray();
        if (DetectImageType(bytes) is not { } contentType) return PictureOutcome.Unsupported;

        // A photo replaces any illustrated avatar, so the member always has exactly one choice.
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO tracksure."ProfilePictures" ("UserId", "Content", "ContentType", "UpdatedAt")
            VALUES ({user.Id}, {bytes}, {contentType}, {DateTimeOffset.UtcNow})
            ON CONFLICT ("UserId") DO UPDATE SET "Content" = EXCLUDED."Content",
                "ContentType" = EXCLUDED."ContentType", "UpdatedAt" = EXCLUDED."UpdatedAt"
            """);
        await SetAvatarKeyAsync(db, user.Id, null);
        await transaction.CommitAsync();
        return PictureOutcome.Updated;
    }

    /// <summary>Removes the photo and any illustrated avatar, so the initials badge shows.</summary>
    public Task RemovePictureAsync(ClaimsPrincipal principal) => ChooseAvatarAsync(principal, null);

    /// <summary>Shows one of the illustrated avatars, or the initials badge when the key is empty, in place of any photo.</summary>
    public async Task<bool> ChooseAvatarAsync(ClaimsPrincipal principal, string? key)
    {
        key = string.IsNullOrEmpty(key) ? null : key;
        if (key is not null && !AvatarPresets.Exists(key)) return false;
        var user = await RequireUserAsync(principal);
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.ProfilePictures.Where(row => row.UserId == user.Id).ExecuteDeleteAsync();
        await SetAvatarKeyAsync(db, user.Id, key);
        await transaction.CommitAsync();
        return true;
    }

    private static Task<int> SetAvatarKeyAsync(ApplicationDbContext db, string userId, string? key) =>
        db.Users.Where(user => user.Id == userId).ExecuteUpdateAsync(update => update.SetProperty(user => user.AvatarKey, key));

    /// <summary>Returns the caller's photo, else their illustrated avatar, else a generated initials badge.</summary>
    public async Task<Avatar?> GetAvatarAsync(ClaimsPrincipal principal, string? ifNoneMatch)
    {
        var claims = options.Value.ClaimsIdentity;
        var userId = principal.FindFirstValue(claims.UserIdClaimType);
        var stamp = principal.FindFirstValue(claims.SecurityStampClaimType);
        if (userId is null || stamp is null) return null;

        await using var db = await contexts.CreateDbContextAsync();
        var account = await db.Users.AsNoTracking()
            .Where(user => user.Id == userId && user.SecurityStamp == stamp && user.IsActive)
            .Select(user => new
            {
                user.FullName,
                user.AvatarKey,
                PictureUpdated = db.ProfilePictures.Where(picture => picture.UserId == user.Id)
                    .Select(picture => (DateTimeOffset?)picture.UpdatedAt).FirstOrDefault()
            })
            .SingleOrDefaultAsync();
        if (account is null) return null;

        if (account.PictureUpdated is { } updated)
        {
            var tag = $"\"p{updated.UtcTicks}\"";
            if (Matches(ifNoneMatch, tag)) return new Avatar(tag, "", null);
            var picture = await db.ProfilePictures.AsNoTracking().Where(row => row.UserId == userId)
                .Select(row => new { row.Content, row.ContentType }).SingleOrDefaultAsync();
            if (picture is not null) return new Avatar(tag, picture.ContentType, picture.Content);
        }

        if (AvatarPresets.All.FirstOrDefault(preset => preset.Key == account.AvatarKey) is { } chosen)
        {
            var (content, presetTag) = presets.Get(chosen);
            return Matches(ifNoneMatch, presetTag) ? new Avatar(presetTag, "", null) : new Avatar(presetTag, "image/svg+xml", content);
        }

        var initials = Initials(account.FullName);
        var initialsTag = $"\"i{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("ink-amber:" + initials)))[..16]}\"";
        if (Matches(ifNoneMatch, initialsTag)) return new Avatar(initialsTag, "", null);
        return new Avatar(initialsTag, "image/svg+xml", Encoding.UTF8.GetBytes($"""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64"><rect width="64" height="64" rx="32" fill="#14151d"/><text x="32" y="33" text-anchor="middle" dominant-baseline="central" font-family="Segoe UI, system-ui, sans-serif" font-size="25" font-weight="700" fill="#f6a609">{SecurityElement.Escape(initials)}</text></svg>
            """));
    }

    public static string? DetectImageType(ReadOnlySpan<byte> bytes) => bytes switch
    {
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..] => "image/png",
        [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => "image/webp",
        _ => null
    };

    public static string Initials(string name)
    {
        var letters = name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.FirstOrDefault(char.IsLetterOrDigit))
            .Where(letter => letter != default).Take(2).ToArray();
        return letters.Length == 0 ? "?" : new string(letters).ToUpperInvariant();
    }

    private static bool Matches(string? ifNoneMatch, string tag) =>
        ifNoneMatch is not null && ifNoneMatch.Split(',').Any(value => value.Trim() == tag || value.Trim() == "W/" + tag);
}

public enum PictureOutcome { Updated, TooLarge, Unsupported }

public sealed record StudentDetails(string RegistrationNumber, string Department, int Semester, string Route);

public sealed record ProfileView(string FullName, string Email, string? Phone, string Role,
    StudentDetails? Student, string? LicenseNumber, bool HasPicture, string? AvatarKey);

/// <summary>An avatar response. Content is null when the caller's cached copy is current.</summary>
public sealed record Avatar(string ETag, string ContentType, byte[]? Content);

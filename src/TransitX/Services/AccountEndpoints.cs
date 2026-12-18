using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;

namespace TransitX.Services;

/// <summary>Profile picture and avatar endpoints. Each acts only on the signed-in account.</summary>
public static class AccountEndpoints
{
    // The picture limit plus room for the multipart envelope and form fields.
    private const long MaxUploadRequestBytes = ProfileService.MaxPictureBytes + 64 * 1024;

    public static void MapAccountEndpoints(this IEndpointRouteBuilder app)
    {
        var account = app.MapGroup("/account").RequireAuthorization();

        account.MapGet("/avatar", async (HttpContext context, ProfileService profiles) =>
        {
            var avatar = await profiles.GetAvatarAsync(context.User, context.Request.Headers.IfNoneMatch.ToString());
            if (avatar is null) return Results.NotFound();
            var headers = context.Response.Headers;
            headers.CacheControl = "private, no-cache";
            headers.ETag = avatar.ETag;
            headers.XContentTypeOptions = "nosniff";
            headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
            return avatar.Content is null
                ? Results.StatusCode(StatusCodes.Status304NotModified)
                : Results.Bytes(avatar.Content, avatar.ContentType);
        });

        account.MapPost("/avatar", async (HttpContext context, IAntiforgery antiforgery, ProfileService profiles) =>
        {
            if (context.Request.ContentLength > MaxUploadRequestBytes) return Redirect("too-large");
            IFormCollection form;
            try
            {
                form = await context.Request.ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = MaxUploadRequestBytes });
            }
            catch (InvalidDataException)
            {
                return Redirect("too-large");
            }

            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
            var file = form.Files.GetFile("picture");
            if (file is not { Length: > 0 }) return Redirect("missing");
            try
            {
                await using var stream = file.OpenReadStream();
                return Redirect(await profiles.SavePictureAsync(context.User, stream) switch
                {
                    PictureOutcome.Updated => "updated",
                    PictureOutcome.TooLarge => "too-large",
                    _ => "unsupported"
                });
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
        });

        account.MapPost("/avatar/preset", async (HttpContext context, IAntiforgery antiforgery, ProfileService profiles) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
            var key = (await context.Request.ReadFormAsync())["avatar"].ToString();
            try
            {
                if (!await profiles.ChooseAvatarAsync(context.User, key)) return Redirect("unknown");
                return Redirect(key.Length == 0 ? "initials" : "chosen");
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
        });

        account.MapPost("/avatar/remove", async (HttpContext context, IAntiforgery antiforgery, ProfileService profiles) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
            try
            {
                await profiles.RemovePictureAsync(context.User);
                return Redirect("removed");
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
        });
    }

    public static void MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        var notifications = app.MapGroup("/account/notifications").RequireAuthorization();

        // Polled by js/site.js to keep the bell, and an administrator's review counts, current between page loads.
        notifications.MapGet("/summary", async (HttpContext context, NotificationService service, ReviewQueue queue, TransportClock clock) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var summary = await service.GetSummaryAsync(context.User);
            var reviews = await queue.GetAsync(context.User);
            var now = clock.Now;
            return Results.Json(new
            {
                unread = summary.Unread,
                reviews = reviews is null ? null : new
                {
                    signups = reviews.Signups, routes = reviews.Routes, schedules = reviews.Schedules, trips = reviews.Trips,
                    buses = reviews.DriversWithoutBus
                },
                items = summary.Latest.Select(item => new
                {
                    id = item.Id,
                    title = item.Title,
                    body = item.Body,
                    kind = item.Kind,
                    read = item.IsRead,
                    ago = NotificationService.Ago(item.CreatedAt, now)
                })
            });
        });

        notifications.MapPost("/{id:long}/open", async (long id, HttpContext context, IAntiforgery antiforgery, NotificationService service) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
            try
            {
                return Results.LocalRedirect(await service.OpenAsync(context.User, id) ?? "/notifications");
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
        });

        notifications.MapPost("/read-all", async (HttpContext context, IAntiforgery antiforgery, NotificationService service) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
            try
            {
                await service.MarkAllReadAsync(context.User);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }

            var back = context.Request.Form["returnUrl"].ToString();
            return Results.LocalRedirect(IsLocal(back) ? back : "/notifications");
        });

        notifications.MapPost("/clear-read", async (HttpContext context, IAntiforgery antiforgery, NotificationService service) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
            try
            {
                await service.ClearReadAsync(context.User);
                return Results.LocalRedirect("/notifications?cleared=1");
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
        });
    }

    private static bool IsLocal(string url) =>
        url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) && !url.StartsWith("/\\", StringComparison.Ordinal);

    private static IResult Redirect(string outcome) => Results.LocalRedirect($"/profile?picture={outcome}");
}

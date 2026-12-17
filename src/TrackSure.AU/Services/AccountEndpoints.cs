using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;

namespace TrackSure.AU.Services;

/// <summary>Profile picture endpoints. Each acts only on the signed-in account.</summary>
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

    private static IResult Redirect(string outcome) => Results.LocalRedirect($"/profile?picture={outcome}");
}

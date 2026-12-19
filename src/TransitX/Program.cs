using Microsoft.AspNetCore.Antiforgery;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Components;
using TransitX.Data;
using TransitX.Models;
using TransitX.Services;

var provisionAdmin = args.Contains("--provision-admin", StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(arg => arg != "--provision-admin").ToArray());

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddDbContextFactory<ApplicationDbContext>((services, options) =>
{
    var connection = services.GetRequiredService<IConfiguration>().GetConnectionString("TransitX");
    options.UseNpgsql(string.IsNullOrWhiteSpace(connection) ? null : connection,
        postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", ApplicationDbContext.Schema));
});
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddClaimsPrincipalFactory<PortalClaimsFactory>();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/login";
    options.AccessDeniedPath = "/access-denied";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
});
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
    options.ValidationInterval = TimeSpan.FromMinutes(2));
builder.Services.AddAuthorization();
// Hosts such as Render replace the container's files on every restart, so there (DataProtection:KeyStore=Database)
// the keys live in the database. Elsewhere they stay in the machine's key store, so a login page can still say
// "temporarily unavailable" while the database is down. Read when options are built, so test settings apply.
builder.Services.AddDataProtection().SetApplicationName("TransitX");
builder.Services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(services =>
    new ConfigureOptions<KeyManagementOptions>(options =>
    {
        if (string.Equals(services.GetRequiredService<IConfiguration>()["DataProtection:KeyStore"], "Database", StringComparison.OrdinalIgnoreCase))
        {
            options.XmlRepository = new EntityFrameworkCoreXmlRepository<ApplicationDbContext>(
                services, services.GetRequiredService<ILoggerFactory>());
        }
    }));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        HttpMethods.IsPost(context.Request.Method) && context.Request.Path.StartsWithSegments("/signup", StringComparison.OrdinalIgnoreCase)
            ? RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), AutoReplenishment = true })
            : RateLimitPartition.GetNoLimiter("other"));
});
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<AuthenticationStateProvider, PortalAuthenticationStateProvider>();
builder.Services.AddScoped<PortalAccess>();
builder.Services.AddScoped<AccountProvisioning>();
builder.Services.AddScoped<RegistrationService>();
builder.Services.AddScoped<ProfileService>();
builder.Services.AddSingleton<AvatarImages>();
builder.Services.AddScoped<NotificationService>();
builder.Services.Configure<CampusOptions>(builder.Configuration.GetSection(CampusOptions.Section));
builder.Services.Configure<RoutingOptions>(builder.Configuration.GetSection(RoutingOptions.Section));
builder.Services.AddHttpClient<IRouteDirections, RoadDirections>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(8);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("TransitX/1.0 (campus transport portal)");
});
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<IPlaceSearch, NominatimPlaceSearch>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(8);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("TransitX/1.0 (campus transport portal)");
});
builder.Services.AddScoped<PlaceFinder>();
builder.Services.AddScoped<RouteMapService>();
builder.Services.AddScoped<AdminDashboardService>();
builder.Services.AddScoped<StudentManagement>();
builder.Services.AddScoped<DriverManagement>();
builder.Services.AddScoped<BusManagement>();
builder.Services.AddScoped<RouteManagement>();
builder.Services.AddScoped<ScheduleManagement>();
builder.Services.AddScoped<TripManagement>();
builder.Services.AddScoped<AttendanceService>();
builder.Services.AddSingleton(new TransportClock(TimeProvider.System,
    TimeZoneInfo.FindSystemTimeZoneById(builder.Configuration["Transport:TimeZone"] ?? "Asia/Karachi")));
builder.Services.AddScoped<RoleDashboardService>();
builder.Services.AddScoped<AnnouncementService>();
builder.Services.AddScoped<ReviewQueue>();
builder.Services.AddScoped<AttendanceExport>();

var app = builder.Build();

if (provisionAdmin)
{
    Environment.ExitCode = await AdministratorSetup.RunAsync(app.Services);
    return;
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

if (!app.Environment.IsDevelopment() || app.Configuration["HTTPS_PORT"] is not null)
{
    app.UseHttpsRedirection();
}
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.UseAntiforgery();

app.MapPost("/logout", async (HttpContext context, IAntiforgery antiforgery, SignInManager<ApplicationUser> signIn) =>
{
    if (!await antiforgery.IsRequestValidAsync(context))
    {
        return Results.BadRequest();
    }

    await signIn.SignOutAsync();
    return Results.LocalRedirect("/login");
}).RequireAuthorization();
// For the host's health check: answers without touching the database.
app.MapGet("/healthz", () => Results.Text("ok")).AllowAnonymous();
app.MapAccountEndpoints();
app.MapNotificationEndpoints();
app.MapExportEndpoints();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

public partial class Program { }

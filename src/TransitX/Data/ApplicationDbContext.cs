using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TransitX.Models;

namespace TransitX.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options), IDataProtectionKeyContext
{
    public const string Schema = "tracksure";

    /// <summary>Keys that protect sign-in cookies and form tokens, kept here so they survive restarts and redeploys.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<Student> Students => Set<Student>();
    public DbSet<Driver> Drivers => Set<Driver>();
    public DbSet<Bus> Buses => Set<Bus>();
    public DbSet<TransportRoute> Routes => Set<TransportRoute>();
    public DbSet<RouteStop> RouteStops => Set<RouteStop>();
    public DbSet<Schedule> Schedules => Set<Schedule>();
    public DbSet<Trip> Trips => Set<Trip>();
    public DbSet<TripStudent> TripStudents => Set<TripStudent>();
    public DbSet<Attendance> Attendance => Set<Attendance>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<RegistrationRequest> RegistrationRequests => Set<RegistrationRequest>();
    public DbSet<ProfilePicture> ProfilePictures => Set<ProfilePicture>();
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.HasDefaultSchema(Schema);
        model.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
    }
}

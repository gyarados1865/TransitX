using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TrackSure.AU.Models;

namespace TrackSure.AU.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public const string Schema = "tracksure";

    public DbSet<Student> Students => Set<Student>();
    public DbSet<Driver> Drivers => Set<Driver>();
    public DbSet<Bus> Buses => Set<Bus>();
    public DbSet<TransportRoute> Routes => Set<TransportRoute>();
    public DbSet<RouteStop> RouteStops => Set<RouteStop>();
    public DbSet<Schedule> Schedules => Set<Schedule>();
    public DbSet<Trip> Trips => Set<Trip>();
    public DbSet<TripStudent> TripStudents => Set<TripStudent>();
    public DbSet<Attendance> Attendance => Set<Attendance>();
    public DbSet<RegistrationRequest> RegistrationRequests => Set<RegistrationRequest>();
    public DbSet<ProfilePicture> ProfilePictures => Set<ProfilePicture>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.HasDefaultSchema(Schema);
        model.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
    }
}

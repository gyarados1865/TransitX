using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using TransitX.Data;
using TransitX.Models;
using Xunit;

namespace TransitX.Tests;

public sealed class PostgresTests
{
    [DatabaseFact]
    public async Task BusRoundTripsThroughPostgreSql()
    {
        await using var db = CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var bus = new Bus
        {
            RegistrationNumber = Guid.NewGuid().ToString("N"),
            Model = "Integration test bus",
            Capacity = 40
        };
        db.Buses.Add(bus);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var saved = await db.Buses.SingleAsync(item => item.Id == bus.Id);
        Assert.Equal(40, saved.Capacity);
        saved.Capacity = 42;
        await db.SaveChangesAsync();
        Assert.Equal(42, await db.Buses.Where(item => item.Id == bus.Id)
            .Select(item => item.Capacity).SingleAsync());

        db.Buses.Remove(saved);
        await db.SaveChangesAsync();
        Assert.False(await db.Buses.AnyAsync(item => item.Id == bus.Id));
    }

    [DatabaseFact]
    public async Task PostgreSqlRejectsNonPositiveBusCapacity()
    {
        await using var db = CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.Buses.Add(new Bus
        {
            RegistrationNumber = Guid.NewGuid().ToString("N"),
            Model = "Integration test bus",
            Capacity = 0
        });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var postgres = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, postgres.SqlState);
        Assert.Equal("CK_Buses_Capacity", postgres.ConstraintName);
    }

    private static ApplicationDbContext CreateContext()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<ApplicationDbContext>()
            .AddEnvironmentVariables()
            .Build();
        var connection = configuration.GetConnectionString("TransitX")
            ?? throw new InvalidOperationException("Configure ConnectionStrings:TransitX for the development database.");
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(connection).Options;
        return new ApplicationDbContext(options);
    }
}

public sealed class DatabaseFactAttribute : FactAttribute
{
    public DatabaseFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("TRANSITX_RUN_DATABASE_TESTS") != "1")
        {
            Skip = "Set TRANSITX_RUN_DATABASE_TESTS=1 to run against the dedicated development database.";
        }
    }
}

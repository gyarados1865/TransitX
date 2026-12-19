using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TransitX.Authorization;
using TransitX.Data;
using TransitX.Models;
using TransitX.ViewModels;

namespace TransitX.Services;

public static class AdministratorSetup
{
    public static async Task<int> RunAsync(IServiceProvider services)
    {
        if (Console.IsInputRedirected)
        {
            Console.Error.WriteLine("Administrator setup requires an interactive terminal.");
            return 1;
        }

        Console.Write("Administrator full name: ");
        var fullName = Console.ReadLine()?.Trim() ?? "";
        Console.Write("Administrator email: ");
        var email = Console.ReadLine()?.Trim() ?? "";
        var nameErrors = InputValidation.GetErrors(new ProfileInput { FullName = fullName });
        if (nameErrors.Count > 0 || email.Length is 0 or > 256 || !new EmailAddressAttribute().IsValid(email))
        {
            Console.Error.WriteLine("Enter a name with at least 3 letters (letters and spaces only) and a valid email address.");
            return 1;
        }

        var password = ReadPassword("Password: ");
        if (password != ReadPassword("Confirm password: "))
        {
            Console.Error.WriteLine("The passwords did not match.");
            return 1;
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(467121861743658967)");

        foreach (var role in new[] { PortalRoles.Admin, PortalRoles.Driver, PortalRoles.Student })
        {
            if (await roles.RoleExistsAsync(role))
            {
                continue;
            }

            if (!Report(await roles.CreateAsync(new IdentityRole(role))))
            {
                return 1;
            }
        }

        if ((await users.GetUsersInRoleAsync(PortalRoles.Admin)).Count > 0)
        {
            Console.Error.WriteLine("An administrator already exists.");
            return 1;
        }

        var admin = new ApplicationUser { FullName = fullName, UserName = email, Email = email };
        if (!Report(await users.CreateAsync(admin, password)) ||
            !Report(await users.AddToRoleAsync(admin, PortalRoles.Admin)))
        {
            return 1;
        }

        await transaction.CommitAsync();
        Console.WriteLine("Administrator created.");
        return 0;
    }

    private static bool Report(IdentityResult result)
    {
        foreach (var error in result.Errors)
        {
            Console.Error.WriteLine(error.Description);
        }

        return result.Succeeded;
    }

    private static string ReadPassword(string prompt)
    {
        Console.Write(prompt);
        var password = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return password.ToString();
            }

            if (key.Key == ConsoleKey.Backspace && password.Length > 0)
            {
                password.Length--;
            }
            else if (!char.IsControl(key.KeyChar) && password.Length < 128)
            {
                password.Append(key.KeyChar);
            }
        }
    }
}

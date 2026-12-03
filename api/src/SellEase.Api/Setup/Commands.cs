using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SellEase.Api.Auth;
using SellEase.Api.Common;
using SellEase.Api.Data;
using SellEase.Api.Domain;

namespace SellEase.Api.Setup;

/// <summary>
/// One-off tasks run from the command line instead of starting the web server:
///   migrate                         apply database changes and reference data
///   seed-dev                        sample staff accounts + demo data (Development only)
///   load-demo                       demo customers, factories and designs, no staff (Development or Staging)
///   wipe-staging                    delete everything and start again with only the basics (Staging only)
///   create-admin USERNAME "NAME"    create an Admin; the password is typed in, never passed as an argument
///   reset-password USERNAME         set a new password for any sign-in (typed in), unlock it and switch it back on
/// </summary>
public static class Commands
{
    public static bool IsCommand(string[] args) =>
        args.Length > 0 && args[0] is "migrate" or "seed-dev" or "load-demo" or "wipe-staging" or "create-admin" or "reset-password";

    public static async Task<int> RunAsync(WebApplication app, string[] args)
    {
        using var scope = app.Services.CreateScope();
        var services = scope.ServiceProvider;

        switch (args[0])
        {
            case "migrate":
                await DatabaseSetup.RunAsync(services);
                Console.WriteLine("Database is up to date.");
                return 0;

            case "seed-dev":
                if (!app.Environment.IsDevelopment())
                {
                    Console.Error.WriteLine("seed-dev only runs in Development.");
                    return 1;
                }
                await DatabaseSetup.RunAsync(services);
                await DevSeed.RunAsync(services, app.Configuration);
                Console.WriteLine("Sample staff, customers, factories and designs are ready (password in appsettings.Development.json).");
                return 0;

            case "load-demo":
                if (!DemoData.IsAllowed(app.Environment))
                {
                    Console.Error.WriteLine($"load-demo is not allowed here ({app.Environment.EnvironmentName}). Only on staging or a developer's computer.");
                    return 1;
                }
                await DatabaseSetup.RunAsync(services);
                await DemoData.RunAsync(services.GetRequiredService<AppDbContext>(), services.GetRequiredService<SellEase.Api.Common.NumberSequences>());
                Console.WriteLine("Demo customers, factories and designs are loaded (no staff accounts).");
                return 0;

            case "wipe-staging":
                if (!app.Environment.IsStaging())
                {
                    Console.Error.WriteLine($"wipe-staging only runs on staging (this is {app.Environment.EnvironmentName}). Nothing was changed.");
                    return 1;
                }
                var db = services.GetRequiredService<AppDbContext>();
                await db.Database.EnsureDeletedAsync();
                await DatabaseSetup.RunAsync(services);
                Console.WriteLine("Staging is wiped and back to the basics. Create the Admin account again with create-admin.");
                return 0;

            case "create-admin" when args.Length >= 3:
                return await CreateAdminAsync(services, args[1], args[2]);

            case "reset-password" when args.Length >= 2:
            {
                var password = ReadHidden("New password: ");
                if (password != ReadHidden("Type it again: "))
                {
                    Console.Error.WriteLine("The passwords do not match.");
                    return 1;
                }
                var problem = await ResetPasswordAsync(services, args[1], password);
                if (problem is not null)
                {
                    Console.Error.WriteLine(problem);
                    return 1;
                }
                Console.WriteLine($"Password changed for '{UserNames.Normalize(args[1])}'. It is unlocked and switched on.");
                return 0;
            }

            default:
                Console.Error.WriteLine("Usage: create-admin USERNAME \"FULL NAME\"  or  reset-password USERNAME");
                return 1;
        }
    }

    private static async Task<int> CreateAdminAsync(IServiceProvider services, string userName, string fullName)
    {
        var password = ReadHidden("Password: ");
        if (password != ReadHidden("Type it again: "))
        {
            Console.Error.WriteLine("The passwords do not match.");
            return 1;
        }

        var db = services.GetRequiredService<AppDbContext>();
        var users = services.GetRequiredService<UserManager<AppUser>>();
        var branch = await db.Branches.OrderBy(b => b.Code).FirstAsync();
        var user = new AppUser { UserName = UserNames.Normalize(userName), FullName = fullName, BranchId = branch.Id };

        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) Console.Error.WriteLine(e.Description);
            return 1;
        }
        await users.AddToRoleAsync(user, Roles.Admin);
        Console.WriteLine($"Admin '{user.UserName}' created.");
        return 0;
    }

    /// <summary>
    /// Sets a new password for a sign-in, clears any lock-out from wrong passwords and switches it back on.
    /// Returns what went wrong, or null when it worked. Used when nobody can sign in to reset it on the Staff page.
    /// </summary>
    public static async Task<string?> ResetPasswordAsync(IServiceProvider services, string userName, string password)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var users = services.GetRequiredService<UserManager<AppUser>>();
        var audit = services.GetRequiredService<AuditLog>();
        var user = await users.FindByNameAsync(UserNames.Normalize(userName));
        if (user is null) return $"There is no sign-in with the username '{UserNames.Normalize(userName)}'.";

        var token = await users.GeneratePasswordResetTokenAsync(user);
        var reset = await users.ResetPasswordAsync(user, token, password);
        if (!reset.Succeeded) return string.Join(Environment.NewLine, reset.Errors.Select(e => e.Description));

        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);
        if (!user.IsActive)
        {
            user.IsActive = true;
            await users.UpdateAsync(user);
        }
        audit.Record("PasswordReset", nameof(AppUser), user.Id.ToString());
        await db.SaveChangesAsync();
        return null;
    }

    private static string ReadHidden(string prompt)
    {
        Console.Write(prompt);
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";

        var text = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace) { if (text.Length > 0) text.Length--; }
            else if (!char.IsControl(key.KeyChar)) text.Append(key.KeyChar);
        }
        Console.WriteLine();
        return text.ToString();
    }
}

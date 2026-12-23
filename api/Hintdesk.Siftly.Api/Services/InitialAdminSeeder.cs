using Hintdesk.Siftly.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Services;

public static class InitialAdminSeeder
{
    private static readonly string[] Roles = ["Admin", "User"];

    public static async Task SeedAsync(
        IServiceProvider services,
        IConfiguration configuration)
    {
        var username = configuration["InitialAdmin:Username"];
        var email = configuration["InitialAdmin:Email"];
        var password = configuration["InitialAdmin:Password"];
        var identity = !string.IsNullOrWhiteSpace(username) ? username : email;
        var hasIdentity = !string.IsNullOrWhiteSpace(identity);
        var hasPassword = !string.IsNullOrWhiteSpace(password);

        if (hasIdentity != hasPassword)
        {
            throw new InvalidOperationException(
                "InitialAdmin:Username (or InitialAdmin:Email) and InitialAdmin:Password must be configured together.");
        }

        if (!hasIdentity)
        {
            return;
        }

        await using var scope = services.CreateAsyncScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in Roles)
        {
            if (await roleManager.RoleExistsAsync(role))
            {
                continue;
            }

            var roleResult = await roleManager.CreateAsync(new IdentityRole(role));
            EnsureSucceeded(roleResult, $"Could not create the '{role}' role.");
        }

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await userManager.FindByNameAsync(identity!);
        if (admin is null)
        {
            admin = new ApplicationUser
            {
                UserName = identity,
                Email = email,
                EmailConfirmed = !string.IsNullOrWhiteSpace(email),
                DisplayName = "Administrator",
            };
            var createResult = await userManager.CreateAsync(admin, password!);
            EnsureSucceeded(createResult, "Could not create the initial Admin account.");
        }

        if (!await userManager.IsInRoleAsync(admin, "Admin"))
        {
            var assignmentResult = await userManager.AddToRoleAsync(admin, "Admin");
            EnsureSucceeded(assignmentResult, "Could not assign the initial Admin role.");
        }

        if (await userManager.IsInRoleAsync(admin, "User"))
        {
            var removalResult = await userManager.RemoveFromRoleAsync(admin, "User");
            EnsureSucceeded(removalResult, "Could not remove the User role from the initial Admin account.");
        }
    }

    private static void EnsureSucceeded(IdentityResult result, string message)
    {
        if (!result.Succeeded)
        {
            var errors = string.Join(", ", result.Errors.Select(error => error.Code));
            throw new InvalidOperationException($"{message} Identity errors: {errors}");
        }
    }
}

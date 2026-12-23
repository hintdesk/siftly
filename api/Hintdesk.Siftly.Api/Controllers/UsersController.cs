using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/admin/users")]
public sealed class UsersController(
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole> roleManager) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AdminUserResponse>>> GetUsers()
    {
        var users = await userManager.Users
            .OrderBy(user => user.UserName)
            .Select(user => new AdminUserResponse(
                user.Id,
                user.UserName ?? string.Empty,
                user.DisplayName))
            .ToListAsync();

        return Ok(users);
    }

    [HttpPost]
    public async Task<ActionResult<AdminUserResponse>> CreateUser(CreateUserRequest request)
    {
        var username = request.Username.Trim();
        if (await userManager.FindByNameAsync(username) is not null)
        {
            return Conflict(new { error = "An account with this username already exists." });
        }

        var user = new ApplicationUser
        {
            UserName = username,
            DisplayName = request.DisplayName.Trim(),
        };
        var createResult = await userManager.CreateAsync(user, request.Password);
        if (!createResult.Succeeded)
        {
            if (createResult.Errors.Any(error => error.Code == "DuplicateUserName"))
            {
                return Conflict(new { error = "An account with this username already exists." });
            }

            return BadRequest(new
            {
                errors = createResult.Errors.Select(error => error.Description),
            });
        }

        if (!await roleManager.RoleExistsAsync("User"))
        {
            var deleteResult = await userManager.DeleteAsync(user);
            if (!deleteResult.Succeeded)
            {
                throw new InvalidOperationException(
                    "The account was created but could not be removed after the User role was missing.");
            }

            return Problem(
                "The User role has not been initialized.",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        var roleResult = await userManager.AddToRoleAsync(user, "User");
        if (!roleResult.Succeeded)
        {
            var deleteResult = await userManager.DeleteAsync(user);
            if (!deleteResult.Succeeded)
            {
                throw new InvalidOperationException(
                    "The account was created but could not be removed after role assignment failed.");
            }

            return BadRequest(new
            {
                errors = roleResult.Errors.Select(error => error.Description),
            });
        }

        var response = new AdminUserResponse(user.Id, user.UserName!, user.DisplayName);
        return CreatedAtAction(nameof(GetUsers), routeValues: null, value: response);
    }
}

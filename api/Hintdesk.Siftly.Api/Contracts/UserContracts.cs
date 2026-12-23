using System.ComponentModel.DataAnnotations;

namespace Hintdesk.Siftly.Api.Contracts;

public sealed record CreateUserRequest(
    [param: Required, StringLength(256, MinimumLength = 1)] string Username,
    [param: Required, StringLength(120, MinimumLength = 1)] string DisplayName,
    [param: Required, MinLength(12)] string Password);

public sealed record AdminUserResponse(string Id, string Username, string DisplayName);

using System.ComponentModel.DataAnnotations;

namespace Hintdesk.Siftly.Api.Contracts;

public sealed record LoginRequest(
    [param: Required] string Username,
    [param: Required] string Password);

public sealed record ChangePasswordRequest(
    [param: Required] string CurrentPassword,
    [param: Required, MinLength(12)] string NewPassword);

public sealed record AuthenticatedUserResponse(
    string Id,
    string Username,
    string DisplayName,
    IReadOnlyList<string> Roles);

public sealed record AntiforgeryResponse(string RequestToken);

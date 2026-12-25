using System.ComponentModel.DataAnnotations;

namespace Hintdesk.Siftly.Api.Contracts;

public sealed record UpdateFoundrySettingsRequest(
    [param: Required, StringLength(2048)] string Endpoint,
    [param: Required, StringLength(128)] string DeploymentName,
    [param: StringLength(4096)] string? ApiKey);

public sealed record FoundrySettingsResponse(
    string? Endpoint,
    string? DeploymentName,
    bool HasApiKey);

public sealed record TestFoundryConnectionRequest(
    [param: Required, StringLength(2048)] string Endpoint,
    [param: Required, StringLength(128)] string DeploymentName,
    [param: StringLength(4096)] string? ApiKey);

public sealed record TestFoundryConnectionResponse(string Model);

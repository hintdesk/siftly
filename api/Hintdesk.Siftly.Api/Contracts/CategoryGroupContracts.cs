using System.ComponentModel.DataAnnotations;

namespace Hintdesk.Siftly.Api.Contracts;

public sealed record CategoryGroupRequest(
    [param: Required, StringLength(120, MinimumLength = 1)] string Name);

public sealed record CategoryRequest(
    [param: Required, StringLength(120, MinimumLength = 1)] string Name,
    [param: StringLength(500)] string? Description);

public sealed record CategoryGroupResponse(
    Guid Id,
    string Name,
    DateTimeOffset CreatedAt,
    IReadOnlyList<CategoryResponse> Categories,
    IReadOnlyList<Guid> MailboxIds);

public sealed record CategoryResponse(Guid Id, string Name, string? Description);

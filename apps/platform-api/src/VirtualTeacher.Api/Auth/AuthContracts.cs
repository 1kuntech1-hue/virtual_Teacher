using System.ComponentModel.DataAnnotations;
namespace VirtualTeacher.Api.Auth;
public sealed record RegisterRequest(
    [property: Required, EmailAddress, MaxLength(256)] string Email,
    [property: Required, MinLength(10), MaxLength(128)] string Password,
    [property: Required, MinLength(2), MaxLength(120)] string DisplayName,
    [property: Required, MinLength(2), MaxLength(120)] string TenantName,
    [property: Required, RegularExpression("^[a-z0-9](?:[a-z0-9-]{1,58}[a-z0-9])$")] string TenantSlug);
public sealed record LoginRequest(
    [property: Required, EmailAddress, MaxLength(256)] string Email,
    [property: Required, MinLength(1), MaxLength(128)] string Password,
    bool RememberMe = false);
public sealed record AuthUserResponse(Guid Id, string Email, string DisplayName);
public sealed record TenantSummaryResponse(Guid Id, string Name, string Slug, string Role);
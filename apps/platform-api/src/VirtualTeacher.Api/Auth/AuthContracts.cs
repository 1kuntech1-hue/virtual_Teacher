using System.ComponentModel.DataAnnotations;
namespace VirtualTeacher.Api.Auth;
public sealed record RegisterRequest(
    [property: Required, EmailAddress, MaxLength(256)] string Email,
    [property: Required, MinLength(10), MaxLength(128)] string Password,
    [property: Required, MinLength(2), MaxLength(120)] string DisplayName,
    [property: MaxLength(32)] string? PhoneNumber = null,
    bool RequestTeacherAccess = false);
public sealed record LoginRequest(
    [property: Required, EmailAddress, MaxLength(256)] string Email,
    [property: Required, MinLength(1), MaxLength(128)] string Password,
    bool RememberMe = false);
public sealed record AuthMembershipResponse(Guid TenantId, string TenantName, string Role);
public sealed record AuthUserResponse(Guid Id, string Email, string DisplayName, string Role,
    IReadOnlyList<AuthMembershipResponse> Memberships);

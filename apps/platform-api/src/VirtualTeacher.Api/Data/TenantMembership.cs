namespace VirtualTeacher.Api.Data;

public sealed class TenantMembership
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = TenantRoles.Student;
    public DateTimeOffset JoinedAtUtc { get; set; }
    public Tenant Tenant { get; set; } = null!;
}

public static class TenantRoles
{
    public const string Owner = "Owner";
    public const string Admin = "Admin";
    public const string Teacher = "Teacher";
    public const string Student = "Student";
    public const string Reviewer = "Reviewer";

    public static bool IsValid(string? role) =>
        role is Owner or Admin or Teacher or Student or Reviewer;

    public static bool CanAssign(string? actorRole, string targetRole) =>
        actorRole switch
        {
            Owner => targetRole is Admin or Teacher or Student or Reviewer,
            Admin => targetRole is Teacher or Student or Reviewer,
            _ => false
        };
}

public static class PlatformRoles
{
    public const string Administrator = "PlatformAdministrator";
    public const string Support = "PlatformSupport";
}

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
}
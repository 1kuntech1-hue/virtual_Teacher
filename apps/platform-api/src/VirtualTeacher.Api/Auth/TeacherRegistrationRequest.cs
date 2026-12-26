namespace VirtualTeacher.Api.Auth;

public sealed class TeacherRegistrationRequest
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string PhoneNumber { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending";
    public Guid? TenantId { get; set; }
    public string? VerifiedByName { get; set; }
    public DateTimeOffset RequestedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReviewedAtUtc { get; set; }
}

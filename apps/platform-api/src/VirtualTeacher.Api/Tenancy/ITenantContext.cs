namespace VirtualTeacher.Api.Tenancy;
public interface ITenantContext { Guid? TenantId { get; } string? Role { get; } void Set(Guid tenantId, string role); }
public sealed class TenantContext : ITenantContext
{
    public Guid? TenantId { get; private set; }
    public string? Role { get; private set; }
    public void Set(Guid tenantId, string role) { TenantId = tenantId; Role = role; }
}
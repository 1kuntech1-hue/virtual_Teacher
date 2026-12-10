namespace VirtualTeacher.Api.Data;
public sealed class Tenant
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public ICollection<TenantMembership> Memberships { get; set; } = new List<TenantMembership>();
}
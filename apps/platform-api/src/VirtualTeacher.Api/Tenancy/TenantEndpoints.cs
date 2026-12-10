using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Data;
namespace VirtualTeacher.Api.Tenancy;
public static class TenantEndpoints
{
    public static async Task<IResult> ListMine(HttpContext http, ApplicationDbContext db, CancellationToken ct)
    {
        var userId = Guid.Parse(http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
        var memberships = await db.TenantMemberships.AsNoTracking().Where(x => x.UserId == userId)
            .Select(x => new { x.Tenant.Id, x.Tenant.Name, x.Tenant.Slug, x.Role }).ToListAsync(ct);
        return Results.Ok(memberships);
    }
    public static IResult GetCurrent(ITenantContext tenant) => Results.Ok(new { tenantId = tenant.TenantId, role = tenant.Role });
    public static async Task<IResult> ListResources(ApplicationDbContext db, CancellationToken ct)
    {
        var resources = await db.TenantResources.AsNoTracking().OrderBy(x => x.Name)
            .Select(x => new { x.Id, x.Name, x.CreatedAtUtc }).ToListAsync(ct);
        return Results.Ok(resources);
    }
    public static async Task<IResult> CreateResource(CreateTenantResourceRequest request, ApplicationDbContext db, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 160)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["Name is required and must be at most 160 characters."] });
        var resource = new TenantResource { Id = Guid.NewGuid(), Name = request.Name.Trim(), CreatedAtUtc = DateTimeOffset.UtcNow };
        db.TenantResources.Add(resource);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/tenant/resources/{resource.Id}", new { resource.Id, resource.Name, resource.CreatedAtUtc });
    }
}
public sealed record CreateTenantResourceRequest(string Name);
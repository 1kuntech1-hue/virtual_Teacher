using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Tenancy;
namespace VirtualTeacher.Api.Middleware;
public sealed class TenantResolutionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, ApplicationDbContext db, ITenantContext tenant)
    {
        var header = context.Request.Headers["X-Tenant-Id"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(header)) { await next(context); return; }
        if (!Guid.TryParse(header, out var tenantId))
        {
            context.Response.StatusCode = 400;
            await context.Response.WriteAsJsonAsync(new { error = "X-Tenant-Id must be a valid UUID." });
            return;
        }
        if (context.User.Identity?.IsAuthenticated != true) { context.Response.StatusCode = 401; return; }
        if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        { context.Response.StatusCode = 401; return; }
        var membership = await db.TenantMemberships.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.UserId == userId)
            .Select(x => new { x.Role }).SingleOrDefaultAsync(context.RequestAborted);
        if (membership is null)
        {
            context.Response.StatusCode = 403;
            await context.Response.WriteAsJsonAsync(new { error = "You are not a member of this institution." });
            return;
        }
        tenant.Set(tenantId, membership.Role);
        await next(context);
    }
}
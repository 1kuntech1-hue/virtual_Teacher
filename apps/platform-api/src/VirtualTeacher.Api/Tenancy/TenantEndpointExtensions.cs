using VirtualTeacher.Api.Data;

namespace VirtualTeacher.Api.Tenancy;

public static class TenantEndpointExtensions
{
    public static RouteHandlerBuilder RequireTenant(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var tenant = context.HttpContext.RequestServices.GetRequiredService<ITenantContext>();
            return tenant.TenantId is null
                ? Results.BadRequest(new { error = "Select an institution using the X-Tenant-Id header." })
                : await next(context);
        });

    public static RouteHandlerBuilder RequireTenantRole(
        this RouteHandlerBuilder builder,
        params string[] allowedRoles) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var tenant = context.HttpContext.RequestServices.GetRequiredService<ITenantContext>();
            if (tenant.TenantId is null)
                return Results.BadRequest(new { error = "Select an institution using the X-Tenant-Id header." });

            if (tenant.Role is null || !allowedRoles.Contains(tenant.Role, StringComparer.Ordinal))
                return Results.Json(new { error = "Your institution role does not allow this action." }, statusCode: StatusCodes.Status403Forbidden);

            return await next(context);
        });
}

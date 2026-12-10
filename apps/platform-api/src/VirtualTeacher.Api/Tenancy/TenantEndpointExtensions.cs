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
}
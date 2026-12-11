using Microsoft.AspNetCore.Antiforgery;
namespace VirtualTeacher.Api.Middleware;
public sealed class AntiforgeryValidationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IAntiforgery antiforgery)
    {
        var isApi = context.Request.Path.StartsWithSegments("/api/v1");
        var isUnsafe = HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method) ||
                       HttpMethods.IsPatch(context.Request.Method) || HttpMethods.IsDelete(context.Request.Method);
        if (!isApi || !isUnsafe) { await next(context); return; }
        try { await antiforgery.ValidateRequestAsync(context); }
        catch (AntiforgeryValidationException)
        {
            context.Response.StatusCode = 400;
            await context.Response.WriteAsJsonAsync(new { error = "Antiforgery validation failed. Fetch a fresh token from GET /api/v1/auth/csrf." });
            return;
        }
        await next(context);
    }
}
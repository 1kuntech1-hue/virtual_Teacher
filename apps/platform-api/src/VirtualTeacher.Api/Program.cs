using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Auth;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Middleware;
using VirtualTeacher.Api.Tenancy;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("ConnectionStrings:DefaultConnection is required. Use .NET user-secrets or an environment variable.");

builder.Services.AddScoped<ITenantContext, TenantContext>();
builder.Services.AddDbContext<ApplicationDbContext>(options => options.UseMySQL(connectionString));
builder.Services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Password.RequiredLength = 10;
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireNonAlphanumeric = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.SignIn.RequireConfirmedEmail = false; // Turn on after email verification is implemented.
})
.AddEntityFrameworkStores<ApplicationDbContext>()
.AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = builder.Environment.IsDevelopment() ? "VirtualTeacher.Auth" : "__Host-VirtualTeacher.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.Cookie.Path = "/";
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; };
    options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
});
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")
        ? "VirtualTeacher.Csrf"
        : "__Host-VirtualTeacher.Csrf";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy =
        builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
});
builder.Services.AddCors(options => options.AddPolicy("WebClient", policy =>
    policy.WithOrigins(builder.Configuration["WebClient:Origin"] ?? "http://localhost:3000")
        .AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
});

var app = builder.Build();
app.UseExceptionHandler();
app.UseCors("WebClient");
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<TenantResolutionMiddleware>();
app.UseMiddleware<AntiforgeryValidationMiddleware>();
app.UseAuthorization();

// Development convenience only. Production schema changes must use reviewed EF migrations.
if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreatedAsync();
}

app.MapHealthChecks("/health/live");
app.MapGet("/health/ready", async (ApplicationDbContext db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct)
        ? Results.Ok(new { status = "ready", service = "platform-api" })
        : Results.Problem("Database is unavailable.", statusCode: 503));

var auth = app.MapGroup("/api/v1/auth");
auth.MapGet("/csrf", (IAntiforgery antiforgery, HttpContext context) =>
{
    var tokens = antiforgery.GetAndStoreTokens(context);
    return Results.Ok(new { requestToken = tokens.RequestToken });
}).AllowAnonymous();
auth.MapPost("/register", AuthEndpoints.Register).AllowAnonymous().RequireRateLimiting("auth");
auth.MapPost("/login", AuthEndpoints.Login).AllowAnonymous().RequireRateLimiting("auth");
auth.MapPost("/logout", AuthEndpoints.Logout).RequireAuthorization().RequireRateLimiting("auth");

var api = app.MapGroup("/api/v1").RequireAuthorization();
api.MapGet("/me", AuthEndpoints.Me);
api.MapGet("/tenants", TenantEndpoints.ListMine);
api.MapGet("/tenant/context", TenantEndpoints.GetCurrent).RequireTenant();

var courses = api.MapGroup("/tenant/courses");
courses.MapGet("", LmsCourseEndpoints.ListCourses).RequireTenant();
courses.MapPost("", LmsCourseEndpoints.CreateCourse)
    .RequireTenant()
    .RequireTenantRole(TenantRoles.Owner, TenantRoles.Admin);
courses.MapGet("/{courseId:guid}", LmsCourseEndpoints.GetCourse).RequireTenant();
api.MapGet("/tenant/resources", TenantEndpoints.ListResources).RequireTenant();
api.MapPost("/tenant/resources", TenantEndpoints.CreateResource)
    .RequireTenant()
    .RequireTenantRole(TenantRoles.Owner, TenantRoles.Admin);

api.MapGet("/tenant/members", TenantEndpoints.ListMembers)
    .RequireTenant()
    .RequireTenantRole(TenantRoles.Owner, TenantRoles.Admin);
api.MapPost("/tenant/members", TenantEndpoints.AddMember)
    .RequireTenant()
    .RequireTenantRole(TenantRoles.Owner, TenantRoles.Admin);

api.MapPut("/tenant/members/{userId:guid}/role", TenantEndpoints.UpdateMemberRole)
    .RequireTenant()
    .RequireTenantRole(TenantRoles.Owner, TenantRoles.Admin);

app.Run();
public partial class Program { }

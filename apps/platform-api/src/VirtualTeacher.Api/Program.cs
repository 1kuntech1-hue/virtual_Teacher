using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Auth;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Middleware;
using VirtualTeacher.Api.Tenancy;
using VirtualTeacher.Api.Support;
using VirtualTeacher.Api.Lms;
using VirtualTeacher.Api.Platform;
using VirtualTeacher.Api.Avatar;
using Microsoft.AspNetCore.Http.Features;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = 105L * 1024 * 1024);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 110L * 1024 * 1024);
builder.Services.AddSingleton<ICourseOutlineGenerator, TemplateCourseOutlineGenerator>();
builder.Services.AddHttpClient<IAiCourseOutlineGenerator, OllamaCourseOutlineGenerator>(client =>
{
    var aiApiBaseUrl = builder.Configuration["AiApi:BaseUrl"] ?? "http://127.0.0.1:8001/";
    client.BaseAddress = new Uri(aiApiBaseUrl.EndsWith('/') ? aiApiBaseUrl : aiApiBaseUrl + "/");
    client.Timeout = TimeSpan.FromMinutes(4);
});
builder.Services.AddHttpClient("ai-api", client =>
{
    var aiApiBaseUrl = builder.Configuration["AiApi:BaseUrl"] ?? "http://127.0.0.1:8001/";
    client.BaseAddress = new Uri(aiApiBaseUrl.EndsWith('/') ? aiApiBaseUrl : aiApiBaseUrl + "/");
    client.Timeout = TimeSpan.FromMinutes(66);
});
builder.Services.AddScoped<SmtpEmailSender>();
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
var webClientOrigins = builder.Configuration.GetSection("WebClient:Origins").Get<string[]>()
    ?? [builder.Configuration["WebClient:Origin"] ?? "http://localhost:3000"];
if (builder.Environment.IsDevelopment())
{
    // Next.js may choose 3001 when 3000 is already occupied. Keep this
    // development-only and explicit; never combine wildcard origins with cookies.
    webClientOrigins = webClientOrigins.Concat(new[]
    {
        "http://localhost:3000", "http://localhost:3001",
        "http://127.0.0.1:3000", "http://127.0.0.1:3001"
    }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}
builder.Services.AddCors(options => options.AddPolicy("WebClient", policy =>
    policy.WithOrigins(webClientOrigins)
        .AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
    options.AddPolicy("ai-generation", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(5), QueueLimit = 0, AutoReplenishment = true }));
    options.AddPolicy("public-support", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(10), QueueLimit = 0, AutoReplenishment = true }));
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
    var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database;
    await database.EnsureCreatedAsync();
    // EnsureCreated does not evolve an existing schema; create this additive table explicitly.
    await database.ExecuteSqlRawAsync("""
        CREATE TABLE IF NOT EXISTS SupportTickets (
            Id CHAR(36) NOT NULL PRIMARY KEY,
            Name VARCHAR(120) NOT NULL,
            Email VARCHAR(256) NOT NULL,
            Subject VARCHAR(160) NOT NULL,
            Message VARCHAR(5000) NOT NULL,
            Status VARCHAR(20) NOT NULL DEFAULT 'Open',
            CreatedAtUtc DATETIME(6) NOT NULL,
            INDEX IX_SupportTickets_Email_CreatedAtUtc (Email, CreatedAtUtc),
            INDEX IX_SupportTickets_Status_CreatedAtUtc (Status, CreatedAtUtc)
        ) CHARACTER SET utf8mb4;
        """);

    // Teacher avatar data is additive. Keep it outside the public web root and
    // use explicit CREATE TABLE statements for existing development databases,
    // because EnsureCreated does not evolve an existing schema.
    await database.ExecuteSqlRawAsync("""
        CREATE TABLE IF NOT EXISTS TeacherRegistrationRequests (
            Id CHAR(36) NOT NULL PRIMARY KEY,
            UserId CHAR(36) NOT NULL,
            PhoneNumber VARCHAR(32) NOT NULL,
            Status VARCHAR(24) NOT NULL DEFAULT 'Pending',
            TenantId CHAR(36) NULL,
            VerifiedByName VARCHAR(120) NULL,
            RequestedAtUtc DATETIME(6) NOT NULL,
            ReviewedAtUtc DATETIME(6) NULL,
            INDEX IX_TeacherRegistrationRequests_UserId_Status (UserId, Status),
            INDEX IX_TeacherRegistrationRequests_Status_RequestedAtUtc (Status, RequestedAtUtc),
            CONSTRAINT FK_TeacherRegistrationRequests_AspNetUsers_UserId
                FOREIGN KEY (UserId) REFERENCES AspNetUsers (Id) ON DELETE CASCADE
        ) CHARACTER SET utf8mb4;

        CREATE TABLE IF NOT EXISTS TeacherAvatarProfiles (
            Id CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL PRIMARY KEY,
            UserId CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL,
            DisplayName VARCHAR(120) NOT NULL,
            TeachingLanguage VARCHAR(40) NOT NULL,
            Status VARCHAR(32) NOT NULL,
            ConsentVersion VARCHAR(80) NULL,
            ConsentGrantedAtUtc DATETIME(6) NULL,
            ConsentRevokedAtUtc DATETIME(6) NULL,
            CreatedAtUtc DATETIME(6) NOT NULL,
            UpdatedAtUtc DATETIME(6) NOT NULL,
            UNIQUE INDEX IX_TeacherAvatarProfiles_UserId (UserId)
        ) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;

        CREATE TABLE IF NOT EXISTS TeacherAvatarConsentEvents (
            Id CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL PRIMARY KEY,
            ProfileId CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL,
            UserId CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL,
            ConsentVersion VARCHAR(80) NOT NULL,
            Action VARCHAR(20) NOT NULL,
            Statement VARCHAR(2000) NOT NULL,
            CreatedAtUtc DATETIME(6) NOT NULL,
            INDEX IX_TeacherAvatarConsentEvents_ProfileId_CreatedAtUtc (ProfileId, CreatedAtUtc)
        ) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;

        CREATE TABLE IF NOT EXISTS TeacherAvatarMedia (
            Id CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL PRIMARY KEY,
            ProfileId CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL,
            UserId CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL,
            OriginalFileName VARCHAR(255) NOT NULL,
            StorageKey VARCHAR(512) NOT NULL,
            MediaType VARCHAR(20) NOT NULL,
            ContentType VARCHAR(120) NOT NULL,
            SizeBytes BIGINT NOT NULL,
            Sha256 VARCHAR(64) NOT NULL,
            Status VARCHAR(32) NOT NULL,
            UploadedAtUtc DATETIME(6) NOT NULL,
            INDEX IX_TeacherAvatarMedia_UserId_UploadedAtUtc (UserId, UploadedAtUtc)
        ) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;

        CREATE TABLE IF NOT EXISTS TeacherAvatarProcessingJobs (
            Id CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL PRIMARY KEY,
            ProfileId CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL,
            UserId CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL,
            MediaId CHAR(36) COLLATE utf8mb4_0900_ai_ci NULL,
            JobType VARCHAR(40) NOT NULL,
            Provider VARCHAR(80) NOT NULL,
            Status VARCHAR(40) NOT NULL,
            Message VARCHAR(1000) NOT NULL,
            CreatedAtUtc DATETIME(6) NOT NULL,
            UpdatedAtUtc DATETIME(6) NOT NULL,
            INDEX IX_TeacherAvatarProcessingJobs_UserId_CreatedAtUtc (UserId, CreatedAtUtc)
        ) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;
        """);

    await database.ExecuteSqlRawAsync("""
        CREATE TABLE IF NOT EXISTS TeacherCoursePlans (
            Id CHAR(36) NOT NULL PRIMARY KEY,
            TenantId CHAR(36) NOT NULL,
            CourseId CHAR(36) NOT NULL,
            PlanJson LONGTEXT NOT NULL,
            UpdatedAtUtc DATETIME(6) NOT NULL,
            UNIQUE INDEX IX_TeacherCoursePlans_TenantId_CourseId (TenantId, CourseId),
            CONSTRAINT FK_TeacherCoursePlans_Courses_TenantId_CourseId
                FOREIGN KEY (TenantId, CourseId) REFERENCES Courses (TenantId, Id) ON DELETE CASCADE
        ) CHARACTER SET utf8mb4;
        """);

    // Platform-level enrolments intentionally have no tenant query filter.
    await database.ExecuteSqlRawAsync("""
        CREATE TABLE IF NOT EXISTS OnlineCourseEnrollments (
            Id CHAR(36) NOT NULL PRIMARY KEY,
            TenantId CHAR(36) NOT NULL,
            CourseId CHAR(36) NOT NULL,
            StudentUserId CHAR(36) NOT NULL,
            Status VARCHAR(20) NOT NULL,
            EnrolledAtUtc DATETIME(6) NOT NULL,
            UNIQUE INDEX IX_OnlineCourseEnrollments_TenantId_CourseId_StudentUserId (TenantId, CourseId, StudentUserId),
            INDEX IX_OnlineCourseEnrollments_StudentUserId_Status_EnrolledAtUtc (StudentUserId, Status, EnrolledAtUtc),
            CONSTRAINT FK_OnlineCourseEnrollments_Courses_TenantId_CourseId
                FOREIGN KEY (TenantId, CourseId) REFERENCES Courses (TenantId, Id),
            CONSTRAINT FK_OnlineCourseEnrollments_AspNetUsers_StudentUserId
                FOREIGN KEY (StudentUserId) REFERENCES AspNetUsers (Id)
        ) CHARACTER SET utf8mb4;
        """);

    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
    foreach (var roleName in new[] { PlatformRoles.Administrator, PlatformRoles.Support })
    {
        if (!await roleManager.RoleExistsAsync(roleName))
        {
            var roleResult = await roleManager.CreateAsync(new IdentityRole<Guid>(roleName)
            {
                Name = roleName,
                NormalizedName = roleName.ToUpperInvariant()
            });
            if (!roleResult.Succeeded)
                throw new InvalidOperationException($"Could not create platform role '{roleName}': {string.Join("; ", roleResult.Errors.Select(x => x.Description))}");
        }
    }

    // Development-only bootstrap. Credentials are read from .NET user-secrets or
    // environment configuration; never store the password in source control.
    var platformAdminEmail = builder.Configuration["PlatformAdmin:Email"]?.Trim();
    var platformAdminPassword = builder.Configuration["PlatformAdmin:Password"];
    if (!string.IsNullOrWhiteSpace(platformAdminEmail) && !string.IsNullOrWhiteSpace(platformAdminPassword))
    {
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var seededPlatformAdmin = await userManager.FindByEmailAsync(platformAdminEmail);
        if (seededPlatformAdmin is null)
        {
            seededPlatformAdmin = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = platformAdminEmail,
                Email = platformAdminEmail,
                EmailConfirmed = true,
                DisplayName = builder.Configuration["PlatformAdmin:DisplayName"] ?? "Platform Super Admin",
                CreatedAtUtc = DateTimeOffset.UtcNow
            };
            var createResult = await userManager.CreateAsync(seededPlatformAdmin, platformAdminPassword);
            if (!createResult.Succeeded)
                throw new InvalidOperationException("Could not create the development Super Admin account: " +
                    string.Join("; ", createResult.Errors.Select(x => x.Description)));
        }
        else
        {
            // In Development, synchronize the configured temporary password so an
            // existing ordinary account cannot remain locked out of the admin setup.
            var resetToken = await userManager.GeneratePasswordResetTokenAsync(seededPlatformAdmin);
            var resetResult = await userManager.ResetPasswordAsync(seededPlatformAdmin, resetToken, platformAdminPassword);
            if (!resetResult.Succeeded)
                throw new InvalidOperationException("Could not set the development Super Admin password: " +
                    string.Join("; ", resetResult.Errors.Select(x => x.Description)));
            await userManager.ResetAccessFailedCountAsync(seededPlatformAdmin);
            await userManager.SetLockoutEndDateAsync(seededPlatformAdmin, null);
        }

        if (!await userManager.IsInRoleAsync(seededPlatformAdmin, PlatformRoles.Administrator))
        {
            var addRoleResult = await userManager.AddToRoleAsync(seededPlatformAdmin, PlatformRoles.Administrator);
            if (!addRoleResult.Succeeded)
                throw new InvalidOperationException("Could not grant development Super Admin access: " +
                    string.Join("; ", addRoleResult.Errors.Select(x => x.Description)));
        }
    }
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
auth.MapPost("/forgot-password", SupportEndpoints.ForgotPassword).AllowAnonymous().RequireRateLimiting("auth");
auth.MapPost("/reset-password", SupportEndpoints.ResetPassword).AllowAnonymous().RequireRateLimiting("auth");

var publicSupport = app.MapGroup("/api/v1/support").AllowAnonymous().RequireRateLimiting("public-support");
publicSupport.MapPost("/requests", SupportEndpoints.CreateSupportRequest);

// Public course catalogue is readable without tenant context. Enrolment requires authentication.
var publicCourses = app.MapGroup("/api/v1/courses").AllowAnonymous();
publicCourses.MapGet("", OnlineCourseEndpoints.ListPublished);
publicCourses.MapGet("/{courseId:guid}", OnlineCourseEndpoints.GetPublished);
var onlineStudentCourses = app.MapGroup("/api/v1").RequireAuthorization();
onlineStudentCourses.MapGet("/student/courses", OnlineCourseEndpoints.ListMine);
onlineStudentCourses.MapPost("/courses/{courseId:guid}/enrol", OnlineCourseEndpoints.Enrol);

// Platform Super Admin endpoints are global and intentionally independent of tenant context.
var platformAdmin = app.MapGroup("/api/v1/platform")
    .RequireAuthorization(policy => policy.RequireRole(PlatformRoles.Administrator));
platformAdmin.MapGet("/overview", PlatformAdminEndpoints.Overview);
platformAdmin.MapGet("/institutions", PlatformAdminEndpoints.ListInstitutions);
platformAdmin.MapGet("/teachers", PlatformAdminEndpoints.ListTeachers);
platformAdmin.MapGet("/teacher-requests", PlatformAdminEndpoints.ListTeacherRequests);
platformAdmin.MapPost("/teacher-requests/{requestId:guid}/approve", PlatformAdminEndpoints.ApproveTeacherRequest);
platformAdmin.MapPost("/teachers/{tenantId:guid}/{userId:guid}/block", PlatformAdminEndpoints.BlockTeacher);
platformAdmin.MapPost("/teachers/{tenantId:guid}/{userId:guid}/unblock", PlatformAdminEndpoints.UnblockTeacher);
platformAdmin.MapGet("/online-learners", PlatformAdminEndpoints.ListOnlineLearners);
platformAdmin.MapGet("/accounts", PlatformAdminEndpoints.ListAccounts);
platformAdmin.MapGet("/institution-students", PlatformAdminEndpoints.ListInstitutionStudents);
platformAdmin.MapGet("/active-students", PlatformAdminEndpoints.ListActiveStudents);
platformAdmin.MapGet("/published-courses", PlatformAdminEndpoints.ListPublishedCourses);
platformAdmin.MapGet("/active-enrollments", PlatformAdminEndpoints.ListActiveEnrollments);
platformAdmin.MapPost("/teachers", PlatformAdminEndpoints.AddTeacher);
platformAdmin.MapDelete("/teachers/{tenantId:guid}/{userId:guid}", PlatformAdminEndpoints.RemoveTeacher);

var api = app.MapGroup("/api/v1").RequireAuthorization();
api.MapGet("/me", AuthEndpoints.Me);

var teacherAvatar = api.MapGroup("/teacher/avatar");
teacherAvatar.MapGet("", TeacherAvatarEndpoints.GetProfile);
teacherAvatar.MapPut("/profile", TeacherAvatarEndpoints.SaveProfile);
teacherAvatar.MapPost("/consent", TeacherAvatarEndpoints.GrantConsent);
teacherAvatar.MapPost("/consent/revoke", TeacherAvatarEndpoints.RevokeConsent);
teacherAvatar.MapPost("/media", TeacherAvatarEndpoints.UploadMedia);
teacherAvatar.MapDelete("/media/{mediaId:guid}", TeacherAvatarEndpoints.DeleteMedia);


api.MapGet("/tenants", TenantEndpoints.ListMine);
api.MapGet("/tenant/context", TenantEndpoints.GetCurrent).RequireTenant();

// Each institution role has a distinct API namespace. The role filter is enforced
// server-side; frontend route separation is not treated as an authorization boundary.
var ownerCourses = api.MapGroup("/tenant/owner/courses");
ownerCourses.MapGet("", LmsCourseEndpoints.ListCourses)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerCourses.MapPost("", LmsCourseEndpoints.CreateCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerCourses.MapGet("/{courseId:guid}", LmsCourseEndpoints.GetCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerCourses.MapPost("/{courseId:guid}/publish", LmsCourseLifecycleEndpoints.PublishCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerCourses.MapPost("/{courseId:guid}/unpublish", LmsCourseLifecycleEndpoints.UnpublishCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerCourses.MapPost("/{courseId:guid}/archive", LmsCourseLifecycleEndpoints.ArchiveCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);

ownerCourses.MapGet("/{courseId:guid}/teachers", LmsCourseTeacherEndpoints.ListTeachers)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerCourses.MapPost("/{courseId:guid}/teachers", LmsCourseTeacherEndpoints.AssignTeacher)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerCourses.MapDelete("/{courseId:guid}/teachers/{teacherUserId:guid}", LmsCourseTeacherEndpoints.RemoveTeacher)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);

ownerCourses.MapGet("/{courseId:guid}/students", LmsCourseEnrollmentEndpoints.ListStudents)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerCourses.MapPost("/{courseId:guid}/students", LmsCourseEnrollmentEndpoints.EnrollStudent)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerCourses.MapDelete("/{courseId:guid}/students/{studentUserId:guid}", LmsCourseEnrollmentEndpoints.WithdrawStudent)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);

var adminCourses = api.MapGroup("/tenant/admin/courses");
adminCourses.MapGet("", LmsCourseEndpoints.ListCourses)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminCourses.MapPost("", LmsCourseEndpoints.CreateCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminCourses.MapGet("/{courseId:guid}", LmsCourseEndpoints.GetCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminCourses.MapPost("/{courseId:guid}/publish", LmsCourseLifecycleEndpoints.PublishCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminCourses.MapPost("/{courseId:guid}/unpublish", LmsCourseLifecycleEndpoints.UnpublishCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminCourses.MapPost("/{courseId:guid}/archive", LmsCourseLifecycleEndpoints.ArchiveCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);

adminCourses.MapGet("/{courseId:guid}/teachers", LmsCourseTeacherEndpoints.ListTeachers)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminCourses.MapPost("/{courseId:guid}/teachers", LmsCourseTeacherEndpoints.AssignTeacher)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminCourses.MapDelete("/{courseId:guid}/teachers/{teacherUserId:guid}", LmsCourseTeacherEndpoints.RemoveTeacher)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);

adminCourses.MapGet("/{courseId:guid}/students", LmsCourseEnrollmentEndpoints.ListStudents)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminCourses.MapPost("/{courseId:guid}/students", LmsCourseEnrollmentEndpoints.EnrollStudent)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminCourses.MapDelete("/{courseId:guid}/students/{studentUserId:guid}", LmsCourseEnrollmentEndpoints.WithdrawStudent)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);

var teacherCourses = api.MapGroup("/tenant/teacher/courses");
teacherCourses.MapGet("", LmsCourseEndpoints.ListCourses)
    .RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapPost("", LmsCourseEndpoints.CreateCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapPost("/{courseId:guid}/publish", LmsCourseLifecycleEndpoints.PublishCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapPost("/{courseId:guid}/archive", LmsCourseLifecycleEndpoints.ArchiveCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapPost("/{courseId:guid}/unpublish", LmsCourseLifecycleEndpoints.UnpublishCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapDelete("/{courseId:guid}", LmsCourseLifecycleEndpoints.DeleteCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapGet("/available", LmsCourseTeacherEndpoints.ListAvailableCourses)
    .RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapPost("/{courseId:guid}/self-assign", LmsCourseTeacherEndpoints.SelfAssign)
    .RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapDelete("/{courseId:guid}/self-assign", LmsCourseTeacherEndpoints.SelfUnassign)
    .RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapGet("/{courseId:guid}", LmsCourseEndpoints.GetCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapPost("/{courseId:guid}/outline-preview", CourseOutlineGenerationEndpoints.Preview)
    .RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapPost("/{courseId:guid}/ai-outline-preview", CourseOutlineGenerationEndpoints.PreviewWithAi)
    .RequireRateLimiting("ai-generation").RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapGet("/ai/models", TeacherAiWorkflowEndpoints.ListModels)
    .RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapPost("/ai/models/pull", TeacherAiWorkflowEndpoints.PullModel)
    .RequireRateLimiting("ai-generation").RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapGet("/{courseId:guid}/ai/plan-draft", TeacherAiWorkflowEndpoints.GetSavedPlan)
    .RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapPut("/{courseId:guid}/ai/plan-draft", TeacherAiWorkflowEndpoints.SavePlan)
    .RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapPost("/{courseId:guid}/ai/plan", TeacherAiWorkflowEndpoints.PlanCourse)
    .RequireRateLimiting("ai-generation").RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapPost("/{courseId:guid}/ai/chapter", TeacherAiWorkflowEndpoints.GenerateChapter)
    .RequireRateLimiting("ai-generation").RequireTenant().RequireTenantRole(TenantRoles.Teacher);
teacherCourses.MapPost("/{courseId:guid}/ai/chapter/review", TeacherAiWorkflowEndpoints.ReviewChapter)
    .RequireRateLimiting("ai-generation").RequireTenant().RequireTenantRole(TenantRoles.Teacher);

var studentCourses = api.MapGroup("/tenant/student/courses");
studentCourses.MapGet("", LmsCourseEndpoints.ListCourses)
    .RequireTenant().RequireTenantRole(TenantRoles.Student);
studentCourses.MapGet("/{courseId:guid}", LmsCourseEndpoints.GetCourse)
    .RequireTenant().RequireTenantRole(TenantRoles.Student);
// Institution batch management is restricted to Owner and Admin.
var ownerBatches = api.MapGroup("/tenant/owner/batches");
ownerBatches.MapGet("", LmsBatchEndpoints.ListBatches)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerBatches.MapPost("", LmsBatchEndpoints.CreateBatch)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerBatches.MapGet("/{batchId:guid}", LmsBatchEndpoints.GetBatch)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerBatches.MapPut("/{batchId:guid}", LmsBatchEndpoints.UpdateBatch)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerBatches.MapPut("/{batchId:guid}/status", LmsBatchEndpoints.UpdateBatchStatus)
    .RequireTenant().RequireTenantRole(TenantRoles.Owner);

var adminBatches = api.MapGroup("/tenant/admin/batches");
adminBatches.MapGet("", LmsBatchEndpoints.ListBatches)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminBatches.MapPost("", LmsBatchEndpoints.CreateBatch)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminBatches.MapGet("/{batchId:guid}", LmsBatchEndpoints.GetBatch)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminBatches.MapPut("/{batchId:guid}", LmsBatchEndpoints.UpdateBatch)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminBatches.MapPut("/{batchId:guid}/status", LmsBatchEndpoints.UpdateBatchStatus)
    .RequireTenant().RequireTenantRole(TenantRoles.Admin);

// Role-specific content API namespaces. Every endpoint applies tenant resolution
// and the exact role requirement; handler checks verify teacher assignment/enrollment.
void MapManageCourseContent(RouteGroupBuilder group, string role)
{
    group.MapPut("", LmsContentEndpoints.UpdateCourse).RequireTenant().RequireTenantRole(role);
    group.MapGet("/chapters", LmsContentEndpoints.ListChapters).RequireTenant().RequireTenantRole(role);
    group.MapPost("/chapters", LmsContentEndpoints.CreateChapter).RequireTenant().RequireTenantRole(role);
    group.MapPut("/chapters/{chapterId:guid}", LmsContentEndpoints.UpdateChapter).RequireTenant().RequireTenantRole(role);
    group.MapDelete("/chapters/{chapterId:guid}", LmsContentEndpoints.DeleteChapter).RequireTenant().RequireTenantRole(role);
    group.MapGet("/chapters/{chapterId:guid}/lessons", LmsContentEndpoints.ListLessons).RequireTenant().RequireTenantRole(role);
    group.MapPost("/chapters/{chapterId:guid}/lessons", LmsContentEndpoints.CreateLesson).RequireTenant().RequireTenantRole(role);
    group.MapPut("/chapters/{chapterId:guid}/lessons/{lessonId:guid}", LmsContentEndpoints.UpdateLesson).RequireTenant().RequireTenantRole(role);
    group.MapDelete("/chapters/{chapterId:guid}/lessons/{lessonId:guid}", LmsContentEndpoints.DeleteLesson).RequireTenant().RequireTenantRole(role);
    group.MapPut("/chapters/{chapterId:guid}/lessons/{lessonId:guid}/publication", LmsContentEndpoints.SetLessonPublication).RequireTenant().RequireTenantRole(role);
    group.MapGet("/materials", LmsContentEndpoints.ListMaterials).RequireTenant().RequireTenantRole(role);
    group.MapPost("/materials", LmsContentEndpoints.RegisterMaterial).RequireTenant().RequireTenantRole(role);
    group.MapDelete("/materials/{materialId:guid}", LmsContentEndpoints.DeleteMaterial).RequireTenant().RequireTenantRole(role);
}
var ownerContent = api.MapGroup("/tenant/owner/courses/{courseId:guid}/content");
MapManageCourseContent(ownerContent, TenantRoles.Owner);
var adminContent = api.MapGroup("/tenant/admin/courses/{courseId:guid}/content");
MapManageCourseContent(adminContent, TenantRoles.Admin);
var teacherContent = api.MapGroup("/tenant/teacher/courses/{courseId:guid}/content");
MapManageCourseContent(teacherContent, TenantRoles.Teacher);

// Students can only read content in published courses for which they have active enrollment.
// Lesson visibility is additionally restricted to lessons explicitly published by course staff.
var studentContent = api.MapGroup("/tenant/student/courses/{courseId:guid}/content");
studentContent.MapGet("/chapters", LmsContentEndpoints.ListChapters).RequireTenant().RequireTenantRole(TenantRoles.Student);
studentContent.MapGet("/chapters/{chapterId:guid}/lessons", LmsContentEndpoints.ListLessons).RequireTenant().RequireTenantRole(TenantRoles.Student);
studentContent.MapGet("/materials", LmsContentEndpoints.ListMaterials).RequireTenant().RequireTenantRole(TenantRoles.Student);

// Batch membership is institution-administered; membership role must match an existing
// Student or Teacher membership in the active tenant.
var ownerBatchMembers = api.MapGroup("/tenant/owner/batches/{batchId:guid}/members");
ownerBatchMembers.MapGet("", LmsContentEndpoints.ListBatchMembers).RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerBatchMembers.MapPost("", LmsContentEndpoints.AddBatchMember).RequireTenant().RequireTenantRole(TenantRoles.Owner);
ownerBatchMembers.MapDelete("/{userId:guid}", LmsContentEndpoints.RemoveBatchMember).RequireTenant().RequireTenantRole(TenantRoles.Owner);
var adminBatchMembers = api.MapGroup("/tenant/admin/batches/{batchId:guid}/members");
adminBatchMembers.MapGet("", LmsContentEndpoints.ListBatchMembers).RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminBatchMembers.MapPost("", LmsContentEndpoints.AddBatchMember).RequireTenant().RequireTenantRole(TenantRoles.Admin);
adminBatchMembers.MapDelete("/{userId:guid}", LmsContentEndpoints.RemoveBatchMember).RequireTenant().RequireTenantRole(TenantRoles.Admin);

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

api.MapPost("/tenant/members/accounts", TenantEndpoints.CreateMemberAccount)
    .RequireTenant()
    .RequireTenantRole(TenantRoles.Owner, TenantRoles.Admin);

api.MapPut("/tenant/members/{userId:guid}/role", TenantEndpoints.UpdateMemberRole)
    .RequireTenant()
    .RequireTenantRole(TenantRoles.Owner, TenantRoles.Admin);

app.Run();
public partial class Program { }

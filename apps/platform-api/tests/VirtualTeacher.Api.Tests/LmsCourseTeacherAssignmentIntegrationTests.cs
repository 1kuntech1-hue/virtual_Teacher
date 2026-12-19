using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using VirtualTeacher.Api.Auth;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Lms;
using VirtualTeacher.Api.Tenancy;

public sealed class LmsCourseTeacherAssignmentIntegrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public LmsCourseTeacherAssignmentIntegrationTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task OwnerCanAssignListAndRemoveTeacher_AssignmentControlsTeacherCourseAccess()
    {
        await _factory.InitializeDatabaseAsync();

        var suffix = Guid.NewGuid().ToString("N");
        var tenantId = Guid.NewGuid();
        var courseId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var ownerEmail = $"assignment-owner-{suffix}@example.com";
        var teacherEmail = $"assignment-teacher-{suffix}@example.com";
        var studentEmail = $"assignment-student-{suffix}@example.com";

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<ApplicationDbContext>();
            var tenantContext = services.GetRequiredService<ITenantContext>();
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

            db.Tenants.Add(new Tenant
            {
                Id = tenantId,
                Name = $"Assignment Tenant {suffix}",
                Slug = $"assign-{suffix}",
                CreatedAtUtc = DateTimeOffset.UtcNow
            });

            foreach (var user in new[]
            {
                new ApplicationUser { Id = Guid.NewGuid(), UserName = ownerEmail, Email = ownerEmail, DisplayName = "Assignment Owner", CreatedAtUtc = DateTimeOffset.UtcNow },
                new ApplicationUser { Id = teacherId, UserName = teacherEmail, Email = teacherEmail, DisplayName = "Assignment Teacher", CreatedAtUtc = DateTimeOffset.UtcNow },
                new ApplicationUser { Id = studentId, UserName = studentEmail, Email = studentEmail, DisplayName = "Assignment Student", CreatedAtUtc = DateTimeOffset.UtcNow }
            })
            {
                var result = await userManager.CreateAsync(user, "Test!Pass12345");
                Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(x => x.Description)));
            }

            var owner = await userManager.FindByEmailAsync(ownerEmail);
            Assert.NotNull(owner);

            db.TenantMemberships.AddRange(
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = owner!.Id, Role = TenantRoles.Owner, JoinedAtUtc = DateTimeOffset.UtcNow },
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = teacherId, Role = TenantRoles.Teacher, JoinedAtUtc = DateTimeOffset.UtcNow },
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = studentId, Role = TenantRoles.Student, JoinedAtUtc = DateTimeOffset.UtcNow });

            await db.SaveChangesAsync();

            tenantContext.Set(tenantId, TenantRoles.Owner);
            db.Courses.Add(new Course
            {
                Id = courseId,
                Title = "Teacher assignment test course",
                Description = "Integration test course",
                Status = LmsStatuses.Draft,
                CreatedByUserId = owner.Id,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        using var ownerClient = CreateClient();
        using var teacherClient = CreateClient();
        using var studentClient = CreateClient();
        await LoginAsync(ownerClient, ownerEmail);
        await LoginAsync(teacherClient, teacherEmail);
        await LoginAsync(studentClient, studentEmail);

        var teacherBefore = await GetForTenantAsync(
            teacherClient, $"/api/v1/tenant/teacher/courses/{courseId}", tenantId);
        Assert.Equal(HttpStatusCode.NotFound, teacherBefore.StatusCode);

        var assignPath = $"/api/v1/tenant/owner/courses/{courseId}/teachers";
        var assignResponse = await SendWithCsrfAsync(
            ownerClient, HttpMethod.Post, assignPath, tenantId, new { teacherUserId = teacherId });
        Assert.Equal(HttpStatusCode.Created, assignResponse.StatusCode);

        var duplicateResponse = await SendWithCsrfAsync(
            ownerClient, HttpMethod.Post, assignPath, tenantId, new { teacherUserId = teacherId });
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        var listResponse = await GetForTenantAsync(ownerClient, assignPath, tenantId);
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var listedTeachers = await listResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(listedTeachers.EnumerateArray(),
            x => x.GetProperty("userId").GetGuid() == teacherId);

        var teacherAfterAssign = await GetForTenantAsync(
            teacherClient, $"/api/v1/tenant/teacher/courses/{courseId}", tenantId);
        Assert.Equal(HttpStatusCode.OK, teacherAfterAssign.StatusCode);

        var studentAttempt = await SendWithCsrfAsync(
            studentClient, HttpMethod.Post, assignPath, tenantId, new { teacherUserId = teacherId });
        Assert.Equal(HttpStatusCode.Forbidden, studentAttempt.StatusCode);

        var foreignCourseAttempt = await SendWithCsrfAsync(
            ownerClient, HttpMethod.Post, $"/api/v1/tenant/owner/courses/{Guid.NewGuid()}/teachers",
            tenantId, new { teacherUserId = teacherId });
        Assert.Equal(HttpStatusCode.NotFound, foreignCourseAttempt.StatusCode);

        var removeResponse = await SendWithCsrfAsync(
            ownerClient, HttpMethod.Delete,
            $"{assignPath}/{teacherId}", tenantId);
        Assert.Equal(HttpStatusCode.NoContent, removeResponse.StatusCode);

        var teacherAfterRemoval = await GetForTenantAsync(
            teacherClient, $"/api/v1/tenant/teacher/courses/{courseId}", tenantId);
        Assert.Equal(HttpStatusCode.NotFound, teacherAfterRemoval.StatusCode);
    }

    private HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        HandleCookies = true,
        AllowAutoRedirect = false
    });

    private static async Task LoginAsync(HttpClient client, string email)
    {
        var csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, csrfResponse.StatusCode);
        using var csrfJson = JsonDocument.Parse(await csrfResponse.Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email, password = "Test!Pass12345", rememberMe = false })
        };
        request.Headers.Add("X-CSRF-TOKEN", csrfJson.RootElement.GetProperty("requestToken").GetString());
        var response = await client.SendAsync(request);
        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"Login for {email} returned HTTP {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static Task<HttpResponseMessage> GetForTenantAsync(HttpClient client, string path, Guid tenantId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Tenant-Id", tenantId.ToString());
        return client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendWithCsrfAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        Guid tenantId,
        object? body = null)
    {
        var csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, csrfResponse.StatusCode);
        using var csrfJson = JsonDocument.Parse(await csrfResponse.Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        request.Headers.Add("X-CSRF-TOKEN", csrfJson.RootElement.GetProperty("requestToken").GetString());
        request.Headers.Add("X-Tenant-Id", tenantId.ToString());
        return await client.SendAsync(request);
    }
}

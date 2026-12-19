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

public sealed class LmsCourseEnrollmentIntegrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public LmsCourseEnrollmentIntegrationTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task OwnerCanEnrollListWithdrawAndReEnrollStudent_EnrollmentControlsStudentCourseAccess()
    {
        await _factory.InitializeDatabaseAsync();

        var suffix = Guid.NewGuid().ToString("N");
        var tenantId = Guid.NewGuid();
        var courseId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();
        var ownerEmail = $"enrollment-owner-{suffix}@example.com";
        var studentEmail = $"enrollment-student-{suffix}@example.com";
        var teacherEmail = $"enrollment-teacher-{suffix}@example.com";

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<ApplicationDbContext>();
            var tenantContext = services.GetRequiredService<ITenantContext>();
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

            db.Tenants.Add(new Tenant
            {
                Id = tenantId,
                Name = $"Enrollment Tenant {suffix}",
                Slug = $"enroll-{suffix}",
                CreatedAtUtc = DateTimeOffset.UtcNow
            });

            foreach (var user in new[]
            {
                new ApplicationUser { Id = ownerId, UserName = ownerEmail, Email = ownerEmail, DisplayName = "Enrollment Owner", CreatedAtUtc = DateTimeOffset.UtcNow },
                new ApplicationUser { Id = studentId, UserName = studentEmail, Email = studentEmail, DisplayName = "Enrollment Student", CreatedAtUtc = DateTimeOffset.UtcNow },
                new ApplicationUser { Id = teacherId, UserName = teacherEmail, Email = teacherEmail, DisplayName = "Enrollment Teacher", CreatedAtUtc = DateTimeOffset.UtcNow }
            })
            {
                var result = await userManager.CreateAsync(user, "Test!Pass12345");
                Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(x => x.Description)));
            }

            db.TenantMemberships.AddRange(
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = ownerId, Role = TenantRoles.Owner, JoinedAtUtc = DateTimeOffset.UtcNow },
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = studentId, Role = TenantRoles.Student, JoinedAtUtc = DateTimeOffset.UtcNow },
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = teacherId, Role = TenantRoles.Teacher, JoinedAtUtc = DateTimeOffset.UtcNow });

            await db.SaveChangesAsync();

            tenantContext.Set(tenantId, TenantRoles.Owner);
            db.Courses.Add(new Course
            {
                Id = courseId,
                Title = "Student enrollment test course",
                Description = "Published integration test course",
                Status = LmsStatuses.Published,
                CreatedByUserId = ownerId,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        using var ownerClient = CreateClient();
        using var studentClient = CreateClient();
        using var teacherClient = CreateClient();
        await LoginAsync(ownerClient, ownerEmail);
        await LoginAsync(studentClient, studentEmail);
        await LoginAsync(teacherClient, teacherEmail);

        var studentPath = $"/api/v1/tenant/student/courses/{courseId}";
        var beforeEnrollment = await GetForTenantAsync(studentClient, studentPath, tenantId);
        Assert.Equal(HttpStatusCode.NotFound, beforeEnrollment.StatusCode);

        var enrollmentPath = $"/api/v1/tenant/owner/courses/{courseId}/students";
        var enrollResponse = await SendWithCsrfAsync(
            ownerClient, HttpMethod.Post, enrollmentPath, tenantId,
            new { studentUserId = studentId, batchId = (Guid?)null });
        Assert.Equal(HttpStatusCode.Created, enrollResponse.StatusCode);

        var duplicateResponse = await SendWithCsrfAsync(
            ownerClient, HttpMethod.Post, enrollmentPath, tenantId,
            new { studentUserId = studentId, batchId = (Guid?)null });
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        var listResponse = await GetForTenantAsync(ownerClient, enrollmentPath, tenantId);
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var listedStudents = await listResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(listedStudents.EnumerateArray(),
            x => x.GetProperty("userId").GetGuid() == studentId &&
                 x.GetProperty("status").GetString() == LmsStatuses.Active);

        var afterEnrollment = await GetForTenantAsync(studentClient, studentPath, tenantId);
        Assert.Equal(HttpStatusCode.OK, afterEnrollment.StatusCode);

        var nonStudentAttempt = await SendWithCsrfAsync(
            ownerClient, HttpMethod.Post, enrollmentPath, tenantId,
            new { studentUserId = teacherId, batchId = (Guid?)null });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, nonStudentAttempt.StatusCode);

        var studentAdminAttempt = await SendWithCsrfAsync(
            studentClient, HttpMethod.Post, enrollmentPath, tenantId,
            new { studentUserId = studentId, batchId = (Guid?)null });
        Assert.Equal(HttpStatusCode.Forbidden, studentAdminAttempt.StatusCode);

        var foreignCourseAttempt = await SendWithCsrfAsync(
            ownerClient, HttpMethod.Post,
            $"/api/v1/tenant/owner/courses/{Guid.NewGuid()}/students", tenantId,
            new { studentUserId = studentId, batchId = (Guid?)null });
        Assert.Equal(HttpStatusCode.NotFound, foreignCourseAttempt.StatusCode);

        var withdrawResponse = await SendWithCsrfAsync(
            ownerClient, HttpMethod.Delete,
            $"{enrollmentPath}/{studentId}", tenantId);
        Assert.Equal(HttpStatusCode.NoContent, withdrawResponse.StatusCode);

        var afterWithdrawal = await GetForTenantAsync(studentClient, studentPath, tenantId);
        Assert.Equal(HttpStatusCode.NotFound, afterWithdrawal.StatusCode);

        var reEnrollResponse = await SendWithCsrfAsync(
            ownerClient, HttpMethod.Post, enrollmentPath, tenantId,
            new { studentUserId = studentId, batchId = (Guid?)null });
        Assert.Equal(HttpStatusCode.OK, reEnrollResponse.StatusCode);

        var afterReEnrollment = await GetForTenantAsync(studentClient, studentPath, tenantId);
        Assert.Equal(HttpStatusCode.OK, afterReEnrollment.StatusCode);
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

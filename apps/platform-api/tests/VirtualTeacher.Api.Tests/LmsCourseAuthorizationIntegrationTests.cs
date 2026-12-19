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

public sealed class LmsCourseAuthorizationIntegrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public LmsCourseAuthorizationIntegrationTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task CourseAccess_EnforcesAssignmentsEnrollmentPublicationAndTenantIsolation()
    {
        await _factory.InitializeDatabaseAsync();

        var suffix = Guid.NewGuid().ToString("N");
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var teacherEmail = $"lms-teacher-{suffix}@example.com";
        var studentEmail = $"lms-student-{suffix}@example.com";
        var ownerEmail = $"lms-owner-{suffix}@example.com";
        var teacherId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        var assignedCourseId = Guid.NewGuid();
        var unassignedCourseId = Guid.NewGuid();
        var enrolledPublishedCourseId = Guid.NewGuid();
        var enrolledDraftCourseId = Guid.NewGuid();
        var notEnrolledCourseId = Guid.NewGuid();
        var foreignTenantCourseId = Guid.NewGuid();

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<ApplicationDbContext>();
            var tenantContext = services.GetRequiredService<ITenantContext>();
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

            db.Tenants.AddRange(
                new Tenant { Id = tenantA, Name = $"LMS Tenant A {suffix}", Slug = $"lmsa-{suffix}", CreatedAtUtc = DateTimeOffset.UtcNow },
                new Tenant { Id = tenantB, Name = $"LMS Tenant B {suffix}", Slug = $"lmsb-{suffix}", CreatedAtUtc = DateTimeOffset.UtcNow });

            foreach (var user in new[]
            {
                new ApplicationUser { Id = teacherId, UserName = teacherEmail, Email = teacherEmail, DisplayName = "LMS Teacher", CreatedAtUtc = DateTimeOffset.UtcNow },
                new ApplicationUser { Id = studentId, UserName = studentEmail, Email = studentEmail, DisplayName = "LMS Student", CreatedAtUtc = DateTimeOffset.UtcNow },
                new ApplicationUser { Id = ownerId, UserName = ownerEmail, Email = ownerEmail, DisplayName = "LMS Owner", CreatedAtUtc = DateTimeOffset.UtcNow }
            })
            {
                var result = await userManager.CreateAsync(user, "Test!Pass12345");
                Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(x => x.Description)));
            }

            db.TenantMemberships.AddRange(
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantA, UserId = teacherId, Role = TenantRoles.Teacher, JoinedAtUtc = DateTimeOffset.UtcNow },
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantA, UserId = studentId, Role = TenantRoles.Student, JoinedAtUtc = DateTimeOffset.UtcNow },
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantA, UserId = ownerId, Role = TenantRoles.Owner, JoinedAtUtc = DateTimeOffset.UtcNow });

            await db.SaveChangesAsync();

            tenantContext.Set(tenantA, TenantRoles.Owner);
            db.Courses.AddRange(
                NewCourse(assignedCourseId, ownerId, "Assigned teacher course", LmsStatuses.Published),
                NewCourse(unassignedCourseId, ownerId, "Unassigned teacher course", LmsStatuses.Published),
                NewCourse(enrolledPublishedCourseId, ownerId, "Enrolled published course", LmsStatuses.Published),
                NewCourse(enrolledDraftCourseId, ownerId, "Enrolled draft course", LmsStatuses.Draft),
                NewCourse(notEnrolledCourseId, ownerId, "Not enrolled published course", LmsStatuses.Published));

            db.CourseTeachers.Add(new CourseTeacher
            {
                Id = Guid.NewGuid(), CourseId = assignedCourseId, TeacherUserId = teacherId,
                AssignedByUserId = ownerId, AssignedAtUtc = DateTimeOffset.UtcNow
            });

            db.CourseEnrollments.AddRange(
                new CourseEnrollment { Id = Guid.NewGuid(), CourseId = enrolledPublishedCourseId, StudentUserId = studentId, Status = LmsStatuses.Active, EnrolledAtUtc = DateTimeOffset.UtcNow },
                new CourseEnrollment { Id = Guid.NewGuid(), CourseId = enrolledDraftCourseId, StudentUserId = studentId, Status = LmsStatuses.Active, EnrolledAtUtc = DateTimeOffset.UtcNow });

            await db.SaveChangesAsync();

            tenantContext.Set(tenantB, TenantRoles.Owner);
            db.Courses.Add(NewCourse(foreignTenantCourseId, ownerId, "Another tenant course", LmsStatuses.Published));
            await db.SaveChangesAsync();
        }

        using var teacherClient = CreateClient();
        using var studentClient = CreateClient();
        using var ownerClient = CreateClient();
        await LoginAsync(teacherClient, teacherEmail);
        await LoginAsync(studentClient, studentEmail);
        await LoginAsync(ownerClient, ownerEmail);

        var teacherList = await GetForTenantAsync(teacherClient, "/api/v1/tenant/teacher/courses", tenantA);
        Assert.Equal(HttpStatusCode.OK, teacherList.StatusCode);
        var teacherCourses = await teacherList.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(teacherCourses.EnumerateArray(), x => x.GetProperty("id").GetGuid() == assignedCourseId);
        Assert.DoesNotContain(teacherCourses.EnumerateArray(), x => x.GetProperty("id").GetGuid() == unassignedCourseId);

        var assignedCourse = await GetForTenantAsync(teacherClient, $"/api/v1/tenant/teacher/courses/{assignedCourseId}", tenantA);
        Assert.Equal(HttpStatusCode.OK, assignedCourse.StatusCode);
        var unassignedCourse = await GetForTenantAsync(teacherClient, $"/api/v1/tenant/teacher/courses/{unassignedCourseId}", tenantA);
        Assert.Equal(HttpStatusCode.NotFound, unassignedCourse.StatusCode);

        var studentList = await GetForTenantAsync(studentClient, "/api/v1/tenant/student/courses", tenantA);
        Assert.Equal(HttpStatusCode.OK, studentList.StatusCode);
        var studentCourses = await studentList.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(studentCourses.EnumerateArray(), x => x.GetProperty("id").GetGuid() == enrolledPublishedCourseId);
        Assert.DoesNotContain(studentCourses.EnumerateArray(), x => x.GetProperty("id").GetGuid() == enrolledDraftCourseId);
        Assert.DoesNotContain(studentCourses.EnumerateArray(), x => x.GetProperty("id").GetGuid() == notEnrolledCourseId);

        var draftCourse = await GetForTenantAsync(studentClient, $"/api/v1/tenant/student/courses/{enrolledDraftCourseId}", tenantA);
        Assert.Equal(HttpStatusCode.NotFound, draftCourse.StatusCode);
        var notEnrolledCourse = await GetForTenantAsync(studentClient, $"/api/v1/tenant/student/courses/{notEnrolledCourseId}", tenantA);
        Assert.Equal(HttpStatusCode.NotFound, notEnrolledCourse.StatusCode);

        var foreignCourse = await GetForTenantAsync(ownerClient, $"/api/v1/tenant/owner/courses/{foreignTenantCourseId}", tenantA);
        Assert.Equal(HttpStatusCode.NotFound, foreignCourse.StatusCode);

        using var createAsStudent = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tenant/owner/courses")
        {
            Content = JsonContent.Create(new { title = "Student-created course", description = "Must be rejected" })
        };
        var csrf = await studentClient.GetAsync("/api/v1/auth/csrf");
        using var csrfJson = JsonDocument.Parse(await csrf.Content.ReadAsStringAsync());
        createAsStudent.Headers.Add("X-CSRF-TOKEN", csrfJson.RootElement.GetProperty("requestToken").GetString());
        createAsStudent.Headers.Add("X-Tenant-Id", tenantA.ToString());
        var createResponse = await studentClient.SendAsync(createAsStudent);
        Assert.Equal(HttpStatusCode.Forbidden, createResponse.StatusCode);
    }

    private HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        HandleCookies = true,
        AllowAutoRedirect = false
    });

    private static Course NewCourse(Guid id, Guid ownerId, string title, string status) => new()
    {
        Id = id,
        Title = title,
        Description = $"Test description for {title}",
        Status = status,
        CreatedByUserId = ownerId,
        CreatedAtUtc = DateTimeOffset.UtcNow,
        UpdatedAtUtc = DateTimeOffset.UtcNow
    };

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
}

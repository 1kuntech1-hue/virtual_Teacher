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

public sealed class LmsCourseLifecycleIntegrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public LmsCourseLifecycleIntegrationTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task OwnerAndAdminCanPublishAndArchiveCourses_StudentVisibilityTracksLifecycle()
    {
        await _factory.InitializeDatabaseAsync();

        var suffix = Guid.NewGuid().ToString("N");
        var tenantId = Guid.NewGuid();
        var otherTenantId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var ownerEmail = $"lifecycle-owner-{suffix}@example.com";
        var adminEmail = $"lifecycle-admin-{suffix}@example.com";
        var teacherEmail = $"lifecycle-teacher-{suffix}@example.com";
        var studentEmail = $"lifecycle-student-{suffix}@example.com";
        var ownerCourseId = Guid.NewGuid();
        var adminCourseId = Guid.NewGuid();
        var teacherCourseId = Guid.NewGuid();
        var foreignCourseId = Guid.NewGuid();

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<ApplicationDbContext>();
            var tenantContext = services.GetRequiredService<ITenantContext>();
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

            db.Tenants.AddRange(
                new Tenant { Id = tenantId, Name = $"Lifecycle Tenant {suffix}", Slug = $"life-{suffix}", CreatedAtUtc = DateTimeOffset.UtcNow },
                new Tenant { Id = otherTenantId, Name = $"Other Lifecycle Tenant {suffix}", Slug = $"other-life-{suffix}", CreatedAtUtc = DateTimeOffset.UtcNow });

            foreach (var user in new[]
            {
                new ApplicationUser { Id = ownerId, UserName = ownerEmail, Email = ownerEmail, DisplayName = "Lifecycle Owner", CreatedAtUtc = DateTimeOffset.UtcNow },
                new ApplicationUser { Id = adminId, UserName = adminEmail, Email = adminEmail, DisplayName = "Lifecycle Admin", CreatedAtUtc = DateTimeOffset.UtcNow },
                new ApplicationUser { Id = teacherId, UserName = teacherEmail, Email = teacherEmail, DisplayName = "Lifecycle Teacher", CreatedAtUtc = DateTimeOffset.UtcNow },
                new ApplicationUser { Id = studentId, UserName = studentEmail, Email = studentEmail, DisplayName = "Lifecycle Student", CreatedAtUtc = DateTimeOffset.UtcNow }
            })
            {
                var result = await userManager.CreateAsync(user, "Test!Pass12345");
                Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(x => x.Description)));
            }

            db.TenantMemberships.AddRange(
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = ownerId, Role = TenantRoles.Owner, JoinedAtUtc = DateTimeOffset.UtcNow },
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = adminId, Role = TenantRoles.Admin, JoinedAtUtc = DateTimeOffset.UtcNow },
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = teacherId, Role = TenantRoles.Teacher, JoinedAtUtc = DateTimeOffset.UtcNow },
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = studentId, Role = TenantRoles.Student, JoinedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();

            tenantContext.Set(tenantId, TenantRoles.Owner);
            db.Courses.AddRange(
                NewCourse(ownerCourseId, ownerId, "Owner lifecycle course", LmsStatuses.Draft),
                NewCourse(adminCourseId, ownerId, "Admin lifecycle course", LmsStatuses.Draft),
                NewCourse(teacherCourseId, teacherId, "Teacher lifecycle course", LmsStatuses.Published));
            db.CourseEnrollments.AddRange(
                new CourseEnrollment { Id = Guid.NewGuid(), CourseId = ownerCourseId, StudentUserId = studentId, Status = LmsStatuses.Active, EnrolledAtUtc = DateTimeOffset.UtcNow },
                new CourseEnrollment { Id = Guid.NewGuid(), CourseId = adminCourseId, StudentUserId = studentId, Status = LmsStatuses.Active, EnrolledAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();

            tenantContext.Set(otherTenantId, TenantRoles.Owner);
            db.Courses.Add(NewCourse(foreignCourseId, ownerId, "Foreign lifecycle course", LmsStatuses.Draft));
            await db.SaveChangesAsync();
        }

        using var ownerClient = CreateClient();
        using var adminClient = CreateClient();
        using var teacherClient = CreateClient();
        using var studentClient = CreateClient();
        await LoginAsync(ownerClient, ownerEmail);
        await LoginAsync(adminClient, adminEmail);
        await LoginAsync(teacherClient, teacherEmail);
        await LoginAsync(studentClient, studentEmail);

        var ownerCoursePath = $"/api/v1/tenant/owner/courses/{ownerCourseId}";
        var adminCoursePath = $"/api/v1/tenant/admin/courses/{adminCourseId}";
        var studentListPath = "/api/v1/tenant/student/courses";

        var initiallyVisible = await GetForTenantAsync(studentClient, studentListPath, tenantId);
        Assert.Equal(HttpStatusCode.OK, initiallyVisible.StatusCode);
        var initialCourses = await initiallyVisible.Content.ReadFromJsonAsync<JsonElement>();
        Assert.DoesNotContain(initialCourses.EnumerateArray(), x => x.GetProperty("id").GetGuid() == ownerCourseId);
        Assert.DoesNotContain(initialCourses.EnumerateArray(), x => x.GetProperty("id").GetGuid() == adminCourseId);

        var archiveDraft = await SendWithCsrfAsync(ownerClient, HttpMethod.Post, ownerCoursePath + "/archive", tenantId);
        Assert.Equal(HttpStatusCode.Conflict, archiveDraft.StatusCode);

        var publishOwner = await SendWithCsrfAsync(ownerClient, HttpMethod.Post, ownerCoursePath + "/publish", tenantId);
        Assert.Equal(HttpStatusCode.OK, publishOwner.StatusCode);
        Assert.Equal(LmsStatuses.Published, (await publishOwner.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        var studentCanOpenPublished = await GetForTenantAsync(studentClient,
            $"/api/v1/tenant/student/courses/{ownerCourseId}", tenantId);
        Assert.Equal(HttpStatusCode.OK, studentCanOpenPublished.StatusCode);

        var republish = await SendWithCsrfAsync(ownerClient, HttpMethod.Post, ownerCoursePath + "/publish", tenantId);
        Assert.Equal(HttpStatusCode.Conflict, republish.StatusCode);

        var unpublishOwner = await SendWithCsrfAsync(ownerClient, HttpMethod.Post, ownerCoursePath + "/unpublish", tenantId);
        Assert.Equal(HttpStatusCode.OK, unpublishOwner.StatusCode);
        Assert.Equal(LmsStatuses.Draft, (await unpublishOwner.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        var republishAfterUnpublish = await SendWithCsrfAsync(ownerClient, HttpMethod.Post, ownerCoursePath + "/publish", tenantId);
        Assert.Equal(HttpStatusCode.OK, republishAfterUnpublish.StatusCode);

        var archiveOwner = await SendWithCsrfAsync(ownerClient, HttpMethod.Post, ownerCoursePath + "/archive", tenantId);
        Assert.Equal(HttpStatusCode.OK, archiveOwner.StatusCode);
        Assert.Equal(LmsStatuses.Archived, (await archiveOwner.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        var studentCannotOpenArchived = await GetForTenantAsync(studentClient,
            $"/api/v1/tenant/student/courses/{ownerCourseId}", tenantId);
        Assert.Equal(HttpStatusCode.NotFound, studentCannotOpenArchived.StatusCode);

        var publishAdmin = await SendWithCsrfAsync(adminClient, HttpMethod.Post, adminCoursePath + "/publish", tenantId);
        Assert.Equal(HttpStatusCode.OK, publishAdmin.StatusCode);
        var unpublishAdmin = await SendWithCsrfAsync(adminClient, HttpMethod.Post, adminCoursePath + "/unpublish", tenantId);
        Assert.Equal(HttpStatusCode.OK, unpublishAdmin.StatusCode);
        var republishAdmin = await SendWithCsrfAsync(adminClient, HttpMethod.Post, adminCoursePath + "/publish", tenantId);
        Assert.Equal(HttpStatusCode.OK, republishAdmin.StatusCode);
        var archiveAdmin = await SendWithCsrfAsync(adminClient, HttpMethod.Post, adminCoursePath + "/archive", tenantId);
        Assert.Equal(HttpStatusCode.OK, archiveAdmin.StatusCode);

        var archiveMissingCourse = await SendWithCsrfAsync(ownerClient, HttpMethod.Post,
            $"/api/v1/tenant/owner/courses/{Guid.NewGuid()}/archive", tenantId);
        Assert.Equal(HttpStatusCode.NotFound, archiveMissingCourse.StatusCode);

        var teacherPublishedPath = $"/api/v1/tenant/teacher/courses/{teacherCourseId}";
        var deletePublishedTeacherCourse = await SendWithCsrfAsync(teacherClient, HttpMethod.Delete, teacherPublishedPath, tenantId);
        Assert.Equal(HttpStatusCode.Conflict, deletePublishedTeacherCourse.StatusCode);
        var unpublishTeacherCourse = await SendWithCsrfAsync(teacherClient, HttpMethod.Post, teacherPublishedPath + "/unpublish", tenantId);
        Assert.Equal(HttpStatusCode.OK, unpublishTeacherCourse.StatusCode);
        var deleteUnpublishedTeacherCourse = await SendWithCsrfAsync(teacherClient, HttpMethod.Delete, teacherPublishedPath, tenantId);
        Assert.Equal(HttpStatusCode.NoContent, deleteUnpublishedTeacherCourse.StatusCode);

        var teacherPublish = await SendWithCsrfAsync(teacherClient, HttpMethod.Post, ownerCoursePath + "/publish", tenantId);
        Assert.Equal(HttpStatusCode.Forbidden, teacherPublish.StatusCode);
        var studentPublish = await SendWithCsrfAsync(studentClient, HttpMethod.Post, ownerCoursePath + "/publish", tenantId);
        Assert.Equal(HttpStatusCode.Forbidden, studentPublish.StatusCode);

        var crossTenantPublish = await SendWithCsrfAsync(ownerClient, HttpMethod.Post,
            $"/api/v1/tenant/owner/courses/{foreignCourseId}/publish", tenantId);
        Assert.Equal(HttpStatusCode.NotFound, crossTenantPublish.StatusCode);

        var archivedList = await GetForTenantAsync(studentClient, studentListPath, tenantId);
        Assert.Equal(HttpStatusCode.OK, archivedList.StatusCode);
        var remainingCourses = await archivedList.Content.ReadFromJsonAsync<JsonElement>();
        Assert.DoesNotContain(remainingCourses.EnumerateArray(), x => x.GetProperty("id").GetGuid() == ownerCourseId);
        Assert.DoesNotContain(remainingCourses.EnumerateArray(), x => x.GetProperty("id").GetGuid() == adminCourseId);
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

    private static async Task<HttpResponseMessage> SendWithCsrfAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        Guid tenantId)
    {
        var csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, csrfResponse.StatusCode);
        using var csrfJson = JsonDocument.Parse(await csrfResponse.Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-CSRF-TOKEN", csrfJson.RootElement.GetProperty("requestToken").GetString());
        request.Headers.Add("X-Tenant-Id", tenantId.ToString());
        return await client.SendAsync(request);
    }
}

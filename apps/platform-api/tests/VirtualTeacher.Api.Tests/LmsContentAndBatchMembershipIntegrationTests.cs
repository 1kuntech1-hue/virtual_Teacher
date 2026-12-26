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

public sealed class LmsContentAndBatchMembershipIntegrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;
    public LmsContentAndBatchMembershipIntegrationTests(TestWebApplicationFactory factory) => _factory = factory;

    [Fact]
    public async Task CourseContentAndBatchMembership_AreRoleAndTenantScoped()
    {
        await _factory.InitializeDatabaseAsync();
        var suffix = Guid.NewGuid().ToString("N");
        var tenantId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();
        var otherTeacherId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var ownerEmail = $"content-owner-{suffix}@example.com";
        var teacherEmail = $"content-teacher-{suffix}@example.com";
        var otherTeacherEmail = $"content-other-teacher-{suffix}@example.com";
        var studentEmail = $"content-student-{suffix}@example.com";
        var courseId = Guid.NewGuid();
        var batchId = Guid.NewGuid();

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<ApplicationDbContext>();
            var tenantContext = services.GetRequiredService<ITenantContext>();
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            db.Tenants.Add(new Tenant { Id = tenantId, Name = $"Content Tenant {suffix}", Slug = $"content-{suffix}", CreatedAtUtc = DateTimeOffset.UtcNow });
            foreach (var user in new[]
            {
                new ApplicationUser { Id = ownerId, UserName = ownerEmail, Email = ownerEmail, DisplayName = "Content Owner", CreatedAtUtc = DateTimeOffset.UtcNow },
                new ApplicationUser { Id = teacherId, UserName = teacherEmail, Email = teacherEmail, DisplayName = "Assigned Teacher", CreatedAtUtc = DateTimeOffset.UtcNow },
                new ApplicationUser { Id = otherTeacherId, UserName = otherTeacherEmail, Email = otherTeacherEmail, DisplayName = "Other Teacher", CreatedAtUtc = DateTimeOffset.UtcNow },
                new ApplicationUser { Id = studentId, UserName = studentEmail, Email = studentEmail, DisplayName = "Content Student", CreatedAtUtc = DateTimeOffset.UtcNow }
            })
            {
                var result = await userManager.CreateAsync(user, "Test!Pass12345");
                Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(x => x.Description)));
            }
            db.TenantMemberships.AddRange(
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = ownerId, Role = TenantRoles.Owner, JoinedAtUtc = DateTimeOffset.UtcNow },
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = teacherId, Role = TenantRoles.Teacher, JoinedAtUtc = DateTimeOffset.UtcNow },
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = otherTeacherId, Role = TenantRoles.Teacher, JoinedAtUtc = DateTimeOffset.UtcNow },
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = studentId, Role = TenantRoles.Student, JoinedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            tenantContext.Set(tenantId, TenantRoles.Owner);
            db.Courses.Add(new Course { Id = courseId, Title = "Published test course", Description = "Course for content integration test", Status = LmsStatuses.Draft, CreatedByUserId = ownerId, CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow });
            db.CourseTeachers.Add(new CourseTeacher { Id = Guid.NewGuid(), CourseId = courseId, TeacherUserId = teacherId, AssignedByUserId = ownerId, AssignedAtUtc = DateTimeOffset.UtcNow });
            db.CourseEnrollments.Add(new CourseEnrollment { Id = Guid.NewGuid(), CourseId = courseId, StudentUserId = studentId, Status = LmsStatuses.Active, EnrolledAtUtc = DateTimeOffset.UtcNow });
            db.Batches.Add(new Batch { Id = batchId, Name = $"Content Batch {suffix}", Description = "", Status = LmsStatuses.Planned, CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        using var owner = CreateClient();
        using var teacher = CreateClient();
        using var otherTeacher = CreateClient();
        using var student = CreateClient();
        await LoginAsync(owner, ownerEmail);
        await LoginAsync(teacher, teacherEmail);
        await LoginAsync(otherTeacher, otherTeacherEmail);
        await LoginAsync(student, studentEmail);

        var ownerRoot = $"/api/v1/tenant/owner/courses/{courseId}/content";
        var teacherRoot = $"/api/v1/tenant/teacher/courses/{courseId}/content";
        var studentRoot = $"/api/v1/tenant/student/courses/{courseId}/content";

        var chapterCreate = await SendJsonAsync(owner, HttpMethod.Post, ownerRoot + "/chapters", tenantId,
            new { title = "Introduction", description = "Start here", sequence = 1 });
        Assert.Equal(HttpStatusCode.Created, chapterCreate.StatusCode);
        var chapterId = (await chapterCreate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var teacherChapterList = await GetForTenantAsync(teacher, teacherRoot + "/chapters", tenantId);
        Assert.Equal(HttpStatusCode.OK, teacherChapterList.StatusCode);
        var unassignedTeacher = await SendJsonAsync(otherTeacher, HttpMethod.Post, teacherRoot + "/chapters", tenantId,
            new { title = "Forbidden chapter", description = "", sequence = 2 });
        Assert.Equal(HttpStatusCode.NotFound, unassignedTeacher.StatusCode);

        var publishedLesson = await SendJsonAsync(teacher, HttpMethod.Post,
            teacherRoot + $"/chapters/{chapterId}/lessons", tenantId,
            new { title = "Lesson one", description = "Published lesson", content = "Lesson body", contentType = "Text", sequence = 1, durationMinutes = 15 });
        Assert.Equal(HttpStatusCode.Created, publishedLesson.StatusCode);
        var lessonId = (await publishedLesson.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var unpublishedLesson = await SendJsonAsync(owner, HttpMethod.Post,
            ownerRoot + $"/chapters/{chapterId}/lessons", tenantId,
            new { title = "Hidden lesson", description = "", content = "Not visible", contentType = "Text", sequence = 2, durationMinutes = 5 });
        Assert.Equal(HttpStatusCode.Created, unpublishedLesson.StatusCode);
        var hiddenLessonId = (await unpublishedLesson.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var publishLesson = await SendJsonAsync(owner, HttpMethod.Put,
            ownerRoot + $"/chapters/{chapterId}/lessons/{lessonId}/publication", tenantId,
            new { isPublished = true });
        Assert.Equal(HttpStatusCode.OK, publishLesson.StatusCode);

        var material = await SendJsonAsync(owner, HttpMethod.Post, ownerRoot + "/materials", tenantId,
            new { fileName = "lesson-notes.pdf", contentType = "application/pdf", sizeBytes = 1024, storageKey = "tenant/course/notes-1", chapterId, lessonId });
        Assert.Equal(HttpStatusCode.Created, material.StatusCode);

        var publishCourse = await SendWithCsrfAsync(owner, HttpMethod.Post,
            $"/api/v1/tenant/owner/courses/{courseId}/publish", tenantId);
        Assert.Equal(HttpStatusCode.OK, publishCourse.StatusCode);

        var lockedChapterUpdate = await SendJsonAsync(owner, HttpMethod.Put,
            ownerRoot + $"/chapters/{chapterId}", tenantId,
            new { title = "Changed after publish", description = "Should be blocked", sequence = 1 });
        Assert.Equal(HttpStatusCode.Conflict, lockedChapterUpdate.StatusCode);

        var studentLessons = await GetForTenantAsync(student, studentRoot + $"/chapters/{chapterId}/lessons", tenantId);
        Assert.Equal(HttpStatusCode.OK, studentLessons.StatusCode);
        var visibleLessons = await studentLessons.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(visibleLessons.EnumerateArray(), x => x.GetProperty("id").GetGuid() == lessonId);
        Assert.DoesNotContain(visibleLessons.EnumerateArray(), x => x.GetProperty("id").GetGuid() == hiddenLessonId);

        var studentMaterials = await GetForTenantAsync(student, studentRoot + "/materials", tenantId);
        Assert.Equal(HttpStatusCode.OK, studentMaterials.StatusCode);
        var materialJson = await studentMaterials.Content.ReadAsStringAsync();
        Assert.Contains("lesson-notes.pdf", materialJson);
        Assert.False(materialJson.Contains("storageKey", StringComparison.OrdinalIgnoreCase));

        var memberAdd = await SendJsonAsync(owner, HttpMethod.Post, $"/api/v1/tenant/owner/batches/{batchId}/members", tenantId,
            new { userId = studentId, role = TenantRoles.Student });
        Assert.Equal(HttpStatusCode.Created, memberAdd.StatusCode);
        var duplicateMember = await SendJsonAsync(owner, HttpMethod.Post, $"/api/v1/tenant/owner/batches/{batchId}/members", tenantId,
            new { userId = studentId, role = TenantRoles.Student });
        Assert.Equal(HttpStatusCode.Conflict, duplicateMember.StatusCode);
        var teacherMemberAdd = await SendJsonAsync(owner, HttpMethod.Post, $"/api/v1/tenant/owner/batches/{batchId}/members", tenantId,
            new { userId = teacherId, role = TenantRoles.Teacher });
        Assert.Equal(HttpStatusCode.Created, teacherMemberAdd.StatusCode);
        var members = await GetForTenantAsync(owner, $"/api/v1/tenant/owner/batches/{batchId}/members", tenantId);
        Assert.Equal(HttpStatusCode.OK, members.StatusCode);
        var memberRows = await members.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, memberRows.GetArrayLength());

        var removeMember = await SendWithCsrfAsync(owner, HttpMethod.Delete,
            $"/api/v1/tenant/owner/batches/{batchId}/members/{studentId}", tenantId);
        Assert.Equal(HttpStatusCode.NoContent, removeMember.StatusCode);

        var activateBatch = await SendJsonAsync(owner, HttpMethod.Put,
            $"/api/v1/tenant/owner/batches/{batchId}/status", tenantId, new { status = LmsStatuses.Active });
        Assert.Equal(HttpStatusCode.OK, activateBatch.StatusCode);
        var completeBatch = await SendJsonAsync(owner, HttpMethod.Put,
            $"/api/v1/tenant/owner/batches/{batchId}/status", tenantId, new { status = LmsStatuses.Completed });
        Assert.Equal(HttpStatusCode.OK, completeBatch.StatusCode);
        var reopenCompletedBatch = await SendJsonAsync(owner, HttpMethod.Put,
            $"/api/v1/tenant/owner/batches/{batchId}/status", tenantId, new { status = LmsStatuses.Planned });
        Assert.Equal(HttpStatusCode.Conflict, reopenCompletedBatch.StatusCode);
        var studentCannotManageBatch = await SendJsonAsync(student, HttpMethod.Post,
            $"/api/v1/tenant/owner/batches/{batchId}/members", tenantId,
            new { userId = studentId, role = TenantRoles.Student });
        Assert.Equal(HttpStatusCode.Forbidden, studentCannotManageBatch.StatusCode);
    }

    private HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });

    private static async Task LoginAsync(HttpClient client, string email)
    {
        var csrf = await client.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, csrf.StatusCode);
        using var json = JsonDocument.Parse(await csrf.Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email, password = "Test!Pass12345", rememberMe = false })
        };
        request.Headers.Add("X-CSRF-TOKEN", json.RootElement.GetProperty("requestToken").GetString());
        var response = await client.SendAsync(request);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Login failed: HTTP {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static Task<HttpResponseMessage> GetForTenantAsync(HttpClient client, string path, Guid tenantId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Tenant-Id", tenantId.ToString());
        return client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendJsonAsync(HttpClient client, HttpMethod method, string path, Guid tenantId, object body)
    {
        var csrf = await client.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, csrf.StatusCode);
        using var json = JsonDocument.Parse(await csrf.Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", json.RootElement.GetProperty("requestToken").GetString());
        request.Headers.Add("X-Tenant-Id", tenantId.ToString());
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendWithCsrfAsync(HttpClient client, HttpMethod method, string path, Guid tenantId)
    {
        var csrf = await client.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, csrf.StatusCode);
        using var json = JsonDocument.Parse(await csrf.Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-CSRF-TOKEN", json.RootElement.GetProperty("requestToken").GetString());
        request.Headers.Add("X-Tenant-Id", tenantId.ToString());
        return await client.SendAsync(request);
    }
}

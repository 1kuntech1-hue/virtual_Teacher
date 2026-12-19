using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using VirtualTeacher.Api.Auth;
using VirtualTeacher.Api.Data;

public sealed class RoleAuthorizationIntegrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public RoleAuthorizationIntegrationTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task EachInstitutionRole_CanAccessOnlyItsOwnCourseApiNamespace()
    {
        await _factory.InitializeDatabaseAsync();

        var suffix = Guid.NewGuid().ToString("N");
        var tenantId = Guid.NewGuid();
        var users = new Dictionary<string, (string Email, string Role)>
        {
            ["owner"] = ($"owner-{suffix}@example.com", TenantRoles.Owner),
            ["admin"] = ($"admin-{suffix}@example.com", TenantRoles.Admin),
            ["teacher"] = ($"teacher-{suffix}@example.com", TenantRoles.Teacher),
            ["student"] = ($"student-{suffix}@example.com", TenantRoles.Student),
            ["reviewer"] = ($"reviewer-{suffix}@example.com", TenantRoles.Reviewer)
        };

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<ApplicationDbContext>();
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

            db.Tenants.Add(new Tenant
            {
                Id = tenantId,
                Name = $"Authorization Test {suffix}",
                Slug = $"authz-{suffix}",
                CreatedAtUtc = DateTimeOffset.UtcNow
            });

            foreach (var entry in users.Values)
            {
                var user = new ApplicationUser
                {
                    Id = Guid.NewGuid(),
                    UserName = entry.Email,
                    Email = entry.Email,
                    DisplayName = $"Test {entry.Role}",
                    CreatedAtUtc = DateTimeOffset.UtcNow
                };

                var result = await userManager.CreateAsync(user, "Test!Pass12345");
                Assert.True(result.Succeeded,
                    $"Could not create {entry.Role} test user: {string.Join("; ", result.Errors.Select(x => x.Description))}");

                db.TenantMemberships.Add(new TenantMembership
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    UserId = user.Id,
                    Role = entry.Role,
                    JoinedAtUtc = DateTimeOffset.UtcNow
                });
            }

            await db.SaveChangesAsync();
        }

        var clients = new Dictionary<string, HttpClient>();
        try
        {
            foreach (var entry in users)
            {
                var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
                {
                    HandleCookies = true,
                    AllowAutoRedirect = false
                });
                clients.Add(entry.Key, client);
                await LoginAsync(client, entry.Value.Email);
            }

            var expectedRoutes = new Dictionary<string, string>
            {
                ["owner"] = "/api/v1/tenant/owner/courses",
                ["admin"] = "/api/v1/tenant/admin/courses",
                ["teacher"] = "/api/v1/tenant/teacher/courses",
                ["student"] = "/api/v1/tenant/student/courses"
            };

            foreach (var entry in expectedRoutes)
            {
                var response = await GetForTenantAsync(clients[entry.Key], entry.Value, tenantId);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            // A role cannot call another role's endpoint, even with a valid tenant membership.
            var forbiddenChecks = new[]
            {
                (User: "student", Path: "/api/v1/tenant/owner/courses"),
                (User: "teacher", Path: "/api/v1/tenant/admin/courses"),
                (User: "admin", Path: "/api/v1/tenant/owner/courses"),
                (User: "owner", Path: "/api/v1/tenant/admin/courses"),
                (User: "reviewer", Path: "/api/v1/tenant/student/courses"),
                (User: "reviewer", Path: "/api/v1/tenant/owner/courses")
            };

            foreach (var check in forbiddenChecks)
            {
                var response = await GetForTenantAsync(clients[check.User], check.Path, tenantId);
                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            }
        }
        finally
        {
            foreach (var client in clients.Values)
                client.Dispose();
        }
    }

    private static async Task LoginAsync(HttpClient client, string email)
    {
        var csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, csrfResponse.StatusCode);

        using var csrfJson = JsonDocument.Parse(await csrfResponse.Content.ReadAsStringAsync());
        var token = csrfJson.RootElement.GetProperty("requestToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(token));

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new
            {
                email,
                password = "Test!Pass12345",
                rememberMe = false
            })
        };
        request.Headers.Add("X-CSRF-TOKEN", token);

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task<HttpResponseMessage> GetForTenantAsync(
        HttpClient client, string path, Guid tenantId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Tenant-Id", tenantId.ToString());
        return client.SendAsync(request);
    }
}

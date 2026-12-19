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

public sealed class LmsBatchManagementIntegrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public LmsBatchManagementIntegrationTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task OwnerAndAdminCanManageBatches_BatchAccessIsTenantAndRoleScoped()
    {
        await _factory.InitializeDatabaseAsync();

        var suffix = Guid.NewGuid().ToString("N");
        var tenantId = Guid.NewGuid();
        var otherTenantId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();
        var ownerEmail = $"batch-owner-{suffix}@example.com";
        var adminEmail = $"batch-admin-{suffix}@example.com";
        var teacherEmail = $"batch-teacher-{suffix}@example.com";
        var foreignBatchId = Guid.NewGuid();

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<ApplicationDbContext>();
            var tenantContext = services.GetRequiredService<ITenantContext>();
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

            db.Tenants.AddRange(
                new Tenant { Id = tenantId, Name = $"Batch Tenant {suffix}", Slug = $"batch-{suffix}", CreatedAtUtc = DateTimeOffset.UtcNow },
                new Tenant { Id = otherTenantId, Name = $"Other Batch Tenant {suffix}", Slug = $"other-batch-{suffix}", CreatedAtUtc = DateTimeOffset.UtcNow });

            foreach (var user in new[]
            {
                new ApplicationUser { Id = ownerId, UserName = ownerEmail, Email = ownerEmail, DisplayName = "Batch Owner", CreatedAtUtc = DateTimeOffset.UtcNow },
                new ApplicationUser { Id = adminId, UserName = adminEmail, Email = adminEmail, DisplayName = "Batch Admin", CreatedAtUtc = DateTimeOffset.UtcNow },
                new ApplicationUser { Id = teacherId, UserName = teacherEmail, Email = teacherEmail, DisplayName = "Batch Teacher", CreatedAtUtc = DateTimeOffset.UtcNow }
            })
            {
                var result = await userManager.CreateAsync(user, "Test!Pass12345");
                Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(x => x.Description)));
            }

            db.TenantMemberships.AddRange(
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = ownerId, Role = TenantRoles.Owner, JoinedAtUtc = DateTimeOffset.UtcNow },
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = adminId, Role = TenantRoles.Admin, JoinedAtUtc = DateTimeOffset.UtcNow },
                new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId, UserId = teacherId, Role = TenantRoles.Teacher, JoinedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();

            tenantContext.Set(otherTenantId, TenantRoles.Owner);
            db.Batches.Add(new Batch
            {
                Id = foreignBatchId,
                Name = "Foreign batch",
                Description = "Must not be visible to the first tenant",
                Status = LmsStatuses.Planned,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        using var ownerClient = CreateClient();
        using var adminClient = CreateClient();
        using var teacherClient = CreateClient();
        await LoginAsync(ownerClient, ownerEmail);
        await LoginAsync(adminClient, adminEmail);
        await LoginAsync(teacherClient, teacherEmail);

        const string ownerPath = "/api/v1/tenant/owner/batches";
        const string adminPath = "/api/v1/tenant/admin/batches";
        var createBody = new
        {
            name = "Morning Python Batch",
            description = "Weekday beginner cohort",
            startsOn = new DateOnly(2027, 1, 10),
            endsOn = new DateOnly(2027, 3, 10)
        };

        var create = await SendJsonAsync(ownerClient, HttpMethod.Post, ownerPath, tenantId, createBody);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var batchId = created.GetProperty("id").GetGuid();
        Assert.Equal(LmsStatuses.Planned, created.GetProperty("status").GetString());

        var duplicate = await SendJsonAsync(ownerClient, HttpMethod.Post, ownerPath, tenantId, createBody);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var invalidDates = await SendJsonAsync(ownerClient, HttpMethod.Post, ownerPath, tenantId, new
        {
            name = "Invalid dates",
            description = "",
            startsOn = new DateOnly(2027, 4, 10),
            endsOn = new DateOnly(2027, 4, 1)
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidDates.StatusCode);

        var list = await GetForTenantAsync(adminClient, adminPath, tenantId);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var batches = await list.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(batches.EnumerateArray(), x => x.GetProperty("id").GetGuid() == batchId);
        Assert.DoesNotContain(batches.EnumerateArray(), x => x.GetProperty("id").GetGuid() == foreignBatchId);

        var update = await SendJsonAsync(ownerClient, HttpMethod.Put, $"{ownerPath}/{batchId}", tenantId, new
        {
            name = "Morning Python Batch - Updated",
            description = "Updated cohort description",
            startsOn = new DateOnly(2027, 1, 15),
            endsOn = new DateOnly(2027, 3, 15)
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal("Morning Python Batch - Updated",
            (await update.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("name").GetString());

        var get = await GetForTenantAsync(adminClient, $"{adminPath}/{batchId}", tenantId);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);

        var missing = await GetForTenantAsync(ownerClient, $"{ownerPath}/{foreignBatchId}", tenantId);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var teacherDenied = await GetForTenantAsync(teacherClient, ownerPath, tenantId);
        Assert.Equal(HttpStatusCode.Forbidden, teacherDenied.StatusCode);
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

    private static async Task<HttpResponseMessage> SendJsonAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        Guid tenantId,
        object body)
    {
        var csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, csrfResponse.StatusCode);
        using var csrfJson = JsonDocument.Parse(await csrfResponse.Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("X-CSRF-TOKEN", csrfJson.RootElement.GetProperty("requestToken").GetString());
        request.Headers.Add("X-Tenant-Id", tenantId.ToString());
        return await client.SendAsync(request);
    }
}

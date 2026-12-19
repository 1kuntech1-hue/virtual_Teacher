using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

public sealed class AuthIntegrationTests : IClassFixture<TestWebApplicationFactory>, IDisposable
{
    private readonly HttpClient _client;

    public AuthIntegrationTests(TestWebApplicationFactory factory)
    {
        _client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            HandleCookies = true,
            AllowAutoRedirect = false
        });
    }

    private async Task<HttpResponseMessage> PostWithCsrfAsync(string path, object body)
    {
        var csrfResponse = await _client.GetAsync("/api/v1/auth/csrf");
        var csrfContent = await csrfResponse.Content.ReadAsStringAsync();

        if (!csrfResponse.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"CSRF request failed: HTTP {(int)csrfResponse.StatusCode}. Response: {csrfContent}");
        }

        using var csrf = JsonDocument.Parse(csrfContent);
        var token = csrf.RootElement.GetProperty("requestToken").GetString();

        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body)
        };

        request.Headers.Add("X-CSRF-TOKEN", token);

        return await _client.SendAsync(request);
    }

    [Fact]
    public async Task Registration_CreatesOwnerAndLogoutInvalidatesSession()
    {
        var unique = Guid.NewGuid().ToString("N");
        var email = $"integration-{unique}@example.com";

        var registration = await PostWithCsrfAsync("/api/v1/auth/register", new
        {
            email,
            password = "Test!Pass12345",
            displayName = "Integration Owner",
            tenantName = "Integration Institution",
            tenantSlug = $"test-{unique}"
        });

        var registrationBodyText =
            await registration.Content.ReadAsStringAsync();

        Assert.True(
            registration.StatusCode == HttpStatusCode.Created,
            $"Registration returned HTTP {(int)registration.StatusCode}: {registrationBodyText}");

        var registrationBody = await registration.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(email, registrationBody.GetProperty("user").GetProperty("email").GetString());
        Assert.Equal("Owner", registrationBody.GetProperty("tenant").GetProperty("role").GetString());

        var me = await _client.GetAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        var logout = await PostWithCsrfAsync("/api/v1/auth/logout", new { });
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var afterLogout = await _client.GetAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [Fact]
    public async Task Registration_RejectsWeakPassword()
    {
        var unique = Guid.NewGuid().ToString("N");

        var response = await PostWithCsrfAsync("/api/v1/auth/register", new
        {
            email = $"weak-{unique}@example.com",
            password = "123",
            displayName = "Weak Password User",
            tenantName = "Weak Password Institution",
            tenantSlug = $"weak-{unique}"
        });

        var responseBodyText =
            await response.Content.ReadAsStringAsync();

        Assert.True(
            response.StatusCode == HttpStatusCode.BadRequest,
            $"Weak-password registration returned HTTP {(int)response.StatusCode}: {responseBodyText}");
    }

    [Fact]
    public async Task OwnerCanCreateTeacherStudentOrAdminAccountInsideOwnTenant()
    {
        var unique = Guid.NewGuid().ToString("N");
        var ownerEmail = $"owner-{unique}@example.com";
        var registration = await PostWithCsrfAsync("/api/v1/auth/register", new
        {
            email = ownerEmail,
            password = "Test!Pass12345",
            displayName = "Account Owner",
            tenantName = "Account Creation Academy",
            tenantSlug = $"accounts-{unique}"
        });
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        var registrationBody = await registration.Content.ReadFromJsonAsync<JsonElement>();
        var tenantId = registrationBody.GetProperty("tenant").GetProperty("id").GetString();
        Assert.False(string.IsNullOrWhiteSpace(tenantId));

        var csrfResponse = await _client.GetAsync("/api/v1/auth/csrf");
        using var csrf = JsonDocument.Parse(await csrfResponse.Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tenant/members/accounts")
        {
            Content = JsonContent.Create(new
            {
                email = $"teacher-{unique}@example.com",
                displayName = "New Teacher",
                password = "Teacher!Pass12345",
                role = "Teacher"
            })
        };
        request.Headers.Add("X-CSRF-TOKEN", csrf.RootElement.GetProperty("requestToken").GetString());
        request.Headers.Add("X-Tenant-Id", tenantId);
        var created = await _client.SendAsync(request);
        var responseText = await created.Content.ReadAsStringAsync();
        Assert.True(created.StatusCode == HttpStatusCode.Created,
            $"Create-member-account returned HTTP {(int)created.StatusCode}: {responseText}");
        using var createdJson = JsonDocument.Parse(responseText);
        Assert.Equal("Teacher", createdJson.RootElement.GetProperty("role").GetString());
        Assert.Equal($"teacher-{unique}@example.com", createdJson.RootElement.GetProperty("email").GetString());
    }

    public void Dispose()
    {
        _client.Dispose();
    }
}

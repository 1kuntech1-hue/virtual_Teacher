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
    public async Task Registration_CreatesStudentAndLogoutInvalidatesSession()
    {
        var unique = Guid.NewGuid().ToString("N");
        var email = $"integration-{unique}@example.com";

        var registration = await PostWithCsrfAsync("/api/v1/auth/register", new
        {
            email,
            password = "Test!Pass12345",
            displayName = "Integration Student"
        });

        var registrationBodyText = await registration.Content.ReadAsStringAsync();
        Assert.True(
            registration.StatusCode == HttpStatusCode.Created,
            $"Registration returned HTTP {(int)registration.StatusCode}: {registrationBodyText}");

        using var registrationBody = JsonDocument.Parse(registrationBodyText);
        Assert.Equal(email, registrationBody.RootElement.GetProperty("email").GetString());
        Assert.Equal("Student", registrationBody.RootElement.GetProperty("role").GetString());
        Assert.Empty(registrationBody.RootElement.GetProperty("memberships").EnumerateArray());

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
            displayName = "Weak Password User"
        });

        var responseBodyText = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode == HttpStatusCode.BadRequest,
            $"Weak-password registration returned HTTP {(int)response.StatusCode}: {responseBodyText}");
    }

    [Fact]
    public async Task PublicRegistration_DoesNotCreateTenantOrGrantOwnerRole()
    {
        var unique = Guid.NewGuid().ToString("N");
        var email = $"public-student-{unique}@example.com";

        var registration = await PostWithCsrfAsync("/api/v1/auth/register", new
        {
            email,
            password = "Test!Pass12345",
            displayName = "Public Student"
        });

        var responseText = await registration.Content.ReadAsStringAsync();
        Assert.True(
            registration.StatusCode == HttpStatusCode.Created,
            $"Registration returned HTTP {(int)registration.StatusCode}: {responseText}");

        using var response = JsonDocument.Parse(responseText);
        Assert.Equal("Student", response.RootElement.GetProperty("role").GetString());
        Assert.Empty(response.RootElement.GetProperty("memberships").EnumerateArray());
        Assert.False(response.RootElement.TryGetProperty("tenant", out _));
    }

    public void Dispose()
    {
        _client.Dispose();
    }
}

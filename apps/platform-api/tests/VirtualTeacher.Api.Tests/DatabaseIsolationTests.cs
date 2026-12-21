using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VirtualTeacher.Api.Data;

public sealed class DatabaseIsolationTests(
    TestWebApplicationFactory factory)
    : IClassFixture<TestWebApplicationFactory>
{
    [Fact]
    public async Task TestHost_ConnectsOnlyToTestDatabase()
    {
        await factory.InitializeDatabaseAsync();

        await using var scope = factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        var databaseName = db.Database.GetDbConnection().Database;

        Assert.True(databaseName.EndsWith("_test", StringComparison.OrdinalIgnoreCase),
            $"The test host must connect to a dedicated *_test database, but connected to '{databaseName}'.");
        Assert.True(await db.Database.CanConnectAsync());
    }
}

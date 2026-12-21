using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VirtualTeacher.Api.Data;

public sealed class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString =
        Environment.GetEnvironmentVariable("VT_TEST_DB_CONNECTION")
        ?? throw new InvalidOperationException(
            "VT_TEST_DB_CONNECTION environment variable is required.");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
	
	builder.ConfigureLogging(logging =>
	{
    		logging.ClearProviders();
    		logging.AddConsole();
    		logging.SetMinimumLevel(LogLevel.Debug);
	});

        builder.ConfigureAppConfiguration((context, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _connectionString
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
            services.RemoveAll<ApplicationDbContext>();

            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseMySQL(_connectionString));
        });
    }

    public async Task InitializeDatabaseAsync()
    {
        await using var scope = Services.CreateAsyncScope();

        var db = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        await db.Database.EnsureCreatedAsync();
        // EnsureCreated does not add tables to an existing test database.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS OnlineCourseEnrollments (
                Id CHAR(36) NOT NULL PRIMARY KEY,
                TenantId CHAR(36) NOT NULL,
                CourseId CHAR(36) NOT NULL,
                StudentUserId CHAR(36) NOT NULL,
                Status VARCHAR(20) NOT NULL,
                EnrolledAtUtc DATETIME(6) NOT NULL,
                UNIQUE INDEX IX_OnlineCourseEnrollments_TenantId_CourseId_StudentUserId (TenantId, CourseId, StudentUserId),
                INDEX IX_OnlineCourseEnrollments_StudentUserId_Status_EnrolledAtUtc (StudentUserId, Status, EnrolledAtUtc),
                CONSTRAINT FK_OnlineCourseEnrollments_Courses_TenantId_CourseId
                    FOREIGN KEY (TenantId, CourseId) REFERENCES Courses (TenantId, Id),
                CONSTRAINT FK_OnlineCourseEnrollments_AspNetUsers_StudentUserId
                    FOREIGN KEY (StudentUserId) REFERENCES AspNetUsers (Id)
            ) CHARACTER SET utf8mb4;
            """);
    }
}

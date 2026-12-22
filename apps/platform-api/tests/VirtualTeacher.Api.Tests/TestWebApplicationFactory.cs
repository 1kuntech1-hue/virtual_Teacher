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
            CREATE TABLE IF NOT EXISTS TeacherCoursePlans (
                Id CHAR(36) NOT NULL PRIMARY KEY,
                TenantId CHAR(36) NOT NULL,
                CourseId CHAR(36) NOT NULL,
                PlanJson LONGTEXT NOT NULL,
                UpdatedAtUtc DATETIME(6) NOT NULL,
                UNIQUE INDEX IX_TeacherCoursePlans_TenantId_CourseId (TenantId, CourseId),
                CONSTRAINT FK_TeacherCoursePlans_Courses_TenantId_CourseId
                    FOREIGN KEY (TenantId, CourseId) REFERENCES Courses (TenantId, Id) ON DELETE CASCADE
            ) CHARACTER SET utf8mb4;
            """);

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

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS TeacherAvatarProfiles (
                Id CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL PRIMARY KEY,
                UserId CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL,
                DisplayName VARCHAR(120) NOT NULL,
                TeachingLanguage VARCHAR(40) NOT NULL,
                Status VARCHAR(32) NOT NULL,
                ConsentVersion VARCHAR(80) NULL,
                ConsentGrantedAtUtc DATETIME(6) NULL,
                ConsentRevokedAtUtc DATETIME(6) NULL,
                CreatedAtUtc DATETIME(6) NOT NULL,
                UpdatedAtUtc DATETIME(6) NOT NULL,
                UNIQUE INDEX IX_TeacherAvatarProfiles_UserId (UserId)
            ) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;

            CREATE TABLE IF NOT EXISTS TeacherAvatarConsentEvents (
                Id CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL PRIMARY KEY,
                ProfileId CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL,
                UserId CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL,
                ConsentVersion VARCHAR(80) NOT NULL,
                Action VARCHAR(20) NOT NULL,
                Statement VARCHAR(2000) NOT NULL,
                CreatedAtUtc DATETIME(6) NOT NULL,
                INDEX IX_TeacherAvatarConsentEvents_ProfileId_CreatedAtUtc (ProfileId, CreatedAtUtc)
            ) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;

            CREATE TABLE IF NOT EXISTS TeacherAvatarMedia (
                Id CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL PRIMARY KEY,
                ProfileId CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL,
                UserId CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL,
                OriginalFileName VARCHAR(255) NOT NULL,
                StorageKey VARCHAR(512) NOT NULL,
                MediaType VARCHAR(20) NOT NULL,
                ContentType VARCHAR(120) NOT NULL,
                SizeBytes BIGINT NOT NULL,
                Sha256 VARCHAR(64) NOT NULL,
                Status VARCHAR(32) NOT NULL,
                UploadedAtUtc DATETIME(6) NOT NULL,
                INDEX IX_TeacherAvatarMedia_UserId_UploadedAtUtc (UserId, UploadedAtUtc)
            ) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;

            CREATE TABLE IF NOT EXISTS TeacherAvatarProcessingJobs (
                Id CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL PRIMARY KEY,
                ProfileId CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL,
                UserId CHAR(36) COLLATE utf8mb4_0900_ai_ci NOT NULL,
                MediaId CHAR(36) COLLATE utf8mb4_0900_ai_ci NULL,
                JobType VARCHAR(40) NOT NULL,
                Provider VARCHAR(80) NOT NULL,
                Status VARCHAR(40) NOT NULL,
                Message VARCHAR(1000) NOT NULL,
                CreatedAtUtc DATETIME(6) NOT NULL,
                UpdatedAtUtc DATETIME(6) NOT NULL,
                INDEX IX_TeacherAvatarProcessingJobs_UserId_CreatedAtUtc (UserId, CreatedAtUtc)
            ) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;
            """);
    }
}

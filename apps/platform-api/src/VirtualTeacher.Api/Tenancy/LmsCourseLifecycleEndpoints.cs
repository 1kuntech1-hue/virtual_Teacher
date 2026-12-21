using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Lms;

namespace VirtualTeacher.Api.Tenancy;

public static class LmsCourseLifecycleEndpoints
{
    public static async Task<IResult> PublishCourse(
        Guid courseId,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        CancellationToken ct)
    {
        var course = await db.Courses.SingleOrDefaultAsync(x => x.Id == courseId, ct);
        if (course is null)
            return Results.NotFound(new { error = "Course was not found in this institution." });
        if (tenant.Role == TenantRoles.Teacher && course.CreatedByUserId != GetUserId(http))
            return Results.NotFound();

        if (course.Status != LmsStatuses.Draft)
            return Results.Conflict(new { error = "Only draft courses can be published." });

        course.Status = LmsStatuses.Published;
        course.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        return Results.Ok(new { course.Id, course.Status, course.UpdatedAtUtc });
    }

    public static async Task<IResult> ArchiveCourse(
        Guid courseId,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        CancellationToken ct)
    {
        var course = await db.Courses.SingleOrDefaultAsync(x => x.Id == courseId, ct);
        if (course is null)
            return Results.NotFound(new { error = "Course was not found in this institution." });
        if (tenant.Role == TenantRoles.Teacher && course.CreatedByUserId != GetUserId(http))
            return Results.NotFound();

        if (course.Status != LmsStatuses.Published)
            return Results.Conflict(new { error = "Only published courses can be archived." });

        course.Status = LmsStatuses.Archived;
        course.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        return Results.Ok(new { course.Id, course.Status, course.UpdatedAtUtc });
    }
}

    private static Guid GetUserId(HttpContext http) =>
        Guid.TryParse(http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var id)
            ? id : throw new InvalidOperationException("Authenticated user id is unavailable.");

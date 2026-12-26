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

    public static async Task<IResult> UnpublishCourse(
        Guid courseId,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        CancellationToken ct)
    {
        var course = await db.Courses.SingleOrDefaultAsync(x => x.Id == courseId, ct);
        if (course is null) return Results.NotFound();
        if (tenant.Role == TenantRoles.Teacher && course.CreatedByUserId != GetUserId(http))
            return Results.NotFound();
        if (course.Status != LmsStatuses.Published)
            return Results.Conflict(new { error = "Only published courses can be unpublished." });

        course.Status = LmsStatuses.Draft;
        course.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { course.Id, course.Status, course.UpdatedAtUtc });
    }

    public static async Task<IResult> DeleteCourse(
        Guid courseId,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        CancellationToken ct)
    {
        var course = await db.Courses.SingleOrDefaultAsync(x => x.Id == courseId, ct);
        if (course is null) return Results.NotFound();
        if (tenant.Role == TenantRoles.Teacher && course.CreatedByUserId != GetUserId(http))
            return Results.NotFound();

        if (course.Status == LmsStatuses.Published)
            return Results.Conflict(new { error = "Published courses cannot be deleted. Unpublish the course first." });

        var hasEnrollments = await db.CourseEnrollments.AnyAsync(x => x.CourseId == courseId, ct)
            || await db.OnlineCourseEnrollments.AnyAsync(x => x.CourseId == courseId, ct);
        if (hasEnrollments)
            return Results.Conflict(new { error = "This course has enrolment records. Withdraw its learners before deleting it." });
        if (await db.CourseMaterials.AnyAsync(x => x.CourseId == courseId, ct))
            return Results.Conflict(new { error = "Remove the course's uploaded materials before deleting it." });

        var chapterIds = await db.Chapters.Where(x => x.CourseId == courseId).Select(x => x.Id).ToListAsync(ct);
        var lessons = await db.Lessons.Where(x => chapterIds.Contains(x.ChapterId)).ToListAsync(ct);
        db.Lessons.RemoveRange(lessons);
        db.Chapters.RemoveRange(await db.Chapters.Where(x => x.CourseId == courseId).ToListAsync(ct));
        db.CourseTeachers.RemoveRange(await db.CourseTeachers.Where(x => x.CourseId == courseId).ToListAsync(ct));
        db.Courses.Remove(course);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static Guid GetUserId(HttpContext http) =>
        Guid.TryParse(http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var id)
            ? id : throw new InvalidOperationException("Authenticated user id is unavailable.");
}

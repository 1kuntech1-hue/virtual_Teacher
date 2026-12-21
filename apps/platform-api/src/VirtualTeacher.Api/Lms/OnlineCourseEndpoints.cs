using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Data;

namespace VirtualTeacher.Api.Lms;

public static class OnlineCourseEndpoints
{
    private static Guid UserId(HttpContext http) =>
        Guid.TryParse(http.User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id)
            ? id : throw new InvalidOperationException("Authenticated user id is unavailable.");

    private static async Task<bool> IsStudentAccount(Guid userId, ApplicationDbContext db, CancellationToken ct)
    {
        // A public self-registered account has no institution membership and is a Student.
        // Institution members may enrol only when they have a Student membership.
        var memberships = await db.TenantMemberships.AsNoTracking()
            .Where(x => x.UserId == userId).Select(x => x.Role).ToListAsync(ct);
        return memberships.Count == 0 || memberships.Contains("Student", StringComparer.Ordinal);
    }

    public static async Task<IResult> ListPublished(
        ApplicationDbContext db, CancellationToken ct)
    {
        var courses = await db.Courses.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Status == LmsStatuses.Published)
            .OrderByDescending(x => x.UpdatedAtUtc)
            .Select(x => new
            {
                x.Id, x.TenantId, x.Title, x.Description, x.CreatedAtUtc, x.UpdatedAtUtc,
                institution = db.Tenants.Where(t => t.Id == x.TenantId).Select(t => t.Name).FirstOrDefault() ?? "Virtual Teacher",
                teacher = db.CourseTeachers.IgnoreQueryFilters().Where(a => a.TenantId == x.TenantId && a.CourseId == x.Id)
                    .Join(db.Users, a => a.TeacherUserId, u => u.Id, (a, u) => u.DisplayName).FirstOrDefault()
                    ?? db.Users.Where(u => u.Id == x.CreatedByUserId).Select(u => u.DisplayName).FirstOrDefault()
                    ?? "Course instructor",
                chapterCount = db.Chapters.IgnoreQueryFilters().Count(c => c.TenantId == x.TenantId && c.CourseId == x.Id),
                lessonCount = db.Lessons.IgnoreQueryFilters().Count(l =>
                    l.TenantId == x.TenantId && l.IsPublished &&
                    db.Chapters.IgnoreQueryFilters().Any(c => c.Id == l.ChapterId && c.TenantId == x.TenantId && c.CourseId == x.Id))
            }).ToListAsync(ct);
        return Results.Ok(courses);
    }

    public static async Task<IResult> GetPublished(
        Guid courseId, ApplicationDbContext db, CancellationToken ct)
    {
        var course = await db.Courses.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Id == courseId && x.Status == LmsStatuses.Published)
            .Select(x => new
            {
                x.Id, x.TenantId, x.Title, x.Description, x.CreatedAtUtc, x.UpdatedAtUtc,
                institution = db.Tenants.Where(t => t.Id == x.TenantId).Select(t => t.Name).FirstOrDefault() ?? "Virtual Teacher",
                teacher = db.Users.Where(u => u.Id == x.CreatedByUserId).Select(u => u.DisplayName).FirstOrDefault() ?? "Course instructor",
                chapters = db.Chapters.IgnoreQueryFilters().Where(c => c.TenantId == x.TenantId && c.CourseId == x.Id)
                    .OrderBy(c => c.Sequence).Select(c => new
                    {
                        c.Id, c.Title, c.Description, c.Sequence,
                        lessons = db.Lessons.IgnoreQueryFilters().Where(l =>
                            l.TenantId == x.TenantId && l.ChapterId == c.Id && l.IsPublished)
                            .OrderBy(l => l.Sequence)
                            .Select(l => new { l.Id, l.Title, l.Description, l.ContentType, l.Sequence, l.DurationMinutes })
                    })
            }).SingleOrDefaultAsync(ct);
        return course is null ? Results.NotFound() : Results.Ok(course);
    }

    public static async Task<IResult> Enrol(
        Guid courseId, ApplicationDbContext db, HttpContext http, CancellationToken ct)
    {
        var userId = UserId(http);
        if (!await IsStudentAccount(userId, db, ct))
            return Results.Json(new { error = "Only student accounts can enrol in courses." }, statusCode: 403);

        var course = await db.Courses.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Id == courseId && x.Status == LmsStatuses.Published)
            .Select(x => new { x.Id, x.TenantId }).SingleOrDefaultAsync(ct);
        if (course is null) return Results.NotFound(new { error = "Published course was not found." });

        var existing = await db.OnlineCourseEnrollments.AnyAsync(
            x => x.TenantId == course.TenantId && x.CourseId == courseId && x.StudentUserId == userId, ct);
        if (existing) return Results.Conflict(new { error = "You are already enrolled in this course." });

        var enrollment = new OnlineCourseEnrollment
        {
            Id = Guid.NewGuid(), TenantId = course.TenantId, CourseId = courseId,
            StudentUserId = userId, Status = "Active", EnrolledAtUtc = DateTimeOffset.UtcNow
        };
        db.OnlineCourseEnrollments.Add(enrollment);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            return Results.Conflict(new { error = "You are already enrolled in this course." });
        }
        return Results.Created($"/api/v1/student/courses/{courseId}", new
        {
            enrollment.Id, enrollment.CourseId, enrollment.Status, enrollment.EnrolledAtUtc
        });
    }

    public static async Task<IResult> ListMine(
        ApplicationDbContext db, HttpContext http, CancellationToken ct)
    {
        var userId = UserId(http);
        if (!await IsStudentAccount(userId, db, ct))
            return Results.Json(new { error = "Only student accounts can view online enrolments." }, statusCode: 403);

        var courses = await db.OnlineCourseEnrollments.AsNoTracking()
            .Where(e => e.StudentUserId == userId && e.Status == "Active")
            .Join(db.Courses.IgnoreQueryFilters().AsNoTracking(),
                e => new { e.TenantId, e.CourseId },
                c => new { c.TenantId, CourseId = c.Id },
                (e, c) => new
                {
                    enrollmentId = e.Id, e.EnrolledAtUtc, enrollmentStatus = e.Status,
                    courseId = c.Id, c.Title, c.Description, courseStatus = c.Status,
                    institution = db.Tenants.Where(t => t.Id == c.TenantId).Select(t => t.Name).FirstOrDefault() ?? "Virtual Teacher",
                    teacher = db.CourseTeachers.IgnoreQueryFilters().Where(a => a.TenantId == c.TenantId && a.CourseId == c.Id)
                        .Join(db.Users, a => a.TeacherUserId, u => u.Id, (a, u) => u.DisplayName).FirstOrDefault()
                        ?? db.Users.Where(u => u.Id == c.CreatedByUserId).Select(u => u.DisplayName).FirstOrDefault()
                        ?? "Course instructor"
                })
            .OrderByDescending(x => x.EnrolledAtUtc).ToListAsync(ct);
        return Results.Ok(courses);
    }
}

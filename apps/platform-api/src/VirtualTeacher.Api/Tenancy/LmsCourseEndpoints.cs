using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Lms;

namespace VirtualTeacher.Api.Tenancy;

public static class LmsCourseEndpoints
{
    public static async Task<IResult> ListCourses(
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        CancellationToken ct)
    {
        if (tenant.Role is not (TenantRoles.Owner or TenantRoles.Admin or TenantRoles.Teacher or TenantRoles.Student))
            return Results.Forbid();

        var tenantId = tenant.TenantId!.Value;
        var currentUserId = tenant.Role == TenantRoles.Teacher ? GetUserId(http) : Guid.Empty;
        var query = db.Courses.AsNoTracking();

        if (tenant.Role == TenantRoles.Teacher)
        {
            query = query.Where(course => db.CourseTeachers.Any(assignment =>
                assignment.TenantId == tenantId &&
                assignment.CourseId == course.Id &&
                assignment.TeacherUserId == currentUserId) || course.CreatedByUserId == currentUserId);
        }
        else if (tenant.Role == TenantRoles.Student)
        {
            var userId = GetUserId(http);
            query = query.Where(course =>
                course.Status == LmsStatuses.Published &&
                db.CourseEnrollments.Any(enrollment =>
                    enrollment.TenantId == tenantId &&
                    enrollment.CourseId == course.Id &&
                    enrollment.StudentUserId == userId &&
                    enrollment.Status == LmsStatuses.Active));
        }

        var courses = await query.OrderBy(x => x.Title)
            .Select(x => new { x.Id, x.Title, x.Description, x.Status, x.CreatedAtUtc, x.UpdatedAtUtc, CanManage = tenant.Role != TenantRoles.Teacher || x.CreatedByUserId == currentUserId })
            .ToListAsync(ct);
        return Results.Ok(courses);
    }

    public static async Task<IResult> CreateCourse(
        CreateCourseRequest request,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        CancellationToken ct)
    {
        var title = request.Title?.Trim();
        var description = request.Description?.Trim() ?? "";

        if (string.IsNullOrWhiteSpace(title) || title.Length > 160 || description.Length > 4000)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["title"] = ["Title is required and must be at most 160 characters."],
                ["description"] = ["Description must be at most 4000 characters."]
            });

        var course = new Course
        {
            Id = Guid.NewGuid(),
            Title = title,
            Description = description,
            Status = LmsStatuses.Draft,
            CreatedByUserId = GetUserId(http),
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };

        db.Courses.Add(course);
        if (tenant.Role == TenantRoles.Teacher)
        {
            var teacherId = GetUserId(http);
            db.CourseTeachers.Add(new CourseTeacher
            {
                Id = Guid.NewGuid(),
                CourseId = course.Id,
                TeacherUserId = teacherId,
                AssignedByUserId = teacherId,
                AssignedAtUtc = DateTimeOffset.UtcNow
            });
        }
        await db.SaveChangesAsync(ct);

        return Results.Created($"/api/v1/tenant/courses/{course.Id}",
            new { course.Id, course.Title, course.Description, course.Status, course.CreatedAtUtc });
    }

    public static async Task<IResult> GetCourse(
        Guid courseId,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        CancellationToken ct)
    {
        var course = await db.Courses.AsNoTracking()
            .Where(x => x.Id == courseId)
            .Select(x => new { x.Id, x.Title, x.Description, x.Status, x.CreatedAtUtc, x.UpdatedAtUtc, x.CreatedByUserId })
            .SingleOrDefaultAsync(ct);

        if (course is null)
            return Results.NotFound();

        if (tenant.Role == TenantRoles.Teacher)
        {
            var userId = GetUserId(http);
            var assigned = await db.CourseTeachers.AnyAsync(x =>
                x.CourseId == courseId && x.TeacherUserId == userId, ct) || course.CreatedByUserId == userId;
            if (!assigned)
                return Results.NotFound();
        }
        else if (tenant.Role == TenantRoles.Student)
        {
            var userId = GetUserId(http);
            var enrolled = await db.CourseEnrollments.AnyAsync(x =>
                x.CourseId == courseId && x.StudentUserId == userId && x.Status == LmsStatuses.Active, ct);
            if (!enrolled || course.Status != LmsStatuses.Published)
                return Results.NotFound();
        }
        else if (tenant.Role is not (TenantRoles.Owner or TenantRoles.Admin))
        {
            return Results.Forbid();
        }

        return Results.Ok(course);
    }

    private static Guid GetUserId(HttpContext http)
    {
        var value = http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(value, out var userId)
            ? userId
            : throw new InvalidOperationException("Authenticated user id is unavailable.");
    }
}

public sealed record CreateCourseRequest(string Title, string? Description);

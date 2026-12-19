using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Lms;

namespace VirtualTeacher.Api.Tenancy;

public static class LmsCourseEndpoints
{
    public static async Task<IResult> ListCourses(
        ApplicationDbContext db,
        ITenantContext tenant,
        CancellationToken ct)
    {
        var tenantId = tenant.TenantId!.Value;
        var query = db.Courses.AsNoTracking();

        if (tenant.Role == TenantRoles.Teacher)
        {
            var userId = GetUserId();
            query = query.Where(course => db.CourseTeachers.Any(assignment =>
                assignment.TenantId == tenantId &&
                assignment.CourseId == course.Id &&
                assignment.TeacherUserId == userId));
        }
        else if (tenant.Role == TenantRoles.Student)
        {
            var userId = GetUserId();
            query = query.Where(course =>
                course.Status == LmsStatuses.Published &&
                db.CourseEnrollments.Any(enrollment =>
                    enrollment.TenantId == tenantId &&
                    enrollment.CourseId == course.Id &&
                    enrollment.StudentUserId == userId &&
                    enrollment.Status == LmsStatuses.Active));
        }

        var courses = await query.OrderBy(x => x.Title)
            .Select(x => new { x.Id, x.Title, x.Description, x.Status, x.CreatedAtUtc, x.UpdatedAtUtc })
            .ToListAsync(ct);
        return Results.Ok(courses);
    }

    public static async Task<IResult> CreateCourse(
        CreateCourseRequest request,
        ApplicationDbContext db,
        ITenantContext tenant,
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
            CreatedByUserId = GetUserId(),
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };

        db.Courses.Add(course);
        await db.SaveChangesAsync(ct);

        return Results.Created($"/api/v1/tenant/courses/{course.Id}",
            new { course.Id, course.Title, course.Description, course.Status, course.CreatedAtUtc });
    }

    public static async Task<IResult> GetCourse(
        Guid courseId,
        ApplicationDbContext db,
        ITenantContext tenant,
        CancellationToken ct)
    {
        var course = await db.Courses.AsNoTracking()
            .Where(x => x.Id == courseId)
            .Select(x => new { x.Id, x.Title, x.Description, x.Status, x.CreatedAtUtc, x.UpdatedAtUtc })
            .SingleOrDefaultAsync(ct);

        if (course is null)
            return Results.NotFound();

        if (tenant.Role == TenantRoles.Teacher)
        {
            var userId = GetUserId();
            var assigned = await db.CourseTeachers.AnyAsync(x =>
                x.CourseId == courseId && x.TeacherUserId == userId, ct);
            if (!assigned)
                return Results.NotFound();
        }
        else if (tenant.Role == TenantRoles.Student)
        {
            var userId = GetUserId();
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

    private static Guid GetUserId()
    {
        var accessor = CurrentHttpContextAccessor.HttpContext;
        var value = accessor?.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(value, out var userId)
            ? userId
            : throw new InvalidOperationException("Authenticated user id is unavailable.");
    }

    private static IHttpContextAccessor CurrentHttpContextAccessor =>
        _httpContextAccessor ?? throw new InvalidOperationException("HttpContextAccessor is not registered.");

    private static IHttpContextAccessor? _httpContextAccessor;
}

public sealed record CreateCourseRequest(string Title, string? Description);

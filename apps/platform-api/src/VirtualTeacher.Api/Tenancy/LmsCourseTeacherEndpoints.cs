using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Lms;

namespace VirtualTeacher.Api.Tenancy;

public static class LmsCourseTeacherEndpoints
{
    public static async Task<IResult> ListTeachers(
        Guid courseId,
        ApplicationDbContext db,
        CancellationToken ct)
    {
        var courseExists = await db.Courses.AnyAsync(x => x.Id == courseId, ct);
        if (!courseExists)
            return Results.NotFound(new { error = "Course was not found in this institution." });

        var teachers = await (
            from assignment in db.CourseTeachers.AsNoTracking()
            join user in db.Users.AsNoTracking() on assignment.TeacherUserId equals user.Id
            where assignment.CourseId == courseId
            orderby user.DisplayName
            select new
            {
                userId = user.Id,
                user.Email,
                user.DisplayName,
                assignment.AssignedAtUtc
            }).ToListAsync(ct);

        return Results.Ok(teachers);
    }

    public static async Task<IResult> AssignTeacher(
        Guid courseId,
        AssignCourseTeacherRequest request,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        CancellationToken ct)
    {
        if (request.TeacherUserId == Guid.Empty)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["teacherUserId"] = ["A valid teacher user ID is required."]
            });

        var courseExists = await db.Courses.AnyAsync(x => x.Id == courseId, ct);
        if (!courseExists)
            return Results.NotFound(new { error = "Course was not found in this institution." });

        var tenantId = tenant.TenantId!.Value;
        var teacherIsMember = await db.TenantMemberships.AnyAsync(
            x => x.TenantId == tenantId &&
                 x.UserId == request.TeacherUserId &&
                 x.Role == TenantRoles.Teacher, ct);

        if (!teacherIsMember)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["teacherUserId"] = ["The selected user must have the Teacher role in this institution."]
            });

        var alreadyAssigned = await db.CourseTeachers.AnyAsync(
            x => x.CourseId == courseId && x.TeacherUserId == request.TeacherUserId, ct);
        if (alreadyAssigned)
            return Results.Conflict(new { error = "This teacher is already assigned to the course." });

        var actorValue = http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(actorValue, out var actorId))
            return Results.Unauthorized();

        var assignment = new CourseTeacher
        {
            Id = Guid.NewGuid(),
            CourseId = courseId,
            TeacherUserId = request.TeacherUserId,
            AssignedByUserId = actorId,
            AssignedAtUtc = DateTimeOffset.UtcNow
        };

        db.CourseTeachers.Add(assignment);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Covers a concurrent duplicate assignment or a membership/course change
            // between validation and persistence without leaking database details.
            return Results.Conflict(new { error = "The teacher could not be assigned. Refresh and verify the course and teacher membership." });
        }

        var teacher = await db.Users.AsNoTracking()
            .Where(x => x.Id == request.TeacherUserId)
            .Select(x => new { userId = x.Id, x.Email, x.DisplayName })
            .SingleAsync(ct);

        return Results.Created(
            $"/api/v1/tenant/courses/{courseId}/teachers/{request.TeacherUserId}",
            new { teacher.userId, teacher.Email, teacher.DisplayName, assignment.AssignedAtUtc });
    }

    public static async Task<IResult> RemoveTeacher(
        Guid courseId,
        Guid teacherUserId,
        ApplicationDbContext db,
        CancellationToken ct)
    {
        var assignment = await db.CourseTeachers.SingleOrDefaultAsync(
            x => x.CourseId == courseId && x.TeacherUserId == teacherUserId, ct);

        if (assignment is null)
            return Results.NotFound(new { error = "The teacher assignment was not found." });

        db.CourseTeachers.Remove(assignment);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
    // Teachers can discover courses in their own institution and opt into teaching them.
    // Owner/Admin approval is expressed by granting the user the Teacher institution role;
    // course selection itself belongs to the teacher.
    public static async Task<IResult> ListAvailableCourses(
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        CancellationToken ct)
    {
        var teacherId = UserId(http);
        var tenantId = tenant.TenantId!.Value;
        var courses = await db.Courses.AsNoTracking()
            .Where(course => course.Status != LmsStatuses.Archived &&
                !db.CourseTeachers.Any(assignment =>
                    assignment.TenantId == tenantId &&
                    assignment.CourseId == course.Id &&
                    assignment.TeacherUserId == teacherId))
            .OrderBy(course => course.Title)
            .Select(course => new
            {
                course.Id, course.Title, course.Description, course.Status,
                course.CreatedAtUtc, course.UpdatedAtUtc
            })
            .ToListAsync(ct);
        return Results.Ok(courses);
    }

    public static async Task<IResult> SelfAssign(
        Guid courseId,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        CancellationToken ct)
    {
        var teacherId = UserId(http);
        var tenantId = tenant.TenantId!.Value;
        var course = await db.Courses.SingleOrDefaultAsync(x => x.Id == courseId, ct);
        if (course is null || course.Status == LmsStatuses.Archived)
            return Results.NotFound(new { error = "This course is not available in your institution." });

        var isTeacher = await db.TenantMemberships.AnyAsync(x =>
            x.TenantId == tenantId && x.UserId == teacherId && x.Role == TenantRoles.Teacher, ct);
        if (!isTeacher) return Results.Forbid();

        var existing = await db.CourseTeachers.AnyAsync(x =>
            x.TenantId == tenantId && x.CourseId == courseId && x.TeacherUserId == teacherId, ct);
        if (existing) return Results.Conflict(new { error = "This course is already in your teaching list." });

        db.CourseTeachers.Add(new CourseTeacher
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            CourseId = courseId,
            TeacherUserId = teacherId,
            AssignedByUserId = teacherId,
            AssignedAtUtc = DateTimeOffset.UtcNow
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Results.Conflict(new { error = "The course could not be added. Refresh and try again." });
        }

        return Results.Ok(new { courseId, addedToMyCourses = true });
    }

    public static async Task<IResult> SelfUnassign(
        Guid courseId,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        CancellationToken ct)
    {
        var teacherId = UserId(http);
        var assignment = await db.CourseTeachers.SingleOrDefaultAsync(x =>
            x.TenantId == tenant.TenantId && x.CourseId == courseId && x.TeacherUserId == teacherId, ct);
        if (assignment is null) return Results.NotFound(new { error = "This course is not in your teaching list." });
        db.CourseTeachers.Remove(assignment);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static Guid UserId(HttpContext http)
    {
        var value = http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(value, out var userId)
            ? userId
            : throw new InvalidOperationException("Authenticated user id is unavailable.");
    }

}

public sealed record AssignCourseTeacherRequest(Guid TeacherUserId);

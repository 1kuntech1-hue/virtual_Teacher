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
}

public sealed record AssignCourseTeacherRequest(Guid TeacherUserId);

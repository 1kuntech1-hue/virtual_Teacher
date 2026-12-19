using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Lms;

namespace VirtualTeacher.Api.Tenancy;

public static class LmsCourseEnrollmentEndpoints
{
    public static async Task<IResult> ListStudents(
        Guid courseId,
        ApplicationDbContext db,
        CancellationToken ct)
    {
        var courseExists = await db.Courses.AnyAsync(x => x.Id == courseId, ct);
        if (!courseExists)
            return Results.NotFound(new { error = "Course was not found in this institution." });

        var students = await (
            from enrollment in db.CourseEnrollments.AsNoTracking()
            join user in db.Users.AsNoTracking() on enrollment.StudentUserId equals user.Id
            where enrollment.CourseId == courseId
            orderby user.DisplayName
            select new
            {
                userId = user.Id,
                user.Email,
                user.DisplayName,
                enrollment.Status,
                enrollment.EnrolledAtUtc,
                enrollment.CompletedAtUtc,
                enrollment.BatchId
            }).ToListAsync(ct);

        return Results.Ok(students);
    }

    public static async Task<IResult> EnrollStudent(
        Guid courseId,
        EnrollCourseStudentRequest request,
        ApplicationDbContext db,
        ITenantContext tenant,
        CancellationToken ct)
    {
        if (request.StudentUserId == Guid.Empty)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["studentUserId"] = ["A valid student user ID is required."]
            });

        var courseExists = await db.Courses.AnyAsync(x => x.Id == courseId, ct);
        if (!courseExists)
            return Results.NotFound(new { error = "Course was not found in this institution." });

        var tenantId = tenant.TenantId!.Value;
        var studentIsMember = await db.TenantMemberships.AnyAsync(
            x => x.TenantId == tenantId &&
                 x.UserId == request.StudentUserId &&
                 x.Role == TenantRoles.Student, ct);

        if (!studentIsMember)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["studentUserId"] = ["The selected user must have the Student role in this institution."]
            });

        if (request.BatchId is not null)
        {
            var batchExists = await db.Batches.AnyAsync(x => x.Id == request.BatchId.Value, ct);
            if (!batchExists)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["batchId"] = ["The selected batch was not found in this institution."]
                });
        }

        var existing = await db.CourseEnrollments.SingleOrDefaultAsync(
            x => x.CourseId == courseId && x.StudentUserId == request.StudentUserId, ct);

        if (existing is not null)
        {
            if (existing.Status != LmsStatuses.Withdrawn)
                return Results.Conflict(new { error = "This student already has an enrollment record for the course." });

            existing.Status = LmsStatuses.Active;
            existing.EnrolledAtUtc = DateTimeOffset.UtcNow;
            existing.CompletedAtUtc = null;
            existing.BatchId = request.BatchId;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                return Results.Conflict(new { error = "The enrollment could not be reactivated. Refresh and verify the student and course." });
            }

            return Results.Ok(new
            {
                enrollmentId = existing.Id,
                courseId = existing.CourseId,
                studentUserId = existing.StudentUserId,
                existing.Status,
                existing.EnrolledAtUtc,
                existing.BatchId
            });
        }

        var enrollment = new CourseEnrollment
        {
            Id = Guid.NewGuid(),
            CourseId = courseId,
            StudentUserId = request.StudentUserId,
            BatchId = request.BatchId,
            Status = LmsStatuses.Active,
            EnrolledAtUtc = DateTimeOffset.UtcNow
        };

        db.CourseEnrollments.Add(enrollment);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Results.Conflict(new { error = "The student could not be enrolled. Refresh and verify the course and student membership." });
        }

        return Results.Created(
            $"/api/v1/tenant/courses/{courseId}/students/{request.StudentUserId}",
            new
            {
                enrollmentId = enrollment.Id,
                courseId = enrollment.CourseId,
                studentUserId = enrollment.StudentUserId,
                enrollment.Status,
                enrollment.EnrolledAtUtc,
                enrollment.BatchId
            });
    }

    public static async Task<IResult> WithdrawStudent(
        Guid courseId,
        Guid studentUserId,
        ApplicationDbContext db,
        CancellationToken ct)
    {
        var enrollment = await db.CourseEnrollments.SingleOrDefaultAsync(
            x => x.CourseId == courseId && x.StudentUserId == studentUserId, ct);

        if (enrollment is null || enrollment.Status == LmsStatuses.Withdrawn)
            return Results.NotFound(new { error = "The active student enrollment was not found." });

        enrollment.Status = LmsStatuses.Withdrawn;
        enrollment.CompletedAtUtc = null;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}

public sealed record EnrollCourseStudentRequest(Guid StudentUserId, Guid? BatchId);

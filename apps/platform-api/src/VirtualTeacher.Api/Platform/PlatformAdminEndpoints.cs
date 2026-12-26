using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Auth;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Lms;

namespace VirtualTeacher.Api.Platform;

public sealed record AddPlatformTeacherRequest(Guid TenantId, string Email, string VerifiedByName);

public static class PlatformAdminEndpoints
{
    public static async Task<IResult> Overview(ApplicationDbContext db, CancellationToken ct)
    {
        var totalUsers = await db.Users.CountAsync(ct);
        var institutions = await db.Tenants.CountAsync(ct);
        var teachers = await db.TenantMemberships.CountAsync(x => x.Role == TenantRoles.Teacher, ct);
        var institutionStudents = await db.TenantMemberships.CountAsync(x => x.Role == TenantRoles.Student, ct);
        var onlineLearners = await db.Users.CountAsync(u => !db.TenantMemberships.Any(m => m.UserId == u.Id), ct);
        var publishedCourses = await db.Courses.IgnoreQueryFilters().CountAsync(x => x.Status == LmsStatuses.Published, ct);
        var activeOnlineEnrollments = await db.OnlineCourseEnrollments.CountAsync(x => x.Status == LmsStatuses.Active, ct);
        var activeInstitutionalStudentIds = db.CourseEnrollments.IgnoreQueryFilters()
            .Where(x => x.Status == LmsStatuses.Active).Select(x => x.StudentUserId);
        var activeOnlineStudentIds = db.OnlineCourseEnrollments
            .Where(x => x.Status == LmsStatuses.Active).Select(x => x.StudentUserId);
        var studentsActivelyLearning = await activeInstitutionalStudentIds
            .Concat(activeOnlineStudentIds).Distinct().CountAsync(ct);

        return Results.Ok(new
        {
            totalUsers,
            institutions,
            teachers,
            institutionStudents,
            onlineLearners,
            publishedCourses,
            activeOnlineEnrollments,
            studentsActivelyLearning
        });
    }

    public static async Task<IResult> ListInstitutions(ApplicationDbContext db, CancellationToken ct)
    {
        var items = await db.Tenants.AsNoTracking().OrderBy(x => x.Name)
            .Select(t => new
            {
                id = t.Id,
                name = t.Name,
                slug = t.Slug,
                createdAtUtc = t.CreatedAtUtc,
                memberCount = db.TenantMemberships.Count(m => m.TenantId == t.Id),
                teacherCount = db.TenantMemberships.Count(m => m.TenantId == t.Id && m.Role == TenantRoles.Teacher),
                studentCount = db.TenantMemberships.Count(m => m.TenantId == t.Id && m.Role == TenantRoles.Student),
                courseCount = db.Courses.IgnoreQueryFilters().Count(c => c.TenantId == t.Id),
                publishedCourseCount = db.Courses.IgnoreQueryFilters().Count(c => c.TenantId == t.Id && c.Status == LmsStatuses.Published)
            }).ToListAsync(ct);
        return Results.Ok(items);
    }

    public static async Task<IResult> ListTeachers(ApplicationDbContext db, CancellationToken ct)
    {
        var items = await (
            from membership in db.TenantMemberships.AsNoTracking()
            join user in db.Users.AsNoTracking() on membership.UserId equals user.Id
            join tenant in db.Tenants.AsNoTracking() on membership.TenantId equals tenant.Id
            where membership.Role == TenantRoles.Teacher
            orderby tenant.Name, user.DisplayName
            select new
            {
                membership.Id,
                tenantId = tenant.Id,
                institution = tenant.Name,
                userId = user.Id,
                user.Email,
                user.DisplayName,
                membership.JoinedAtUtc,
                assignedCourses = db.CourseTeachers.IgnoreQueryFilters()
                    .Count(a => a.TenantId == tenant.Id && a.TeacherUserId == user.Id),
                verifiedByName = db.TeacherRegistrationRequests.Where(r => r.UserId == user.Id && r.Status == "Approved")
                    .OrderByDescending(r => r.ReviewedAtUtc).Select(r => r.VerifiedByName).FirstOrDefault(),
                isBlocked = user.LockoutEnd != null && user.LockoutEnd > DateTimeOffset.UtcNow
            }).ToListAsync(ct);
        return Results.Ok(items);
    }

    public static async Task<IResult> ListTeacherRequests(ApplicationDbContext db, CancellationToken ct)
    {
        var items = await (from request in db.TeacherRegistrationRequests.AsNoTracking()
            join user in db.Users.AsNoTracking() on request.UserId equals user.Id
            orderby request.RequestedAtUtc descending
            select new
            {
                request.Id,
                userId = user.Id,
                user.DisplayName,
                user.Email,
                phoneNumber = request.PhoneNumber,
                request.Status,
                request.RequestedAtUtc,
                request.VerifiedByName,
                request.TenantId
            }).ToListAsync(ct);
        return Results.Ok(items);
    }

    public sealed record ApproveTeacherRequestBody(Guid TenantId, string VerifiedByName);

    public static async Task<IResult> ApproveTeacherRequest(
        Guid requestId, ApproveTeacherRequestBody body, ApplicationDbContext db, CancellationToken ct)
    {
        var verifier = body.VerifiedByName?.Trim();
        if (body.TenantId == Guid.Empty || string.IsNullOrWhiteSpace(verifier) || verifier.Length > 120)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["approval"] = ["Choose an institution and enter the name of the person who verified the teacher."]
            });
        if (!await db.Tenants.AnyAsync(x => x.Id == body.TenantId, ct))
            return Results.NotFound(new { error = "Institution not found." });

        var request = await db.TeacherRegistrationRequests.SingleOrDefaultAsync(x => x.Id == requestId, ct);
        if (request is null) return Results.NotFound(new { error = "Teacher request not found." });
        if (request.Status != "Pending") return Results.Conflict(new { error = "This teacher request has already been reviewed." });

        var membership = await db.TenantMemberships.SingleOrDefaultAsync(
            x => x.TenantId == body.TenantId && x.UserId == request.UserId, ct);
        if (membership is null)
            db.TenantMemberships.Add(new TenantMembership
            {
                Id = Guid.NewGuid(), TenantId = body.TenantId, UserId = request.UserId,
                Role = TenantRoles.Teacher, JoinedAtUtc = DateTimeOffset.UtcNow
            });
        else if (membership.Role == TenantRoles.Owner)
            return Results.Conflict(new { error = "An institution Owner cannot be changed to Teacher." });
        else membership.Role = TenantRoles.Teacher;

        request.Status = "Approved";
        request.TenantId = body.TenantId;
        request.VerifiedByName = verifier;
        request.ReviewedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { message = "Teacher verified and added.", verifiedByName = verifier });
    }

    public static async Task<IResult> BlockTeacher(
        Guid tenantId, Guid userId, ApplicationDbContext db, CancellationToken ct)
        => await SetTeacherBlocked(tenantId, userId, true, db, ct);

    public static async Task<IResult> UnblockTeacher(
        Guid tenantId, Guid userId, ApplicationDbContext db, CancellationToken ct)
        => await SetTeacherBlocked(tenantId, userId, false, db, ct);

    private static async Task<IResult> SetTeacherBlocked(
        Guid tenantId, Guid userId, bool blocked, ApplicationDbContext db, CancellationToken ct)
    {
        var isTeacher = await db.TenantMemberships.AnyAsync(
            x => x.TenantId == tenantId && x.UserId == userId && x.Role == TenantRoles.Teacher, ct);
        if (!isTeacher) return Results.NotFound(new { error = "Teacher membership was not found." });
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == userId, ct);
        if (user is null) return Results.NotFound(new { error = "Teacher account was not found." });
        user.LockoutEnabled = true;
        user.LockoutEnd = blocked ? DateTimeOffset.UtcNow.AddYears(100) : null;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { message = blocked ? "Teacher account blocked." : "Teacher account restored.", isBlocked = blocked });
    }

    public static async Task<IResult> ListOnlineLearners(ApplicationDbContext db, CancellationToken ct)
    {
        var items = await db.Users.AsNoTracking()
            .Where(user => !db.TenantMemberships.Any(m => m.UserId == user.Id))
            .OrderByDescending(user => user.CreatedAtUtc)
            .Select(user => new
            {
                user.Id,
                user.Email,
                user.DisplayName,
                user.CreatedAtUtc,
                enrolledCourses = db.OnlineCourseEnrollments.Count(e =>
                    e.StudentUserId == user.Id && e.Status == LmsStatuses.Active)
            }).ToListAsync(ct);
        return Results.Ok(items);
    }


    public static async Task<IResult> ListAccounts(ApplicationDbContext db, CancellationToken ct)
    {
        var items = await db.Users.AsNoTracking().OrderByDescending(x => x.CreatedAtUtc)
            .Select(user => new { user.Id, user.Email, user.DisplayName, user.CreatedAtUtc,
                institutionMemberships = db.TenantMemberships.Count(m => m.UserId == user.Id) })
            .ToListAsync(ct);
        return Results.Ok(items);
    }

    public static async Task<IResult> ListInstitutionStudents(ApplicationDbContext db, CancellationToken ct)
    {
        var items = await (from membership in db.TenantMemberships.AsNoTracking()
            join user in db.Users.AsNoTracking() on membership.UserId equals user.Id
            join tenant in db.Tenants.AsNoTracking() on membership.TenantId equals tenant.Id
            where membership.Role == TenantRoles.Student
            orderby tenant.Name, user.DisplayName
            select new { user.Id, user.Email, user.DisplayName, institution = tenant.Name, membership.JoinedAtUtc })
            .ToListAsync(ct);
        return Results.Ok(items);
    }

    public static async Task<IResult> ListActiveStudents(ApplicationDbContext db, CancellationToken ct)
    {
        var institutionalIds = db.CourseEnrollments.IgnoreQueryFilters()
            .Where(x => x.Status == LmsStatuses.Active).Select(x => x.StudentUserId);
        var onlineIds = db.OnlineCourseEnrollments
            .Where(x => x.Status == LmsStatuses.Active).Select(x => x.StudentUserId);
        var activeIds = institutionalIds.Concat(onlineIds).Distinct();
        var items = await (from user in db.Users.AsNoTracking()
            join studentId in activeIds on user.Id equals studentId
            orderby user.DisplayName
            select new { user.Id, user.Email, user.DisplayName,
                activeInstitutionalEnrollments = db.CourseEnrollments.IgnoreQueryFilters()
                    .Count(x => x.StudentUserId == user.Id && x.Status == LmsStatuses.Active),
                activeOnlineEnrollments = db.OnlineCourseEnrollments
                    .Count(x => x.StudentUserId == user.Id && x.Status == LmsStatuses.Active) })
            .ToListAsync(ct);
        return Results.Ok(items);
    }

    public static async Task<IResult> ListPublishedCourses(ApplicationDbContext db, CancellationToken ct)
    {
        var items = await (from course in db.Courses.IgnoreQueryFilters().AsNoTracking()
            join tenant in db.Tenants.AsNoTracking() on course.TenantId equals tenant.Id
            where course.Status == LmsStatuses.Published
            orderby course.Title
            select new { course.Id, course.Title, institution = tenant.Name, course.CreatedAtUtc })
            .ToListAsync(ct);
        return Results.Ok(items);
    }

    public static async Task<IResult> ListActiveEnrollments(ApplicationDbContext db, CancellationToken ct)
    {
        var items = await (from enrollment in db.OnlineCourseEnrollments.AsNoTracking()
            join user in db.Users.AsNoTracking() on enrollment.StudentUserId equals user.Id
            join course in db.Courses.IgnoreQueryFilters().AsNoTracking() on new { enrollment.TenantId, enrollment.CourseId } equals new { course.TenantId, CourseId = course.Id }
            join tenant in db.Tenants.AsNoTracking() on enrollment.TenantId equals tenant.Id
            where enrollment.Status == LmsStatuses.Active
            orderby tenant.Name, course.Title
            select new { student = user.DisplayName, email = user.Email, course = course.Title, institution = tenant.Name, enrolledAtUtc = enrollment.EnrolledAtUtc, source = "Online" })
            .ToListAsync(ct);
        return Results.Ok(items);
    }

    public static async Task<IResult> AddTeacher(
        AddPlatformTeacherRequest request,
        ApplicationDbContext db,
        CancellationToken ct)
    {
        var email = request.Email?.Trim();
        var verifier = request.VerifiedByName?.Trim();
        if (request.TenantId == Guid.Empty ||
            string.IsNullOrWhiteSpace(verifier) || verifier.Length > 120 ||
            string.IsNullOrWhiteSpace(email) ||
            email.Length > 256 ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["teacher"] = ["Choose an institution and enter a valid registered email address."]
            });

        if (!await db.Tenants.AnyAsync(x => x.Id == request.TenantId, ct))
            return Results.NotFound(new { error = "Institution not found." });

        var user = await db.Users.SingleOrDefaultAsync(x => x.Email != null && x.Email.ToLower() == email.ToLower(), ct);
        if (user is null)
            return Results.NotFound(new { error = "No account exists for this email. Ask the teacher to register first." });

        var membership = await db.TenantMemberships.SingleOrDefaultAsync(
            x => x.TenantId == request.TenantId && x.UserId == user.Id, ct);

        if (membership is null)
        {
            db.TenantMemberships.Add(new TenantMembership
            {
                Id = Guid.NewGuid(),
                TenantId = request.TenantId,
                UserId = user.Id,
                Role = TenantRoles.Teacher,
                JoinedAtUtc = DateTimeOffset.UtcNow
            });
        }
        else if (membership.Role == TenantRoles.Owner)
        {
            return Results.Conflict(new { error = "An institution Owner cannot be changed to Teacher from this screen." });
        }
        else
        {
            membership.Role = TenantRoles.Teacher;
        }

        var verification = await db.TeacherRegistrationRequests
            .Where(x => x.UserId == user.Id && x.Status == "Approved")
            .OrderByDescending(x => x.ReviewedAtUtc).FirstOrDefaultAsync(ct);
        if (verification is null)
        {
            verification = new TeacherRegistrationRequest
            {
                Id = Guid.NewGuid(), UserId = user.Id, PhoneNumber = user.PhoneNumber ?? "",
                Status = "Approved", RequestedAtUtc = DateTimeOffset.UtcNow
            };
            db.TeacherRegistrationRequests.Add(verification);
        }
        verification.Status = "Approved";
        verification.TenantId = request.TenantId;
        verification.VerifiedByName = verifier;
        verification.ReviewedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { message = "Teacher added to the institution.", userId = user.Id, email = user.Email, verifiedByName = verifier });
    }

    public static async Task<IResult> RemoveTeacher(
        Guid tenantId,
        Guid userId,
        ApplicationDbContext db,
        CancellationToken ct)
    {
        var membership = await db.TenantMemberships.SingleOrDefaultAsync(
            x => x.TenantId == tenantId && x.UserId == userId && x.Role == TenantRoles.Teacher, ct);
        if (membership is null)
            return Results.NotFound(new { error = "Teacher membership was not found." });

        var assignments = await db.CourseTeachers.IgnoreQueryFilters()
            .Where(x => x.TenantId == tenantId && x.TeacherUserId == userId).ToListAsync(ct);
        var batchMemberships = await db.BatchMemberships.IgnoreQueryFilters()
            .Where(x => x.TenantId == tenantId && x.UserId == userId && x.Role == TenantRoles.Teacher)
            .ToListAsync(ct);

        db.CourseTeachers.RemoveRange(assignments);
        db.BatchMemberships.RemoveRange(batchMemberships);
        db.TenantMemberships.Remove(membership);
        await db.SaveChangesAsync(ct);

        return Results.Ok(new { message = "Teacher removed from this institution. Their account and other institution memberships remain unchanged." });
    }
}

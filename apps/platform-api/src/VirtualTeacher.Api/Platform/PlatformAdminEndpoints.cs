using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Lms;

namespace VirtualTeacher.Api.Platform;

public sealed record AddPlatformTeacherRequest(Guid TenantId, string Email);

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
                    .Count(a => a.TenantId == tenant.Id && a.TeacherUserId == user.Id)
            }).ToListAsync(ct);
        return Results.Ok(items);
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
        var institutional = from enrollment in db.CourseEnrollments.IgnoreQueryFilters().AsNoTracking()
            join user in db.Users.AsNoTracking() on enrollment.StudentUserId equals user.Id
            join course in db.Courses.IgnoreQueryFilters().AsNoTracking() on new { enrollment.TenantId, enrollment.CourseId } equals new { course.TenantId, CourseId = course.Id }
            join tenant in db.Tenants.AsNoTracking() on enrollment.TenantId equals tenant.Id
            where enrollment.Status == LmsStatuses.Active
            select new { student = user.DisplayName, email = user.Email, course = course.Title, institution = tenant.Name, enrolledAtUtc = enrollment.EnrolledAtUtc, source = "Institution" };
        var online = from enrollment in db.OnlineCourseEnrollments.AsNoTracking()
            join user in db.Users.AsNoTracking() on enrollment.StudentUserId equals user.Id
            join course in db.Courses.IgnoreQueryFilters().AsNoTracking() on new { enrollment.TenantId, enrollment.CourseId } equals new { course.TenantId, CourseId = course.Id }
            join tenant in db.Tenants.AsNoTracking() on enrollment.TenantId equals tenant.Id
            where enrollment.Status == LmsStatuses.Active
            select new { student = user.DisplayName, email = user.Email, course = course.Title, institution = tenant.Name, enrolledAtUtc = enrollment.EnrolledAtUtc, source = "Online" };
        var items = await institutional.Concat(online).OrderBy(x => x.institution).ThenBy(x => x.course).ToListAsync(ct);
        return Results.Ok(items);
    }

    public static async Task<IResult> AddTeacher(
        AddPlatformTeacherRequest request,
        ApplicationDbContext db,
        CancellationToken ct)
    {
        var email = request.Email?.Trim();
        if (request.TenantId == Guid.Empty ||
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

        await db.SaveChangesAsync(ct);
        return Results.Ok(new { message = "Teacher added to the institution.", userId = user.Id, email = user.Email });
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

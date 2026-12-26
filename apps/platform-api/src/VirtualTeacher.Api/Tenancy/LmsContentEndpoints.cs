using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Lms;

namespace VirtualTeacher.Api.Tenancy;

public static class LmsContentEndpoints
{
    private static Guid UserId(HttpContext http) =>
        Guid.TryParse(http.User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id)
            ? id : throw new InvalidOperationException("Authenticated user id is unavailable.");

    private static async Task<IResult?> EnsureEditableCourse(Guid courseId, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        var course = await db.Courses.AsNoTracking().SingleOrDefaultAsync(x => x.Id == courseId, ct);
        if (course is null) return Results.NotFound();

        var canManage = tenant.Role is TenantRoles.Owner or TenantRoles.Admin ||
            (tenant.Role == TenantRoles.Teacher && (course.CreatedByUserId == UserId(http) || await db.CourseTeachers.AnyAsync(
                x => x.CourseId == courseId && x.TeacherUserId == UserId(http), ct)));
        if (!canManage) return Results.NotFound();

        if (course.Status != LmsStatuses.Draft)
            return Results.Conflict(new { error = "This course is locked. Unpublish it before making changes." });

        return null;
    }

    private static async Task<bool> CanReadCourse(Guid courseId, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        if (tenant.Role is TenantRoles.Owner or TenantRoles.Admin) return await db.Courses.AnyAsync(x => x.Id == courseId, ct);
        if (tenant.Role == TenantRoles.Teacher) return await db.Courses.AnyAsync(c => c.Id == courseId && c.CreatedByUserId == UserId(http), ct) || await db.CourseTeachers.AnyAsync(
            x => x.CourseId == courseId && x.TeacherUserId == UserId(http), ct);
        return tenant.Role == TenantRoles.Student && await db.Courses.AnyAsync(c =>
            c.Id == courseId && c.Status == LmsStatuses.Published &&
            db.CourseEnrollments.Any(e => e.CourseId == c.Id && e.StudentUserId == UserId(http) && e.Status == LmsStatuses.Active), ct);
    }

    public static async Task<IResult> UpdateCourse(Guid courseId, UpdateCourseRequest request, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        var access = await EnsureEditableCourse(courseId, db, tenant, http, ct);
        if (access is not null) return access;
        var course = await db.Courses.SingleOrDefaultAsync(x => x.Id == courseId, ct);
        if (course is null) return Results.NotFound();
        var title = request.Title?.Trim();
        var description = request.Description?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(title) || title.Length > 160 || description.Length > 4000)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["title"] = ["Title is required (maximum 160 characters)."], ["description"] = ["Description must not exceed 4000 characters."] });
        if (course.Status != LmsStatuses.Draft) return Results.Conflict(new { error = "Only draft courses can be edited." });
        course.Title = title;
        course.Description = description;
        course.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { course.Id, course.Title, course.Description, course.Status, course.UpdatedAtUtc });
    }

    public static async Task<IResult> ListChapters(Guid courseId, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        if (!await CanReadCourse(courseId, db, tenant, http, ct)) return Results.NotFound();
        var rows = await db.Chapters.AsNoTracking().Where(x => x.CourseId == courseId).OrderBy(x => x.Sequence)
            .Select(x => new { x.Id, x.CourseId, x.Title, x.Description, x.Sequence, x.CreatedAtUtc, x.UpdatedAtUtc }).ToListAsync(ct);
        return Results.Ok(rows);
    }

    public static async Task<IResult> CreateChapter(Guid courseId, ChapterRequest request, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        var access = await EnsureEditableCourse(courseId, db, tenant, http, ct);
        if (access is not null) return access;
        var error = ValidateTitle(request.Title, request.Description);
        if (error is not null) return error;
        if (request.Sequence < 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["sequence"] = ["Sequence cannot be negative."] });
        var now = DateTimeOffset.UtcNow;
        var item = new Chapter { Id = Guid.NewGuid(), CourseId = courseId, Title = request.Title.Trim(), Description = request.Description?.Trim() ?? "", Sequence = request.Sequence, CreatedAtUtc = now, UpdatedAtUtc = now };
        db.Chapters.Add(item);
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateException) { return Results.Conflict(new { error = "A chapter already uses this sequence." }); }
        return Results.Created($"/api/v1/tenant/courses/{courseId}/chapters/{item.Id}", item);
    }

    public static async Task<IResult> UpdateChapter(Guid courseId, Guid chapterId, ChapterRequest request, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        var access = await EnsureEditableCourse(courseId, db, tenant, http, ct);
        if (access is not null) return access;
        var item = await db.Chapters.SingleOrDefaultAsync(x => x.Id == chapterId && x.CourseId == courseId, ct);
        if (item is null) return Results.NotFound();
        var error = ValidateTitle(request.Title, request.Description);
        if (error is not null) return error;
        if (request.Sequence < 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["sequence"] = ["Sequence cannot be negative."] });
        item.Title = request.Title.Trim(); item.Description = request.Description?.Trim() ?? ""; item.Sequence = request.Sequence; item.UpdatedAtUtc = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateException) { return Results.Conflict(new { error = "A chapter already uses this sequence." }); }
        return Results.Ok(item);
    }

    public static async Task<IResult> DeleteChapter(Guid courseId, Guid chapterId, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        var access = await EnsureEditableCourse(courseId, db, tenant, http, ct);
        if (access is not null) return access;
        var item = await db.Chapters.SingleOrDefaultAsync(x => x.Id == chapterId && x.CourseId == courseId, ct);
        if (item is null) return Results.NotFound();
        if (await db.Lessons.AnyAsync(x => x.ChapterId == chapterId, ct) || await db.CourseMaterials.AnyAsync(x => x.ChapterId == chapterId, ct))
            return Results.Conflict(new { error = "Move or remove lessons and materials before deleting this chapter." });
        db.Chapters.Remove(item); await db.SaveChangesAsync(ct); return Results.NoContent();
    }

    public static async Task<IResult> ListLessons(Guid courseId, Guid chapterId, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        if (!await CanReadCourse(courseId, db, tenant, http, ct) || !await db.Chapters.AnyAsync(x => x.Id == chapterId && x.CourseId == courseId, ct)) return Results.NotFound();
        var lessonQuery = db.Lessons.AsNoTracking().Where(x => x.ChapterId == chapterId);
        if (tenant.Role == TenantRoles.Student) lessonQuery = lessonQuery.Where(x => x.IsPublished);
        var rows = await lessonQuery.OrderBy(x => x.Sequence)
            .Select(x => new { x.Id, x.ChapterId, x.Title, x.Description, x.Content, x.ContentType, x.Sequence, x.DurationMinutes, x.IsPublished, x.CreatedAtUtc, x.UpdatedAtUtc }).ToListAsync(ct);
        return Results.Ok(rows);
    }

    public static async Task<IResult> CreateLesson(Guid courseId, Guid chapterId, LessonRequest request, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        var access = await EnsureEditableCourse(courseId, db, tenant, http, ct);
        if (access is not null) return access;
        if (!await db.Chapters.AnyAsync(x => x.Id == chapterId && x.CourseId == courseId, ct)) return Results.NotFound();
        var error = ValidateLesson(request);
        if (error is not null) return error;
        var now = DateTimeOffset.UtcNow;
        var item = new Lesson { Id = Guid.NewGuid(), ChapterId = chapterId, Title = request.Title.Trim(), Description = request.Description?.Trim() ?? "", Content = request.Content, ContentType = request.ContentType, Sequence = request.Sequence, DurationMinutes = request.DurationMinutes, IsPublished = false, CreatedAtUtc = now, UpdatedAtUtc = now };
        db.Lessons.Add(item);
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateException) { return Results.Conflict(new { error = "A lesson already uses this sequence." }); }
        return Results.Created($"/api/v1/tenant/courses/{courseId}/chapters/{chapterId}/lessons/{item.Id}", item);
    }

    public static async Task<IResult> UpdateLesson(Guid courseId, Guid chapterId, Guid lessonId, LessonRequest request, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        var access = await EnsureEditableCourse(courseId, db, tenant, http, ct);
        if (access is not null) return access;
        var item = await db.Lessons.SingleOrDefaultAsync(x => x.Id == lessonId && x.ChapterId == chapterId, ct);
        if (item is null || !await db.Chapters.AnyAsync(x => x.Id == chapterId && x.CourseId == courseId, ct)) return Results.NotFound();
        var error = ValidateLesson(request);
        if (error is not null) return error;
        item.Title = request.Title.Trim(); item.Description = request.Description?.Trim() ?? ""; item.Content = request.Content; item.ContentType = request.ContentType; item.Sequence = request.Sequence; item.DurationMinutes = request.DurationMinutes; item.UpdatedAtUtc = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateException) { return Results.Conflict(new { error = "A lesson already uses this sequence." }); }
        return Results.Ok(item);
    }

    public static async Task<IResult> DeleteLesson(Guid courseId, Guid chapterId, Guid lessonId, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        var access = await EnsureEditableCourse(courseId, db, tenant, http, ct);
        if (access is not null) return access;
        var item = await db.Lessons.SingleOrDefaultAsync(x => x.Id == lessonId && x.ChapterId == chapterId, ct);
        if (item is null || !await db.Chapters.AnyAsync(x => x.Id == chapterId && x.CourseId == courseId, ct)) return Results.NotFound();
        if (await db.CourseMaterials.AnyAsync(x => x.LessonId == lessonId, ct)) return Results.Conflict(new { error = "Remove lesson materials before deleting this lesson." });
        db.Lessons.Remove(item); await db.SaveChangesAsync(ct); return Results.NoContent();
    }

    public static async Task<IResult> SetLessonPublication(Guid courseId, Guid chapterId, Guid lessonId, LessonPublicationRequest request, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        var access = await EnsureEditableCourse(courseId, db, tenant, http, ct);
        if (access is not null) return access;
        var item = await db.Lessons.SingleOrDefaultAsync(x => x.Id == lessonId && x.ChapterId == chapterId, ct);
        if (item is null || !await db.Chapters.AnyAsync(x => x.Id == chapterId && x.CourseId == courseId, ct)) return Results.NotFound();
        item.IsPublished = request.IsPublished; item.UpdatedAtUtc = DateTimeOffset.UtcNow; await db.SaveChangesAsync(ct);
        return Results.Ok(new { item.Id, item.IsPublished, item.UpdatedAtUtc });
    }

    public static async Task<IResult> ListBatchMembers(Guid batchId, ApplicationDbContext db, CancellationToken ct)
    {
        if (!await db.Batches.AnyAsync(x => x.Id == batchId, ct)) return Results.NotFound();
        var members = await (from membership in db.BatchMemberships.AsNoTracking()
            join user in db.Users.AsNoTracking() on membership.UserId equals user.Id
            where membership.BatchId == batchId
            orderby membership.Role, user.DisplayName
            select new { userId = user.Id, user.Email, user.DisplayName, membership.Role, membership.JoinedAtUtc }).ToListAsync(ct);
        return Results.Ok(members);
    }

    public static async Task<IResult> AddBatchMember(Guid batchId, BatchMemberRequest request, ApplicationDbContext db, ITenantContext tenant, CancellationToken ct)
    {
        if (request.UserId == Guid.Empty || request.Role is not (TenantRoles.Student or TenantRoles.Teacher))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["member"] = ["A valid user and Student or Teacher role are required."] });
        if (!await db.Batches.AnyAsync(x => x.Id == batchId, ct)) return Results.NotFound();
        if (!await db.TenantMemberships.AnyAsync(x => x.TenantId == tenant.TenantId && x.UserId == request.UserId && x.Role == request.Role, ct))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["userId"] = ["User must have the requested role in this institution."] });
        if (await db.BatchMemberships.AnyAsync(x => x.BatchId == batchId && x.UserId == request.UserId, ct))
            return Results.Conflict(new { error = "User is already a member of this batch." });
        db.BatchMemberships.Add(new BatchMembership { Id = Guid.NewGuid(), BatchId = batchId, UserId = request.UserId, Role = request.Role, JoinedAtUtc = DateTimeOffset.UtcNow });
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateException) { return Results.Conflict(new { error = "Batch membership could not be created." }); }
        return Results.Created($"/api/v1/tenant/batches/{batchId}/members/{request.UserId}", new { batchId, request.UserId, request.Role });
    }

    public static async Task<IResult> RemoveBatchMember(Guid batchId, Guid userId, ApplicationDbContext db, CancellationToken ct)
    {
        var member = await db.BatchMemberships.SingleOrDefaultAsync(x => x.BatchId == batchId && x.UserId == userId, ct);
        if (member is null) return Results.NotFound();

        // If this student was also attached to course enrollments through this batch,
        // preserve the enrollments but clear their batch association.
        if (member.Role == TenantRoles.Student)
        {
            var enrollments = await db.CourseEnrollments
                .Where(x => x.BatchId == batchId && x.StudentUserId == userId)
                .ToListAsync(ct);
            foreach (var enrollment in enrollments)
                enrollment.BatchId = null;
        }

        db.BatchMemberships.Remove(member);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    public static async Task<IResult> ListMaterials(Guid courseId, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        if (!await CanReadCourse(courseId, db, tenant, http, ct)) return Results.NotFound();
        var materialQuery = db.CourseMaterials.AsNoTracking().Where(x => x.CourseId == courseId);
        if (tenant.Role == TenantRoles.Student) materialQuery = materialQuery.Where(x => x.LessonId == null || db.Lessons.Any(l => l.Id == x.LessonId && l.IsPublished));
        var rows = await materialQuery
            .OrderBy(x => x.FileName).Select(x => new { x.Id, x.CourseId, x.ChapterId, x.LessonId, x.FileName, x.ContentType, x.SizeBytes, x.UploadedByUserId, x.UploadedAtUtc }).ToListAsync(ct);
        return Results.Ok(rows);
    }

    public static async Task<IResult> RegisterMaterial(Guid courseId, MaterialRequest request, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        var access = await EnsureEditableCourse(courseId, db, tenant, http, ct);
        if (access is not null) return access;
        if (string.IsNullOrWhiteSpace(request.FileName) || request.FileName.Trim().Length > 255 ||
            string.IsNullOrWhiteSpace(request.ContentType) || request.ContentType.Length > 160 ||
            string.IsNullOrWhiteSpace(request.StorageKey) || request.StorageKey.Length > 512 ||
            request.SizeBytes <= 0 || request.SizeBytes > 1_073_741_824)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["file"] = ["File name, content type, storage key and a size between 1 byte and 1 GiB are required."] });
        if (!await db.Courses.AnyAsync(x => x.Id == courseId, ct)) return Results.NotFound();
        if (request.ChapterId.HasValue && !await db.Chapters.AnyAsync(x => x.Id == request.ChapterId && x.CourseId == courseId, ct))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["chapterId"] = ["Chapter must belong to this course."] });
        if (request.LessonId.HasValue && (!request.ChapterId.HasValue || !await db.Lessons.AnyAsync(x => x.Id == request.LessonId && x.ChapterId == request.ChapterId, ct)))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["lessonId"] = ["Lesson must belong to the selected chapter and course."] });
        var item = new CourseMaterial { Id = Guid.NewGuid(), CourseId = courseId, ChapterId = request.ChapterId, LessonId = request.LessonId, FileName = request.FileName.Trim(), ContentType = request.ContentType.Trim(), SizeBytes = request.SizeBytes, StorageKey = request.StorageKey.Trim(), UploadedByUserId = UserId(http), UploadedAtUtc = DateTimeOffset.UtcNow };
        db.CourseMaterials.Add(item);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/tenant/courses/{courseId}/materials/{item.Id}", new { item.Id, item.CourseId, item.ChapterId, item.LessonId, item.FileName, item.ContentType, item.SizeBytes, item.UploadedAtUtc });
    }

    public static async Task<IResult> DeleteMaterial(Guid courseId, Guid materialId, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        var access = await EnsureEditableCourse(courseId, db, tenant, http, ct);
        if (access is not null) return access;
        var item = await db.CourseMaterials.SingleOrDefaultAsync(x => x.Id == materialId && x.CourseId == courseId, ct);
        if (item is null) return Results.NotFound();
        db.CourseMaterials.Remove(item); await db.SaveChangesAsync(ct); return Results.NoContent();
    }

    private static IResult? ValidateTitle(string? title, string? description) =>
        string.IsNullOrWhiteSpace(title) || title.Trim().Length > 160 || description?.Length > 4000
            ? Results.ValidationProblem(new Dictionary<string, string[]> { ["title"] = ["Title is required and limited to 160 characters."], ["description"] = ["Description is limited to 4000 characters."] }) : null;

    private static IResult? ValidateLesson(LessonRequest r)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Trim().Length > 160) errors["title"] = ["Title is required and limited to 160 characters."];
        if (r.Description?.Length > 4000) errors["description"] = ["Description is limited to 4000 characters."];
        if (r.Content is null || r.Content.Length > 1_000_000) errors["content"] = ["Content is required and limited to 1 MB."];
        if (!LessonContentTypes.IsValid(r.ContentType)) errors["contentType"] = ["Unsupported lesson content type."];
        if (r.Sequence < 0) errors["sequence"] = ["Sequence cannot be negative."];
        if (r.DurationMinutes is < 0 or > 1440) errors["durationMinutes"] = ["Duration must be between 0 and 1440 minutes."];
        return errors.Count == 0 ? null : Results.ValidationProblem(errors);
    }
}

public sealed record UpdateCourseRequest(string Title, string? Description);
public sealed record ChapterRequest(string Title, string? Description, int Sequence);
public sealed record LessonRequest(string Title, string? Description, string Content, string ContentType, int Sequence, int? DurationMinutes);
public sealed record LessonPublicationRequest(bool IsPublished);
public sealed record BatchMemberRequest(Guid UserId, string Role);
public sealed record MaterialRequest(string FileName, string ContentType, long SizeBytes, string StorageKey, Guid? ChapterId, Guid? LessonId);

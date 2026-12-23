using System.Security.Claims;
using System.Text.Json;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Lms;

namespace VirtualTeacher.Api.Tenancy;

public sealed record TeacherPullModelRequest(string Model);

public sealed record TeacherCoursePlanRequest(
    string? Subject,
    string SourceMode,
    string SourceText,
    string? TargetAudience,
    string TeachingLanguage,
    string Model,
    string? IndexTitle = null,
    string CurriculumDepth = "comprehensive",
    string? GenerationInstructions = null);

public sealed record TeacherChapterGenerationRequest(
    string Subject,
    string ChapterTitle,
    string ChapterDescription,
    int ChapterSequence,
    string CourseContext,
    string SourceMode,
    string SourceText,
    string? TargetAudience,
    string TeachingLanguage,
    string Model,
    string? GenerationInstructions = null);

public sealed record SaveTeacherCoursePlanRequest(
    JsonElement Plan,
    string? SourceMode,
    string? Subject,
    string? SourceText,
    string? OutlineText,
    string? Audience,
    string? Language,
    string? Model,
    string? CurriculumDepth = null,
    string? GenerationInstructions = null);

public sealed record TeacherChapterReviewRequest(
    JsonElement Chapter,
    string TeachingLanguage,
    string Model);

public static class TeacherAiWorkflowEndpoints
{
    public static async Task<IResult> ListModels(
        ITenantContext tenant,
        IHttpClientFactory clients,
        CancellationToken ct)
    {
        if (tenant.Role != TenantRoles.Teacher || tenant.TenantId is null)
            return Results.Forbid();

        return await GetAiResult(clients, "api/v1/models", ct);
    }

    public static async Task<IResult> PullModel(
        TeacherPullModelRequest request, ITenantContext tenant, IHttpClientFactory clients, CancellationToken ct)
    {
        if (tenant.Role != TenantRoles.Teacher || tenant.TenantId is null)
            return Results.Forbid();
        if (string.IsNullOrWhiteSpace(request.Model) || request.Model.Length > 160 ||
            request.Model.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or ':' or '/' or '-')))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["model"] = ["Enter a valid Ollama model name."] });
        return await PostAiResult(clients, "api/v1/models/pull", new { model = request.Model }, ct);
    }

    public static async Task<IResult> GetSavedPlan(
        Guid courseId, ApplicationDbContext db, ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        var access = await ValidateDraftCourse(courseId, db, tenant, http, ct, requireDraft: false);
        if (access is not null) return access;
        var saved = await db.TeacherCoursePlans.AsNoTracking().SingleOrDefaultAsync(x => x.CourseId == courseId, ct);
        if (saved is null) return Results.NoContent();

        // Older versions stored only the generated plan. Wrap those records so the
        // frontend can read both legacy and complete course-document records uniformly.
        using var document = JsonDocument.Parse(saved.PlanJson);
        if (document.RootElement.ValueKind == JsonValueKind.Object &&
            document.RootElement.TryGetProperty("plan", out _))
            return Results.Content(saved.PlanJson, "application/json");

        var legacy = JsonSerializer.Serialize(new
        {
            plan = document.RootElement,
            updatedAtUtc = saved.UpdatedAtUtc
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return Results.Content(legacy, "application/json");
    }

    public static async Task<IResult> SavePlan(
        Guid courseId, SaveTeacherCoursePlanRequest request, ApplicationDbContext db,
        ITenantContext tenant, HttpContext http, CancellationToken ct)
    {
        var access = await ValidateDraftCourse(courseId, db, tenant, http, ct);
        if (access is not null) return access;
        if (request.Plan.ValueKind != JsonValueKind.Object)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["plan"] = ["A valid course plan is required."] });
        var updatedAtUtc = DateTimeOffset.UtcNow;
        var json = JsonSerializer.Serialize(new
        {
            plan = request.Plan,
            sourceMode = request.SourceMode,
            subject = request.Subject,
            sourceText = request.SourceText,
            outlineText = request.OutlineText,
            audience = request.Audience,
            language = request.Language,
            model = request.Model,
            curriculumDepth = request.CurriculumDepth,
            generationInstructions = request.GenerationInstructions,
            updatedAtUtc
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (json.Length > 200000)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["plan"] = ["The saved course document is too large (maximum 200 KB)."] });
        var saved = await db.TeacherCoursePlans.SingleOrDefaultAsync(x => x.CourseId == courseId, ct);
        if (saved is null)
        {
            saved = new TeacherCoursePlan { Id = Guid.NewGuid(), TenantId = tenant.TenantId!.Value, CourseId = courseId };
            db.TeacherCoursePlans.Add(saved);
        }
        saved.PlanJson = json;
        saved.UpdatedAtUtc = updatedAtUtc;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { saved.CourseId, saved.UpdatedAtUtc });
    }

    public static async Task<IResult> PlanCourse(
        Guid courseId,
        TeacherCoursePlanRequest request,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        IHttpClientFactory clients,
        CancellationToken ct)
    {
        var access = await ValidateDraftCourse(courseId, db, tenant, http, ct);
        if (access is not null)
            return access;

        if (string.IsNullOrWhiteSpace(request.SourceText) || request.SourceText.Length > 40000)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["sourceText"] = ["Enter course topics or notes (maximum 40,000 characters)."]
            });
        if (request.SourceMode is not ("topic" or "notes" or "hybrid"))
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["sourceMode"] = ["Choose topic, notes, or hybrid."]
            });
        if (string.IsNullOrWhiteSpace(request.Model) || request.Model.Length > 160)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["model"] = ["Choose an installed Ollama model."]
            });
        if (request.CurriculumDepth is not ("standard" or "comprehensive"))
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["curriculumDepth"] = ["Choose standard or comprehensive curriculum depth."]
            });
        if (request.IndexTitle?.Length > 160)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["indexTitle"] = ["The course index name must be 160 characters or fewer."]
            });

        var course = await db.Courses.AsNoTracking().SingleAsync(x => x.Id == courseId, ct);
        var payload = new
        {
            courseTitle = course.Title,
            indexTitle = string.IsNullOrWhiteSpace(request.IndexTitle) ? $"{course.Title} — Detailed Course Index" : request.IndexTitle.Trim(),
            subject = request.Subject,
            sourceMode = request.SourceMode,
            sourceText = request.SourceText,
            targetAudience = request.TargetAudience,
            curriculumDepth = request.CurriculumDepth,
            generationInstructions = request.GenerationInstructions,
            teachingLanguage = request.TeachingLanguage,
            model = request.Model
        };
        return await PostAiResult(clients, "api/v1/course-plan", payload, ct);
    }

    public static async Task<IResult> GenerateChapter(
        Guid courseId,
        TeacherChapterGenerationRequest request,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        IHttpClientFactory clients,
        CancellationToken ct)
    {
        var access = await ValidateDraftCourse(courseId, db, tenant, http, ct);
        if (access is not null)
            return access;

        if (string.IsNullOrWhiteSpace(request.SourceText) || request.SourceText.Length > 40000)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["sourceText"] = ["Course source material is required (maximum 40,000 characters)."]
            });

        var course = await db.Courses.AsNoTracking().SingleAsync(x => x.Id == courseId, ct);
        var payload = new
        {
            courseTitle = course.Title,
            subject = request.Subject,
            chapterTitle = request.ChapterTitle,
            chapterDescription = request.ChapterDescription,
            chapterSequence = request.ChapterSequence,
            courseContext = request.CourseContext,
            sourceMode = request.SourceMode,
            sourceText = request.SourceText,
            targetAudience = request.TargetAudience,
            teachingLanguage = request.TeachingLanguage,
            generationInstructions = request.GenerationInstructions,
            model = request.Model
        };
        return await PostAiResult(clients, "api/v1/course-chapter", payload, ct);
    }

    public static async Task<IResult> ReviewChapter(
        Guid courseId,
        TeacherChapterReviewRequest request,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        IHttpClientFactory clients,
        CancellationToken ct)
    {
        var access = await ValidateDraftCourse(courseId, db, tenant, http, ct);
        if (access is not null)
            return access;

        var course = await db.Courses.AsNoTracking().SingleAsync(x => x.Id == courseId, ct);
        return await PostAiResult(clients, "api/v1/course-chapter/review", new
        {
            courseTitle = course.Title,
            chapter = request.Chapter,
            teachingLanguage = request.TeachingLanguage,
            model = request.Model
        }, ct);
    }

    private static async Task<IResult?> ValidateDraftCourse(
        Guid courseId,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        CancellationToken ct,
        bool requireDraft = true)
    {
        if (tenant.Role != TenantRoles.Teacher || tenant.TenantId is null)
            return Results.Forbid();

        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Results.Unauthorized();

        var course = await db.Courses.AsNoTracking().SingleOrDefaultAsync(x => x.Id == courseId, ct);
        if (course is null)
            return Results.NotFound();

        var canManage = course.CreatedByUserId == userId || await db.CourseTeachers.AnyAsync(
            x => x.CourseId == courseId && x.TeacherUserId == userId, ct);
        if (!canManage)
            return Results.NotFound();

        if (requireDraft && course.Status != LmsStatuses.Draft)
            return Results.Conflict(new { error = "AI generation and index editing are available only while the course is a draft." });

        return null;
    }

    private static async Task<IResult> GetAiResult(
        IHttpClientFactory clients, string path, CancellationToken ct)
    {
        try
        {
            using var response = await clients.CreateClient("ai-api").GetAsync(path, ct);
            if (!response.IsSuccessStatusCode)
                return Results.Problem(
                    title: "Local AI service unavailable",
                    detail: "Could not retrieve the installed Ollama models. Check that Ollama and the AI API are running.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            var result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
            return Results.Json(result);
        }
        catch (HttpRequestException)
        {
            return Results.Problem(
                title: "Local AI service unavailable",
                detail: "Start the AI API and Ollama, then try again.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<IResult> PostAiResult(
        IHttpClientFactory clients, string path, object payload, CancellationToken ct)
    {
        try
        {
            using var response = await clients.CreateClient("ai-api").PostAsJsonAsync(path, payload, ct);
            if (!response.IsSuccessStatusCode)
            {
                var detail = await response.Content.ReadAsStringAsync(ct);
                return Results.Problem(
                    title: "Local AI generation failed",
                    detail: string.IsNullOrWhiteSpace(detail)
                        ? "The selected local model could not complete this stage. Check the AI API logs and try again."
                        : detail,
                    statusCode: (int)response.StatusCode);
            }

            var result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
            return Results.Json(result);
        }
        catch (HttpRequestException)
        {
            return Results.Problem(
                title: "Local AI service unavailable",
                detail: "Start the AI API and Ollama, then try again.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (TaskCanceledException)
        {
            return Results.Problem(
                title: "Local AI request timed out",
                detail: "The local AI request timed out. Retry with gemma:2b or phi3:latest, shorten the source notes, or retry this chapter. Chapters already saved remain drafts.",
                statusCode: StatusCodes.Status504GatewayTimeout);
        }
    }
}

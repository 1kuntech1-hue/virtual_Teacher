using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Lms;

namespace VirtualTeacher.Api.Tenancy;

public sealed record CourseOutlineLessonPreview(
    string Title, string Description, string Content, string ContentType,
    int Sequence, int DurationMinutes);

public sealed record CourseOutlineChapterPreview(
    string Title, string Description, int Sequence,
    IReadOnlyList<CourseOutlineLessonPreview> Lessons);

public interface ICourseOutlineGenerator
{
    IReadOnlyList<CourseOutlineChapterPreview> Generate(string syllabusText, string? targetAudience);
}

// Deterministic, offline-first provider. It creates an editable structure only;
// an LLM-backed provider can replace this implementation without changing the API contract.
public sealed class TemplateCourseOutlineGenerator : ICourseOutlineGenerator
{
    public IReadOnlyList<CourseOutlineChapterPreview> Generate(string syllabusText, string? targetAudience)
    {
        var topics = syllabusText
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(NormalizeTopic)
            .Where(topic => !string.IsNullOrWhiteSpace(topic))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(31)
            .ToArray();

        if (topics.Length == 0)
            throw new ArgumentException("Enter at least one chapter or topic, one per line.", nameof(syllabusText));
        if (topics.Length > 30)
            throw new ArgumentException("A single outline can contain at most 30 chapters.", nameof(syllabusText));

        var audience = string.IsNullOrWhiteSpace(targetAudience) ? "learners" : targetAudience.Trim();
        return topics.Select((topic, index) =>
        {
            var title = topic.Length > 160 ? topic[..160] : topic;
            var content = $"""
                # {title}

                ## Intended audience
                {audience}

                ## Learning objectives
                - Identify the key ideas in {title}.
                - Explain the main concepts using clear examples.
                - Apply the concepts in a short practice activity.

                ## Lesson explanation
                Add or generate the detailed explanation for this topic. Review factual accuracy, examples, and teaching language before publishing.

                ## Examples and practice
                Add worked examples, classroom activities, and practice questions.

                ## Summary
                Add a concise recap and the key points learners should remember.
                """;
            return new CourseOutlineChapterPreview(
                title,
                "Draft chapter outline prepared from the supplied syllabus.",
                index + 1,
                new[]
                {
                    new CourseOutlineLessonPreview(
                        $"Introduction: {title}",
                        "Editable lesson draft. Teacher review is required before publication.",
                        content,
                        LessonContentTypes.Text,
                        1,
                        10)
                });
        }).ToArray();
    }

    private static string NormalizeTopic(string line)
    {
        var value = line.Trim();
        while (value.Length > 0 && (value[0] is '#' or '-' or '*' or '•'))
            value = value[1..].TrimStart();
        var separator = value.IndexOfAny(new[] { '.', ')', ':' });
        if (separator is > 0 and <= 4 && value[..separator].All(char.IsDigit))
            value = value[(separator + 1)..].Trim();
        return value;
    }
}

public static class CourseOutlineGenerationEndpoints
{
    public static async Task<IResult> Preview(
        Guid courseId,
        CourseOutlinePreviewRequest request,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        ICourseOutlineGenerator generator,
        CancellationToken ct)
    {
        if (tenant.Role != TenantRoles.Teacher || tenant.TenantId is null)
            return Results.Forbid();

        var userIdValue = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdValue, out var userId))
            return Results.Unauthorized();

        var course = await db.Courses.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == courseId, ct);
        if (course is null)
            return Results.NotFound();

        var ownsCourse = course.CreatedByUserId == userId;
        var assigned = ownsCourse || await db.CourseTeachers.AnyAsync(
            x => x.CourseId == courseId && x.TeacherUserId == userId, ct);
        if (!assigned)
            return Results.NotFound();

        if (course.Status != LmsStatuses.Draft)
            return Results.Conflict(new { error = "Course outlines can only be prepared for draft courses." });

        if (string.IsNullOrWhiteSpace(request.SyllabusText) || request.SyllabusText.Length > 12000)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["syllabusText"] = ["Syllabus text is required and must not exceed 12,000 characters."]
            });

        if (request.TargetAudience is { Length: > 200 })
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["targetAudience"] = ["Target audience must not exceed 200 characters."]
            });

        try
        {
            var chapters = generator.Generate(request.SyllabusText, request.TargetAudience);
            return Results.Ok(new
            {
                provider = "template",
                isAiGenerated = false,
                requiresTeacherReview = true,
                generatedAtUtc = DateTimeOffset.UtcNow,
                chapters
            });
        }
        catch (ArgumentException exception)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["syllabusText"] = [exception.Message]
            });
        }
    }

    public static async Task<IResult> PreviewWithAi(
        Guid courseId,
        CourseOutlinePreviewRequest request,
        ApplicationDbContext db,
        ITenantContext tenant,
        HttpContext http,
        IAiCourseOutlineGenerator generator,
        CancellationToken ct)
    {
        if (tenant.Role != TenantRoles.Teacher || tenant.TenantId is null)
            return Results.Forbid();

        var userIdValue = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdValue, out var userId))
            return Results.Unauthorized();

        var course = await db.Courses.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == courseId, ct);
        if (course is null)
            return Results.NotFound();

        var ownsCourse = course.CreatedByUserId == userId;
        var assigned = ownsCourse || await db.CourseTeachers.AnyAsync(
            x => x.CourseId == courseId && x.TeacherUserId == userId, ct);
        if (!assigned)
            return Results.NotFound();

        if (course.Status != LmsStatuses.Draft)
            return Results.Conflict(new { error = "AI course drafts can only be generated for draft courses." });

        if (string.IsNullOrWhiteSpace(request.SyllabusText) || request.SyllabusText.Length > 12000)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["syllabusText"] = ["Syllabus text is required and must not exceed 12,000 characters."]
            });

        if (request.TargetAudience is { Length: > 200 })
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["targetAudience"] = ["Target audience must not exceed 200 characters."]
            });

        if (request.TeachingLanguage is { Length: > 40 })
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["teachingLanguage"] = ["Teaching language must not exceed 40 characters."]
            });

        try
        {
            var generated = await generator.GenerateAsync(
                new AiCourseOutlineRequest(
                    course.Title,
                    null,
                    request.SyllabusText,
                    request.TargetAudience,
                    string.IsNullOrWhiteSpace(request.TeachingLanguage) ? "English" : request.TeachingLanguage),
                ct);

            return Results.Ok(new
            {
                provider = generated.Provider,
                isAiGenerated = generated.IsAiGenerated,
                requiresTeacherReview = true,
                generatedAtUtc = DateTimeOffset.UtcNow,
                chapters = generated.Chapters
            });
        }
        catch (CourseOutlineProviderException exception)
        {
            return Results.Problem(
                title = "Local AI course generation failed",
                detail = exception.Message,
                statusCode = StatusCodes.Status503ServiceUnavailable);
        }
    }

}

public sealed record CourseOutlinePreviewRequest(string SyllabusText, string? TargetAudience, string? TeachingLanguage = "English");(string SyllabusText, string? TargetAudience);

using System.Net.Http.Json;
using System.Text.Json;

namespace VirtualTeacher.Api.Tenancy;

public sealed record AiCourseOutlineRequest(
    string CourseTitle,
    string? Subject,
    string SyllabusText,
    string? TargetAudience,
    string TeachingLanguage);

public sealed record AiCourseOutlineResponse(
    string Provider,
    bool IsAiGenerated,
    bool RequiresTeacherReview,
    IReadOnlyList<CourseOutlineChapterPreview> Chapters);

public interface IAiCourseOutlineGenerator
{
    Task<AiCourseOutlineResponse> GenerateAsync(
        AiCourseOutlineRequest request,
        CancellationToken cancellationToken);
}

public sealed class CourseOutlineProviderException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class OllamaCourseOutlineGenerator(HttpClient httpClient) : IAiCourseOutlineGenerator
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<AiCourseOutlineResponse> GenerateAsync(
        AiCourseOutlineRequest request,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await httpClient.PostAsJsonAsync(
                "api/v1/course-outline", request, JsonOptions, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new CourseOutlineProviderException(
                "The local AI service is not reachable. Start the AI API and make sure Ollama is running.",
                exception);
        }
        catch (TaskCanceledException)
        {
            throw new CourseOutlineProviderException(
                "Course generation took too long. Check that Ollama is running and try again.");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var detail = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new CourseOutlineProviderException(
                    $"Ollama could not generate this course ({(int)response.StatusCode}). {detail}");
            }

            AiCourseOutlineResponse? result;
            try
            {
                result = await response.Content.ReadFromJsonAsync<AiCourseOutlineResponse>(
                    JsonOptions, cancellationToken);
            }
            catch (JsonException exception)
            {
                throw new CourseOutlineProviderException(
                    "The local AI service returned invalid course data. Please try again.", exception);
            }

            if (result is null || result.Chapters is null || result.Chapters.Count == 0)
                throw new CourseOutlineProviderException(
                    "The local AI service returned an empty course outline. Please try again.");

            return result;
        }
    }
}

namespace VirtualTeacher.Api.Lms;

public interface ITenantOwned
{
    Guid TenantId { get; set; }
}

public static class LmsStatuses
{
    public const string Draft = "Draft";
    public const string Published = "Published";
    public const string Archived = "Archived";
    public const string Planned = "Planned";
    public const string Active = "Active";
    public const string Completed = "Completed";
    public const string Withdrawn = "Withdrawn";
}

public static class LessonContentTypes
{
    public const string Text = "Text";
    public const string Video = "Video";
    public const string Document = "Document";
    public const string Mixed = "Mixed";

    public static bool IsValid(string value) =>
        value is Text or Video or Document or Mixed;
}

public sealed class Course : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Status { get; set; } = LmsStatuses.Draft;
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}


public sealed class TeacherCoursePlan : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CourseId { get; set; }
    public string PlanJson { get; set; } = "{}";
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class CourseTeacher : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CourseId { get; set; }
    public Guid TeacherUserId { get; set; }
    public Guid AssignedByUserId { get; set; }
    public DateTimeOffset AssignedAtUtc { get; set; }
}

public sealed class Chapter : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CourseId { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public int Sequence { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class Lesson : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ChapterId { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Content { get; set; } = "";
    public string ContentType { get; set; } = LessonContentTypes.Text;
    public int Sequence { get; set; }
    public int? DurationMinutes { get; set; }
    public bool IsPublished { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class Batch : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public DateOnly? StartsOn { get; set; }
    public DateOnly? EndsOn { get; set; }
    public string Status { get; set; } = LmsStatuses.Planned;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class BatchMembership : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BatchId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = "Student";
    public DateTimeOffset JoinedAtUtc { get; set; }
}

public sealed class CourseEnrollment : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CourseId { get; set; }
    public Guid StudentUserId { get; set; }
    public Guid? BatchId { get; set; }
    public string Status { get; set; } = LmsStatuses.Active;
    public DateTimeOffset EnrolledAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
}

// Platform-level enrolment connects public students to institution-owned published courses.
public sealed class OnlineCourseEnrollment
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CourseId { get; set; }
    public Guid StudentUserId { get; set; }
    public string Status { get; set; } = LmsStatuses.Active;
    public DateTimeOffset EnrolledAtUtc { get; set; }
}

public sealed class CourseMaterial : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CourseId { get; set; }
    public Guid? ChapterId { get; set; }
    public Guid? LessonId { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "application/octet-stream";
    public long SizeBytes { get; set; }
    public string StorageKey { get; set; } = "";
    public Guid UploadedByUserId { get; set; }
    public DateTimeOffset UploadedAtUtc { get; set; }
}

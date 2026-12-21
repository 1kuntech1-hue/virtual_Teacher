namespace VirtualTeacher.Api.Avatar;

public static class TeacherAvatarStatuses
{
    public const string SetupIncomplete = "SetupIncomplete";
    public const string MediaUploaded = "MediaUploaded";
    public const string ConsentVersion = "teacher-avatar-consent-v1";
}

public sealed class TeacherAvatarProfile
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = "";
    public string TeachingLanguage { get; set; } = "English";
    public string Status { get; set; } = TeacherAvatarStatuses.SetupIncomplete;
    public string? ConsentVersion { get; set; }
    public DateTimeOffset? ConsentGrantedAtUtc { get; set; }
    public DateTimeOffset? ConsentRevokedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class TeacherAvatarConsentEvent
{
    public Guid Id { get; set; }
    public Guid ProfileId { get; set; }
    public Guid UserId { get; set; }
    public string ConsentVersion { get; set; } = "";
    public string Action { get; set; } = "";
    public string Statement { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public sealed class TeacherAvatarMedia
{
    public Guid Id { get; set; }
    public Guid ProfileId { get; set; }
    public Guid UserId { get; set; }
    public string OriginalFileName { get; set; } = "";
    public string StorageKey { get; set; } = "";
    public string MediaType { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public string Status { get; set; } = "Uploaded";
    public DateTimeOffset UploadedAtUtc { get; set; }
}

public sealed class TeacherAvatarProcessingJob
{
    public Guid Id { get; set; }
    public Guid ProfileId { get; set; }
    public Guid UserId { get; set; }
    public Guid? MediaId { get; set; }
    public string JobType { get; set; } = "AvatarPreparation";
    public string Provider { get; set; } = "NotConfigured";
    public string Status { get; set; } = "ProviderNotConfigured";
    public string Message { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

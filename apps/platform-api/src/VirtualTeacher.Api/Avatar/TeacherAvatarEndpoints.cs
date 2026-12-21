using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Avatar;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Tenancy;

namespace VirtualTeacher.Api.Avatar;

public static class TeacherAvatarEndpoints
{
    private const string ConsentStatement =
        "I confirm that I own this photo/video or have permission to use it. I explicitly consent to Virtual Teacher storing this media in private application storage and using it to create a synthetic teaching avatar and lesson videos after an avatar-generation provider is configured. I understand that I can revoke this consent and delete my uploaded media.";

    public static async Task<IResult> GetProfile(HttpContext http, ApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(http, out var userId)) return Results.Unauthorized();
        if (!await IsTeacher(db, userId, ct)) return Results.Forbid();

        var profile = await db.TeacherAvatarProfiles.AsNoTracking()
            .SingleOrDefaultAsync(x => x.UserId == userId, ct);
        if (profile is null)
            return Results.Ok(new { profile = (object?)null, media = Array.Empty<object>(), jobs = Array.Empty<object>(), consentVersion = TeacherAvatarStatuses.ConsentVersion });

        var media = await db.TeacherAvatarMedia.AsNoTracking().Where(x => x.ProfileId == profile.Id)
            .OrderByDescending(x => x.UploadedAtUtc)
            .Select(x => new { x.Id, x.OriginalFileName, x.MediaType, x.ContentType, x.SizeBytes, x.Sha256, x.Status, x.UploadedAtUtc })
            .ToListAsync(ct);
        var jobs = await db.TeacherAvatarProcessingJobs.AsNoTracking().Where(x => x.ProfileId == profile.Id)
            .OrderByDescending(x => x.CreatedAtUtc)
            .Select(x => new { x.Id, x.MediaId, x.JobType, x.Provider, x.Status, x.Message, x.CreatedAtUtc, x.UpdatedAtUtc })
            .ToListAsync(ct);

        return Results.Ok(new
        {
            profile = new
            {
                profile.Id, profile.DisplayName, profile.TeachingLanguage, profile.Status,
                profile.ConsentVersion, profile.ConsentGrantedAtUtc, profile.ConsentRevokedAtUtc,
                consentActive = profile.ConsentGrantedAtUtc.HasValue && profile.ConsentRevokedAtUtc is null
            },
            media,
            jobs,
            consentVersion = TeacherAvatarStatuses.ConsentVersion
        });
    }

    public static async Task<IResult> SaveProfile(
        AvatarProfileRequest request, HttpContext http, ApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(http, out var userId)) return Results.Unauthorized();
        if (!await IsTeacher(db, userId, ct)) return Results.Forbid();

        var displayName = request.DisplayName?.Trim();
        var language = request.TeachingLanguage?.Trim();
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length is < 2 or > 120)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["displayName"] = ["Display name must be between 2 and 120 characters."] });
        if (string.IsNullOrWhiteSpace(language) || language.Length > 40)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["teachingLanguage"] = ["Teaching language is required and must be at most 40 characters."] });

        var now = DateTimeOffset.UtcNow;
        var profile = await db.TeacherAvatarProfiles.SingleOrDefaultAsync(x => x.UserId == userId, ct);
        if (profile is null)
        {
            profile = new TeacherAvatarProfile { Id = Guid.NewGuid(), UserId = userId, CreatedAtUtc = now };
            db.TeacherAvatarProfiles.Add(profile);
        }
        profile.DisplayName = displayName;
        profile.TeachingLanguage = language;
        profile.UpdatedAtUtc = now;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { profile.Id, profile.DisplayName, profile.TeachingLanguage, profile.Status });
    }

    public static async Task<IResult> GrantConsent(
        AvatarConsentRequest request, HttpContext http, ApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(http, out var userId)) return Results.Unauthorized();
        if (!await IsTeacher(db, userId, ct)) return Results.Forbid();
        if (!request.ConsentGiven)
            return Results.BadRequest(new { error = "Consent must be explicitly accepted before uploading likeness media." });

        var profile = await db.TeacherAvatarProfiles.SingleOrDefaultAsync(x => x.UserId == userId, ct);
        if (profile is null) return Results.Conflict(new { error = "Save your teacher avatar profile before giving consent." });

        var now = DateTimeOffset.UtcNow;
        profile.ConsentVersion = TeacherAvatarStatuses.ConsentVersion;
        profile.ConsentGrantedAtUtc = now;
        profile.ConsentRevokedAtUtc = null;
        profile.UpdatedAtUtc = now;
        db.TeacherAvatarConsentEvents.Add(new TeacherAvatarConsentEvent
        {
            Id = Guid.NewGuid(), ProfileId = profile.Id, UserId = userId,
            ConsentVersion = TeacherAvatarStatuses.ConsentVersion, Action = "Granted",
            Statement = ConsentStatement, CreatedAtUtc = now
        });
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { consentActive = true, profile.ConsentVersion, profile.ConsentGrantedAtUtc });
    }

    public static async Task<IResult> RevokeConsent(HttpContext http, ApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(http, out var userId)) return Results.Unauthorized();
        if (!await IsTeacher(db, userId, ct)) return Results.Forbid();
        var profile = await db.TeacherAvatarProfiles.SingleOrDefaultAsync(x => x.UserId == userId, ct);
        if (profile is null) return Results.NotFound(new { error = "Avatar profile was not found." });
        if (profile.ConsentGrantedAtUtc is null || profile.ConsentRevokedAtUtc is not null)
            return Results.Conflict(new { error = "There is no active avatar consent to revoke." });

        var now = DateTimeOffset.UtcNow;
        profile.ConsentRevokedAtUtc = now;
        profile.Status = "ConsentRevoked";
        profile.UpdatedAtUtc = now;
        db.TeacherAvatarConsentEvents.Add(new TeacherAvatarConsentEvent
        {
            Id = Guid.NewGuid(), ProfileId = profile.Id, UserId = userId,
            ConsentVersion = profile.ConsentVersion ?? TeacherAvatarStatuses.ConsentVersion,
            Action = "Revoked", Statement = "Teacher revoked consent for future likeness processing.",
            CreatedAtUtc = now
        });
        var jobs = await db.TeacherAvatarProcessingJobs.Where(x => x.ProfileId == profile.Id).ToListAsync(ct);
        foreach (var job in jobs)
        {
            job.Status = "ConsentRevoked";
            job.Message = "Consent was revoked. No avatar processing may proceed.";
            job.UpdatedAtUtc = now;
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { consentActive = false, revokedAtUtc = now, message = "Consent revoked. Existing media remains stored until you delete it." });
    }

    public static async Task<IResult> UploadMedia(
        HttpContext http, IWebHostEnvironment environment, IConfiguration configuration,
        ApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(http, out var userId)) return Results.Unauthorized();
        if (!await IsTeacher(db, userId, ct)) return Results.Forbid();

        var profile = await db.TeacherAvatarProfiles.SingleOrDefaultAsync(x => x.UserId == userId, ct);
        if (profile is null) return Results.Conflict(new { error = "Save your avatar profile before uploading media." });
        if (profile.ConsentGrantedAtUtc is null || profile.ConsentRevokedAtUtc is not null ||
            profile.ConsentVersion != TeacherAvatarStatuses.ConsentVersion)
            return Results.Conflict(new { error = "Active, current consent is required before uploading photos or videos." });

        if (!http.Request.HasFormContentType)
            return Results.BadRequest(new { error = "Upload must use multipart/form-data." });

        var form = await http.Request.ReadFormAsync(ct);
        var file = form.Files.GetFile("file");
        var mediaType = form["mediaType"].ToString().Trim().ToLowerInvariant();
        if (file is null || file.Length == 0)
            return Results.BadRequest(new { error = "Choose a photo or video file." });

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        var allowed = mediaType switch
        {
            "photo" => new Dictionary<string, string> { [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".png"] = "image/png", [".webp"] = "image/webp" },
            "video" => new Dictionary<string, string> { [".mp4"] = "video/mp4", [".webm"] = "video/webm" },
            _ => new Dictionary<string, string>()
        };
        if (!allowed.TryGetValue(extension, out var expectedContentType) ||
            !string.Equals(file.ContentType, expectedContentType, StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new { error = "Unsupported file type. Photos: JPG, PNG or WebP. Videos: MP4 or WebM." });

        var maxBytes = mediaType == "photo" ? 15L * 1024 * 1024 : 100L * 1024 * 1024;
        if (file.Length > maxBytes)
            return Results.BadRequest(new { error = mediaType == "photo" ? "Photos must be 15 MB or smaller." : "Videos must be 100 MB or smaller." });

        if (!await HasValidSignature(file, mediaType, ct))
            return Results.BadRequest(new { error = "The file content does not match its extension. Please choose a valid image or video." });

        var existingCount = await db.TeacherAvatarMedia.CountAsync(x => x.ProfileId == profile.Id, ct);
        if (existingCount >= 10)
            return Results.Conflict(new { error = "You can store up to 10 source media files. Delete an old file before adding another." });

        var mediaId = Guid.NewGuid();
        var safeExtension = extension == ".jpeg" ? ".jpg" : extension;
        var relativeKey = Path.Combine(userId.ToString("N"), mediaId.ToString("N") + safeExtension);
        var root = configuration["AvatarStorage:RootPath"] ?? Path.Combine("App_Data", "avatar-media");
        var fullRoot = Path.GetFullPath(Path.IsPathRooted(root) ? root : Path.Combine(environment.ContentRootPath, root));
        var fullPath = Path.GetFullPath(Path.Combine(fullRoot, relativeKey));
        if (!fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return Results.Problem("Invalid media storage path.", statusCode: 500);

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        try
        {
            await using (var input = file.OpenReadStream())
            await using (var output = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                await input.CopyToAsync(output, ct);

            string sha256;
            await using (var stored = File.OpenRead(fullPath))
                sha256 = Convert.ToHexString(await SHA256.HashDataAsync(stored, ct));

            var now = DateTimeOffset.UtcNow;
            var media = new TeacherAvatarMedia
            {
                Id = mediaId, ProfileId = profile.Id, UserId = userId,
                OriginalFileName = Path.GetFileName(file.FileName)[..Math.Min(Path.GetFileName(file.FileName).Length, 255)],
                StorageKey = relativeKey.Replace(Path.DirectorySeparatorChar, '/'),
                MediaType = mediaType, ContentType = expectedContentType,
                SizeBytes = file.Length, Sha256 = sha256, Status = "Uploaded", UploadedAtUtc = now
            };
            db.TeacherAvatarMedia.Add(media);
            db.TeacherAvatarProcessingJobs.Add(new TeacherAvatarProcessingJob
            {
                Id = Guid.NewGuid(), ProfileId = profile.Id, UserId = userId, MediaId = mediaId,
                JobType = "AvatarPreparation", Provider = "NotConfigured", Status = "ProviderNotConfigured",
                Message = "Media is stored outside the public web root. No model has processed it because an avatar-generation provider is not configured yet.",
                CreatedAtUtc = now, UpdatedAtUtc = now
            });
            profile.Status = TeacherAvatarStatuses.MediaUploaded;
            profile.UpdatedAtUtc = now;
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/teacher/avatar/media/{mediaId}",
                new { media.Id, media.OriginalFileName, media.MediaType, media.ContentType, media.SizeBytes, media.Sha256, media.Status, media.UploadedAtUtc,
                    processingStatus = "ProviderNotConfigured" });
        }
        catch
        {
            if (File.Exists(fullPath)) File.Delete(fullPath);
            throw;
        }
    }

    public static async Task<IResult> DeleteMedia(
        Guid mediaId, HttpContext http, IConfiguration configuration,
        IWebHostEnvironment environment, ApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(http, out var userId)) return Results.Unauthorized();
        if (!await IsTeacher(db, userId, ct)) return Results.Forbid();
        var media = await db.TeacherAvatarMedia.SingleOrDefaultAsync(x => x.Id == mediaId && x.UserId == userId, ct);
        if (media is null) return Results.NotFound();

        var jobs = await db.TeacherAvatarProcessingJobs.Where(x => x.MediaId == mediaId && x.UserId == userId).ToListAsync(ct);
        db.TeacherAvatarProcessingJobs.RemoveRange(jobs);
        db.TeacherAvatarMedia.Remove(media);
        await db.SaveChangesAsync(ct);

        var root = configuration["AvatarStorage:RootPath"] ?? Path.Combine("App_Data", "avatar-media");
        var fullRoot = Path.GetFullPath(Path.IsPathRooted(root) ? root : Path.Combine(environment.ContentRootPath, root));
        var fullPath = Path.GetFullPath(Path.Combine(fullRoot, media.StorageKey.Replace('/', Path.DirectorySeparatorChar)));
        if (fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(fullPath))
            File.Delete(fullPath);
        return Results.NoContent();
    }

    private static async Task<bool> IsTeacher(ApplicationDbContext db, Guid userId, CancellationToken ct) =>
        await db.TenantMemberships.AnyAsync(x => x.UserId == userId && x.Role == TenantRoles.Teacher, ct);

    private static bool TryGetUserId(HttpContext http, out Guid userId) =>
        Guid.TryParse(http.User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out userId);

    private static async Task<bool> HasValidSignature(IFormFile file, string mediaType, CancellationToken ct)
    {
        var bytes = new byte[12];
        await using var stream = file.OpenReadStream();
        var read = await stream.ReadAsync(bytes.AsMemory(0, bytes.Length), ct);
        if (mediaType == "photo")
        {
            if (read >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return true;
            if (read >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return true;
            return read >= 12 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8);
        }
        if (mediaType == "video")
        {
            if (read >= 8 && bytes.AsSpan(4, 4).SequenceEqual("ftyp"u8)) return true;
            return read >= 4 && bytes.AsSpan(0, 4).SequenceEqual(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 });
        }
        return false;
    }
}

public sealed record AvatarProfileRequest(string DisplayName, string TeachingLanguage);
public sealed record AvatarConsentRequest(bool ConsentGiven);

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using VirtualTeacher.Api.Auth;
using VirtualTeacher.Api.Lms;
using VirtualTeacher.Api.Tenancy;
using VirtualTeacher.Api.Support;
using VirtualTeacher.Api.Avatar;

namespace VirtualTeacher.Api.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options, ITenantContext tenantContext)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    private readonly ITenantContext _tenantContext = tenantContext;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantMembership> TenantMemberships => Set<TenantMembership>();
    public DbSet<TenantResource> TenantResources => Set<TenantResource>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<CourseTeacher> CourseTeachers => Set<CourseTeacher>();
    public DbSet<TeacherCoursePlan> TeacherCoursePlans => Set<TeacherCoursePlan>();
    public DbSet<Chapter> Chapters => Set<Chapter>();
    public DbSet<Lesson> Lessons => Set<Lesson>();
    public DbSet<Batch> Batches => Set<Batch>();
    public DbSet<BatchMembership> BatchMemberships => Set<BatchMembership>();
    public DbSet<CourseEnrollment> CourseEnrollments => Set<CourseEnrollment>();
    public DbSet<OnlineCourseEnrollment> OnlineCourseEnrollments => Set<OnlineCourseEnrollment>();
    public DbSet<CourseMaterial> CourseMaterials => Set<CourseMaterial>();
    public DbSet<SupportTicket> SupportTickets => Set<SupportTicket>();
    public DbSet<TeacherRegistrationRequest> TeacherRegistrationRequests => Set<TeacherRegistrationRequest>();
    public DbSet<TeacherAvatarProfile> TeacherAvatarProfiles => Set<TeacherAvatarProfile>();
    public DbSet<TeacherAvatarConsentEvent> TeacherAvatarConsentEvents => Set<TeacherAvatarConsentEvent>();
    public DbSet<TeacherAvatarMedia> TeacherAvatarMedia => Set<TeacherAvatarMedia>();
    public DbSet<TeacherAvatarProcessingJob> TeacherAvatarProcessingJobs => Set<TeacherAvatarProcessingJob>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Tenant>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Slug).HasMaxLength(60).IsRequired();
            e.HasIndex(x => x.Slug).IsUnique();
        });

        builder.Entity<TenantMembership>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Role).HasMaxLength(20).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.Tenant).WithMany(x => x.Memberships)
                .HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ApplicationUser>().WithMany()
                .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TenantResource>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            e.HasQueryFilter(x => _tenantContext.TenantId != null && x.TenantId == _tenantContext.TenantId.Value);
        });

        ConfigureTenantEntity<Course>(builder);
        builder.Entity<Course>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(160).IsRequired();
            e.Property(x => x.Description).HasMaxLength(4000).IsRequired();
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Status });
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTenantEntity<TeacherCoursePlan>(builder);
        builder.Entity<TeacherCoursePlan>(e =>
        {
            e.Property(x => x.PlanJson).HasColumnType("longtext").IsRequired();
            e.HasIndex(x => new { x.TenantId, x.CourseId }).IsUnique();
            e.HasOne<Course>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourseId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        });

        ConfigureTenantEntity<CourseTeacher>(builder);
        builder.Entity<CourseTeacher>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.CourseId, x.TeacherUserId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.TeacherUserId });
            e.HasOne<Course>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourseId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.TeacherUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.AssignedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTenantEntity<Chapter>(builder);
        builder.Entity<Chapter>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(160).IsRequired();
            e.Property(x => x.Description).HasMaxLength(4000).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.CourseId, x.Sequence }).IsUnique();
            e.HasOne<Course>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourseId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTenantEntity<Lesson>(builder);
        builder.Entity<Lesson>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(160).IsRequired();
            e.Property(x => x.Description).HasMaxLength(4000).IsRequired();
            e.Property(x => x.Content).HasColumnType("longtext").IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(20).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.ChapterId, x.Sequence }).IsUnique();
            e.HasOne<Chapter>().WithMany().HasForeignKey(x => new { x.TenantId, x.ChapterId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTenantEntity<Batch>(builder);
        builder.Entity<Batch>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.Description).HasMaxLength(4000).IsRequired();
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();

            // Oracle MySQL EF provider reads DATE columns as DateTime.
            // Convert explicitly so nullable DateOnly properties materialize correctly.
            var nullableDateOnlyConverter = new ValueConverter<DateOnly?, DateTime?>(
                value => value.HasValue ? value.Value.ToDateTime(TimeOnly.MinValue) : null,
                value => value.HasValue ? DateOnly.FromDateTime(value.Value) : null);

            e.Property(x => x.StartsOn)
                .HasConversion(nullableDateOnlyConverter)
                .HasColumnType("date");
            e.Property(x => x.EndsOn)
                .HasConversion(nullableDateOnlyConverter)
                .HasColumnType("date");

            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Status });
        });

        ConfigureTenantEntity<BatchMembership>(builder);
        builder.Entity<BatchMembership>(e =>
        {
            e.Property(x => x.Role).HasMaxLength(20).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.BatchId, x.UserId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.UserId });
            e.HasOne<Batch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BatchId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTenantEntity<CourseEnrollment>(builder);
        builder.Entity<CourseEnrollment>(e =>
        {
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.CourseId, x.StudentUserId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.StudentUserId, x.Status });
            e.HasOne<Course>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourseId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.StudentUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Batch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BatchId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<OnlineCourseEnrollment>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.CourseId, x.StudentUserId }).IsUnique();
            e.HasIndex(x => new { x.StudentUserId, x.Status, x.EnrolledAtUtc });
            e.HasOne<Course>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourseId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.StudentUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<TeacherRegistrationRequest>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.PhoneNumber).HasMaxLength(32).IsRequired();
            e.Property(x => x.Status).HasMaxLength(24).IsRequired();
            e.Property(x => x.VerifiedByName).HasMaxLength(120);
            e.HasIndex(x => new { x.UserId, x.Status });
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SupportTicket>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Email).HasMaxLength(256).IsRequired();
            e.Property(x => x.Subject).HasMaxLength(160).IsRequired();
            e.Property(x => x.Message).HasMaxLength(5000).IsRequired();
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.HasIndex(x => new { x.Email, x.CreatedAtUtc });
            e.HasIndex(x => new { x.Status, x.CreatedAtUtc });
        });


        builder.Entity<TeacherAvatarProfile>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.DisplayName).HasMaxLength(120).IsRequired();
            e.Property(x => x.TeachingLanguage).HasMaxLength(40).IsRequired();
            e.Property(x => x.Status).HasMaxLength(32).IsRequired();
            e.Property(x => x.ConsentVersion).HasMaxLength(80);
            e.HasIndex(x => x.UserId).IsUnique();
        });

        builder.Entity<TeacherAvatarConsentEvent>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.ConsentVersion).HasMaxLength(80).IsRequired();
            e.Property(x => x.Action).HasMaxLength(20).IsRequired();
            e.Property(x => x.Statement).HasMaxLength(2000).IsRequired();
            e.HasIndex(x => new { x.ProfileId, x.CreatedAtUtc });
        });

        builder.Entity<TeacherAvatarMedia>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.OriginalFileName).HasMaxLength(255).IsRequired();
            e.Property(x => x.StorageKey).HasMaxLength(512).IsRequired();
            e.Property(x => x.MediaType).HasMaxLength(20).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(120).IsRequired();
            e.Property(x => x.Sha256).HasMaxLength(64).IsRequired();
            e.Property(x => x.Status).HasMaxLength(32).IsRequired();
            e.HasIndex(x => new { x.UserId, x.UploadedAtUtc });
        });

        builder.Entity<TeacherAvatarProcessingJob>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.JobType).HasMaxLength(40).IsRequired();
            e.Property(x => x.Provider).HasMaxLength(80).IsRequired();
            e.Property(x => x.Status).HasMaxLength(40).IsRequired();
            e.Property(x => x.Message).HasMaxLength(1000).IsRequired();
            e.HasIndex(x => new { x.UserId, x.CreatedAtUtc });
        });

        ConfigureTenantEntity<CourseMaterial>(builder);
        builder.Entity<CourseMaterial>(e =>
        {
            e.Property(x => x.FileName).HasMaxLength(255).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(160).IsRequired();
            e.Property(x => x.StorageKey).HasMaxLength(512).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.CourseId });
            e.HasOne<Course>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourseId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Chapter>().WithMany().HasForeignKey(x => new { x.TenantId, x.ChapterId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Lesson>().WithMany().HasForeignKey(x => new { x.TenantId, x.LessonId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UploadedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private void ConfigureTenantEntity<TEntity>(ModelBuilder builder)
        where TEntity : class, ITenantOwned
    {
        var entity = builder.Entity<TEntity>();
        entity.HasKey("Id");
        entity.HasAlternateKey("TenantId", "Id");
        entity.HasQueryFilter(x => _tenantContext.TenantId != null && x.TenantId == _tenantContext.TenantId.Value);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        StampNewTenantOwnedEntities();
        return base.SaveChangesAsync(cancellationToken);
    }

    public override int SaveChanges()
    {
        StampNewTenantOwnedEntities();
        return base.SaveChanges();
    }

    private void StampNewTenantOwnedEntities()
    {
        foreach (var entry in ChangeTracker.Entries<ITenantOwned>().Where(x => x.State == EntityState.Added))
        {
            if (_tenantContext.TenantId is null)
                throw new InvalidOperationException("Validated tenant context is required.");
            entry.Entity.TenantId = _tenantContext.TenantId.Value;
        }

        foreach (var entry in ChangeTracker.Entries<TenantResource>().Where(x => x.State == EntityState.Added))
        {
            if (_tenantContext.TenantId is null)
                throw new InvalidOperationException("Validated tenant context is required.");
            entry.Entity.TenantId = _tenantContext.TenantId.Value;
        }
    }
}

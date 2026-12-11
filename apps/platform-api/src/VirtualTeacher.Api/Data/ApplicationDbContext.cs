using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Auth;
using VirtualTeacher.Api.Tenancy;
namespace VirtualTeacher.Api.Data;
public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options, ITenantContext tenantContext)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    private readonly ITenantContext _tenantContext = tenantContext;
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantMembership> TenantMemberships => Set<TenantMembership>();
    public DbSet<TenantResource> TenantResources => Set<TenantResource>();
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<Tenant>(e => {
            e.HasKey(x => x.Id); e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Slug).HasMaxLength(60).IsRequired(); e.HasIndex(x => x.Slug).IsUnique();
        });
        builder.Entity<TenantMembership>(e => {
            e.HasKey(x => x.Id); e.Property(x => x.Role).HasMaxLength(20).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique(); e.HasIndex(x => x.UserId);
            e.HasOne(x => x.Tenant).WithMany(x => x.Memberships).HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<TenantResource>(e => {
            e.HasKey(x => x.Id); e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            e.HasQueryFilter(x => _tenantContext.TenantId != null && x.TenantId == _tenantContext.TenantId.Value);
        });
    }
    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries<TenantResource>().Where(x => x.State == EntityState.Added))
        {
            if (_tenantContext.TenantId is null) throw new InvalidOperationException("Validated tenant context is required.");
            entry.Entity.TenantId = _tenantContext.TenantId.Value;
        }
        return base.SaveChangesAsync(cancellationToken);
    }
}
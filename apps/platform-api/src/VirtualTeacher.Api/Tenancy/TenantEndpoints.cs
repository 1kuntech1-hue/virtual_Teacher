using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Auth;
using VirtualTeacher.Api.Data;
using MySql.Data.MySqlClient;

namespace VirtualTeacher.Api.Tenancy;

public static class TenantEndpoints
{
    public static async Task<IResult> ListMine(HttpContext http, ApplicationDbContext db, CancellationToken ct)
    {
        var userId = Guid.Parse(http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
        var memberships = await db.TenantMemberships.AsNoTracking().Where(x => x.UserId == userId)
            .Select(x => new { x.Tenant.Id, x.Tenant.Name, x.Tenant.Slug, x.Role }).ToListAsync(ct);
        return Results.Ok(memberships);
    }

    public static IResult GetCurrent(ITenantContext tenant) =>
        Results.Ok(new { tenantId = tenant.TenantId, role = tenant.Role });

    public static async Task<IResult> ListResources(ApplicationDbContext db, CancellationToken ct)
    {
        var resources = await db.TenantResources.AsNoTracking().OrderBy(x => x.Name)
            .Select(x => new { x.Id, x.Name, x.CreatedAtUtc }).ToListAsync(ct);
        return Results.Ok(resources);
    }

    public static async Task<IResult> CreateResource(
        CreateTenantResourceRequest request,
        ApplicationDbContext db,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 160)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["name"] = ["Name is required and must be at most 160 characters."]
            });

        var resource = new TenantResource
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        db.TenantResources.Add(resource);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException is MySqlException mysqlException
                && mysqlException.Number == 1062)
        {
            return Results.Conflict(new
            {
                error = "A resource with this name already exists."
            });
        }
        return Results.Created($"/api/v1/tenant/resources/{resource.Id}",
            new { resource.Id, resource.Name, resource.CreatedAtUtc });
    }

    public static async Task<IResult> ListMembers(
        ApplicationDbContext db,
        ITenantContext tenant,
        CancellationToken ct)
    {
        var tenantId = tenant.TenantId!.Value;
        var members = await (
            from membership in db.TenantMemberships.AsNoTracking()
            join user in db.Users.AsNoTracking() on membership.UserId equals user.Id
            where membership.TenantId == tenantId
            orderby membership.JoinedAtUtc
            select new
            {
                userId = user.Id,
                user.Email,
                user.DisplayName,
                membership.Role,
                membership.JoinedAtUtc
            }).ToListAsync(ct);

        return Results.Ok(members);
    }

    public static async Task<IResult> AddMember(
        AddTenantMemberRequest request,
        ApplicationDbContext db,
        UserManager<ApplicationUser> userManager,
        ITenantContext tenant,
        CancellationToken ct)
    {
        var email = request.Email?.Trim();
        var role = request.Role?.Trim();

        if (string.IsNullOrWhiteSpace(email) || email.Length > 256 ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["email"] = ["A valid email address is required."]
            });

        if (!TenantRoles.IsValid(role) || role == TenantRoles.Owner)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["role"] = ["Role must be Admin, Teacher, Student or Reviewer."]
            });

        if (!TenantRoles.CanAssign(tenant.Role, role!))
            return Results.Json(new { error = "Your institution role cannot assign the requested role." },
                statusCode: StatusCodes.Status403Forbidden);

        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
            return Results.NotFound(new { error = "No registered user was found with that email. The user must register before being added." });

        var tenantId = tenant.TenantId!.Value;
        var exists = await db.TenantMemberships.AnyAsync(
            x => x.TenantId == tenantId && x.UserId == user.Id, ct);
        if (exists)
            return Results.Conflict(new { error = "This user is already a member of the institution." });

        var membership = new TenantMembership
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            UserId = user.Id,
            Role = role!,
            JoinedAtUtc = DateTimeOffset.UtcNow
        };
        db.TenantMemberships.Add(membership);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException is MySqlException mysqlException
                && mysqlException.Number == 1062)
        {
            return Results.Conflict(new
            {
                error = "This user is already a member of the institution."
            });
        }

        return Results.Created($"/api/v1/tenant/members/{user.Id}", new
        {
            userId = user.Id,
            user.Email,
            user.DisplayName,
            membership.Role,
            membership.JoinedAtUtc
        });
    }

    public static async Task<IResult> CreateMemberAccount(
        CreateTenantMemberAccountRequest request, ApplicationDbContext db,
        UserManager<ApplicationUser> userManager, ITenantContext tenant, CancellationToken ct)
    {
        var email = request.Email?.Trim();
        var displayName = request.DisplayName?.Trim();
        var role = request.Role?.Trim();
        if (string.IsNullOrWhiteSpace(email) || email.Length > 256 ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["A valid email address is required."] });
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length is < 2 or > 120)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["displayName"] = ["Name must be between 2 and 120 characters."] });
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length is < 10 or > 128)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["password"] = ["Password must be between 10 and 128 characters."] });
        if (!TenantRoles.IsValid(role) || role == TenantRoles.Owner)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["role"] = ["Role must be Admin, Teacher, Student or Reviewer."] });
        if (!TenantRoles.CanAssign(tenant.Role, role!))
            return Results.Json(new { error = "Your institution role cannot assign the requested role." }, statusCode: StatusCodes.Status403Forbidden);
        if (await userManager.FindByEmailAsync(email) is not null)
            return Results.Conflict(new { error = "An account with this email already exists." });

        var tenantId = tenant.TenantId!.Value;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email,
            DisplayName = displayName, CreatedAtUtc = DateTimeOffset.UtcNow };
        var created = await userManager.CreateAsync(user, request.Password);
        if (!created.Succeeded)
        {
            await transaction.RollbackAsync(ct);
            return Results.ValidationProblem(created.Errors.GroupBy(x => x.Code)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Description).ToArray()));
        }
        var membership = new TenantMembership { Id = Guid.NewGuid(), TenantId = tenantId,
            UserId = user.Id, Role = role!, JoinedAtUtc = DateTimeOffset.UtcNow };
        db.TenantMemberships.Add(membership);
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            await userManager.DeleteAsync(user);
            return Results.Conflict(new { error = "The account could not be added. Check whether the email is already in use." });
        }
        return Results.Created($"/api/v1/tenant/members/{user.Id}", new {
            userId = user.Id, user.Email, user.DisplayName, membership.Role, membership.JoinedAtUtc
        });
    }

    public static async Task<IResult> UpdateMemberRole(
        Guid userId,
        UpdateTenantMemberRoleRequest request,
        ApplicationDbContext db,
        HttpContext http,
        ITenantContext tenant,
        CancellationToken ct)
    {
        var newRole = request.Role?.Trim();

        if (!TenantRoles.IsValid(newRole) || newRole == TenantRoles.Owner)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["role"] = ["Role must be Admin, Teacher, Student or Reviewer. Owner cannot be assigned through this endpoint."]
            });

        var actorIdValue = http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(actorIdValue, out var actorId))
            return Results.Unauthorized();

        if (actorId == userId)
            return Results.Conflict(new { error = "You cannot change your own institution role." });

        var tenantId = tenant.TenantId!.Value;
        var membership = await db.TenantMemberships.SingleOrDefaultAsync(
            x => x.TenantId == tenantId && x.UserId == userId, ct);

        if (membership is null)
            return Results.NotFound(new { error = "The user is not a member of this institution." });

        // The actor must be allowed to manage both the member's current role and the requested role.
        // This prevents Admins from modifying another Admin's permissions.
        if (!TenantRoles.CanAssign(tenant.Role, membership.Role) ||
            !TenantRoles.CanAssign(tenant.Role, newRole!))
            return Results.Json(new { error = "Your institution role cannot manage this member or assign the requested role." },
                statusCode: StatusCodes.Status403Forbidden);

        membership.Role = newRole!;
        await db.SaveChangesAsync(ct);

        return Results.Ok(new { userId, role = membership.Role });
    }
}

public sealed record CreateTenantResourceRequest(string Name);
public sealed record AddTenantMemberRequest(string Email, string Role);
public sealed record CreateTenantMemberAccountRequest(string Email, string DisplayName, string Password, string Role);
public sealed record UpdateTenantMemberRoleRequest(string Role);

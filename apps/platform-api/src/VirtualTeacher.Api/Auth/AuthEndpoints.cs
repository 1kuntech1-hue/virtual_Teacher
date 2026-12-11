using System.Data;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Data;
namespace VirtualTeacher.Api.Auth;
public static class AuthEndpoints
{
    public static async Task<IResult> Register(RegisterRequest request, UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn, ApplicationDbContext db, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password) ||
            string.IsNullOrWhiteSpace(request.DisplayName) || string.IsNullOrWhiteSpace(request.TenantName) ||
            string.IsNullOrWhiteSpace(request.TenantSlug))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["registration"] = ["All registration fields are required."] });

        var email = request.Email.Trim();
        var slug = request.TenantSlug.Trim().ToLowerInvariant();
        if (!Regex.IsMatch(slug, "^[a-z0-9](?:[a-z0-9-]{1,58}[a-z0-9])$") ||
            request.DisplayName.Trim().Length < 2 || request.DisplayName.Trim().Length > 120 ||
            request.TenantName.Trim().Length < 2 || request.TenantName.Trim().Length > 120 ||
            request.Password.Length > 128)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["registration"] = ["Enter valid account and institution details."] });

        if (await users.FindByEmailAsync(email) is not null)
            return Results.Conflict(new { error = "An account with this email already exists." });
        if (await db.Tenants.AnyAsync(x => x.Slug == slug, ct))
            return Results.Conflict(new { error = "This institution URL is already taken." });

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email,
            DisplayName = request.DisplayName.Trim(), CreatedAtUtc = DateTimeOffset.UtcNow };
        var created = await users.CreateAsync(user, request.Password);
        if (!created.Succeeded)
        {
            await transaction.RollbackAsync(ct);
            return Results.ValidationProblem(created.Errors.GroupBy(x => x.Code)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Description).ToArray()));
        }

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = request.TenantName.Trim(), Slug = slug, CreatedAtUtc = DateTimeOffset.UtcNow };
        db.Tenants.Add(tenant);
        db.TenantMemberships.Add(new TenantMembership { Id = Guid.NewGuid(), TenantId = tenant.Id,
            UserId = user.Id, Role = TenantRoles.Owner, JoinedAtUtc = DateTimeOffset.UtcNow });
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            return Results.Conflict(new { error = "The institution URL or account is already in use." });
        }
        await signIn.SignInAsync(user, isPersistent: false);
        return Results.Created("/api/v1/tenants", new {
            user = new AuthUserResponse(user.Id, user.Email!, user.DisplayName),
            tenant = new TenantSummaryResponse(tenant.Id, tenant.Name, tenant.Slug, TenantRoles.Owner)
        });
    }

    public static async Task<IResult> Login(LoginRequest request, SignInManager<ApplicationUser> signIn,
        UserManager<ApplicationUser> users)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
            return Results.Problem("Email and password are required.", statusCode: 400);
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null) return Results.Problem("Invalid email or password.", statusCode: 401);
        var result = await signIn.PasswordSignInAsync(user, request.Password, request.RememberMe, lockoutOnFailure: true);
        if (result.IsLockedOut) return Results.Problem("Account temporarily locked. Try again later.", statusCode: 423);
        if (!result.Succeeded) return Results.Problem("Invalid email or password.", statusCode: 401);
        return Results.Ok(new AuthUserResponse(user.Id, user.Email!, user.DisplayName));
    }

    public static async Task<IResult> Logout(SignInManager<ApplicationUser> signIn)
    { await signIn.SignOutAsync(); return Results.NoContent(); }

    public static async Task<IResult> Me(UserManager<ApplicationUser> users, System.Security.Claims.ClaimsPrincipal principal)
    {
        var user = await users.GetUserAsync(principal);
        return user is null ? Results.Unauthorized() : Results.Ok(new AuthUserResponse(user.Id, user.Email!, user.DisplayName));
    }
}
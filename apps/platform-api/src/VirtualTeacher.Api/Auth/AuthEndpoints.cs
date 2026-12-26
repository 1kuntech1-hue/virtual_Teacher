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
            string.IsNullOrWhiteSpace(request.DisplayName))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["registration"] = ["Name, email and password are required."] });

        var email = request.Email.Trim();
        var displayName = request.DisplayName.Trim();
        if (displayName.Length < 2 || displayName.Length > 120 || request.Password.Length > 128)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["registration"] = ["Enter valid account details."] });
        if (await users.FindByEmailAsync(email) is not null)
            return Results.Conflict(new { error = "An account with this email already exists." });

        var phoneNumber = request.PhoneNumber?.Trim();
        if (request.RequestTeacherAccess && (string.IsNullOrWhiteSpace(phoneNumber) ||
            phoneNumber.Length > 32 || phoneNumber.Count(char.IsDigit) is < 7 or > 15 ||
            phoneNumber.Any(ch => !char.IsDigit(ch) && ch is not '+' and not '-' and not '(' and not ')' and not ' ')))
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["phoneNumber"] = ["Enter a valid mobile number (7 to 32 characters)."]
            });

        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email,
            PhoneNumber = string.IsNullOrWhiteSpace(phoneNumber) ? null : phoneNumber,
            DisplayName = displayName, CreatedAtUtc = DateTimeOffset.UtcNow };
        var created = await users.CreateAsync(user, request.Password);
        if (!created.Succeeded)
            return Results.ValidationProblem(created.Errors.GroupBy(x => x.Code)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Description).ToArray()));

        // Public self-registration never grants Teacher privileges. A teacher-access
        // request is queued for Super Admin verification before membership is granted.
        if (request.RequestTeacherAccess)
        {
            db.TeacherRegistrationRequests.Add(new TeacherRegistrationRequest
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                PhoneNumber = phoneNumber!,
                Status = "Pending",
                RequestedAtUtc = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync(ct);
            return Results.Created("/api/v1/auth/register", new
            {
                message = "Registration received. Your teacher access request is awaiting verification.",
                role = "Student",
                teacherRequestStatus = "Pending"
            });
        }

        await signIn.SignInAsync(user, isPersistent: false);
        var response = await BuildUserResponse(user, db, ct);
        return Results.Created("/api/v1/me", response);
    }

    public static async Task<IResult> Login(LoginRequest request, SignInManager<ApplicationUser> signIn,
        UserManager<ApplicationUser> users, ApplicationDbContext db, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
            return Results.Problem("Email and password are required.", statusCode: 400);
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null) return Results.Problem("Invalid email or password.", statusCode: 401);
        var result = await signIn.PasswordSignInAsync(user, request.Password, request.RememberMe, lockoutOnFailure: true);
        if (result.IsLockedOut) return Results.Problem("Account temporarily locked. Try again later.", statusCode: 423);
        if (!result.Succeeded) return Results.Problem("Invalid email or password.", statusCode: 401);
        return Results.Ok(await BuildUserResponse(user, db, ct));
    }

    public static async Task<IResult> Logout(SignInManager<ApplicationUser> signIn)
    { await signIn.SignOutAsync(); return Results.NoContent(); }

    public static async Task<IResult> Me(UserManager<ApplicationUser> users,
        System.Security.Claims.ClaimsPrincipal principal, ApplicationDbContext db, CancellationToken ct)
    {
        var user = await users.GetUserAsync(principal);
        return user is null ? Results.Unauthorized() : Results.Ok(await BuildUserResponse(user, db, ct));
    }

    private static async Task<AuthUserResponse> BuildUserResponse(ApplicationUser user,
        ApplicationDbContext db, CancellationToken ct)
    {
        var memberships = await db.TenantMemberships.AsNoTracking()
            .Where(x => x.UserId == user.Id)
            .Select(x => new AuthMembershipResponse(x.TenantId, x.Tenant.Name, x.Role))
            .ToListAsync(ct);
        var role = memberships.Any(x => x.Role == "Owner") ? "Owner"
            : memberships.Any(x => x.Role == "Admin") ? "Admin"
            : memberships.Any(x => x.Role == "Teacher") ? "Teacher"
            : "Student";
        return new AuthUserResponse(user.Id, user.Email!, user.DisplayName, role, memberships);
    }
}

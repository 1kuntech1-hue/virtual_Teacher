using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using VirtualTeacher.Api.Auth;
using VirtualTeacher.Api.Data;

namespace VirtualTeacher.Api.Support;

public sealed record ForgotPasswordRequest([property: Required, EmailAddress, MaxLength(256)] string Email);
public sealed record ResetPasswordRequest(
    [property: Required, EmailAddress, MaxLength(256)] string Email,
    [property: Required, MaxLength(2048)] string Token,
    [property: Required, MinLength(10), MaxLength(128)] string NewPassword);
public sealed record SupportRequest(
    [property: Required, MinLength(2), MaxLength(120)] string Name,
    [property: Required, EmailAddress, MaxLength(256)] string Email,
    [property: Required, MinLength(3), MaxLength(160)] string Subject,
    [property: Required, MinLength(10), MaxLength(5000)] string Message);

public static class SupportEndpoints
{
    public static async Task<IResult> ForgotPassword(
        ForgotPasswordRequest request, UserManager<ApplicationUser> users,
        SmtpEmailSender emailSender, IConfiguration configuration, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(configuration["Smtp:Host"]) || string.IsNullOrWhiteSpace(configuration["Smtp:From"]))
            return Results.Problem("Password recovery email is not configured. Please contact your institution administrator.", statusCode: 503);

        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is not null)
        {
            var token = await users.GeneratePasswordResetTokenAsync(user);
            var encoded = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
            var origin = (configuration["WebClient:Origin"] ?? "http://localhost:3000").TrimEnd('/');
            var link = $"{origin}/reset-password?email={Uri.EscapeDataString(user.Email!)}&token={Uri.EscapeDataString(encoded)}";
            var html = $"<p>We received a request to reset your Virtual Teacher password.</p><p><a href=\"{link}\">Reset your password</a></p><p>If you did not request this, you can ignore this email.</p>";
            _ = await emailSender.SendAsync(user.Email!, "Reset your Virtual Teacher password", html, ct);
        }
        // Same response for known and unknown addresses to prevent account enumeration.
        return Results.Accepted(value: new { message = "If an account exists for that email, password reset instructions will be sent." });
    }

    public static async Task<IResult> ResetPassword(
        ResetPasswordRequest request, UserManager<ApplicationUser> users, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null) return Results.BadRequest(new { error = "The reset link is invalid or expired." });
        try
        {
            var token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(request.Token));
            var result = await users.ResetPasswordAsync(user, token, request.NewPassword);
            if (!result.Succeeded)
                return Results.ValidationProblem(result.Errors.GroupBy(x => x.Code)
                    .ToDictionary(g => g.Key, g => g.Select(x => x.Description).ToArray()));
            return Results.Ok(new { message = "Password has been reset. You can now sign in." });
        }
        catch (FormatException)
        {
            return Results.BadRequest(new { error = "The reset link is invalid or expired." });
        }
    }

    public static async Task<IResult> CreateSupportRequest(
        SupportRequest request, ApplicationDbContext db, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length < 2 ||
            string.IsNullOrWhiteSpace(request.Email) || !System.Net.Mail.MailAddress.TryCreate(request.Email.Trim(), out _) ||
            string.IsNullOrWhiteSpace(request.Subject) || request.Subject.Trim().Length < 3 ||
            string.IsNullOrWhiteSpace(request.Message) || request.Message.Trim().Length < 10)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["request"] = ["Enter a valid name, email, subject and message."] });

        var ticket = new SupportTicket
        {
            Name = request.Name.Trim(),
            Email = request.Email.Trim(),
            Subject = request.Subject.Trim(),
            Message = request.Message.Trim()
        };
        db.SupportTickets.Add(ticket);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new
        {
            ticketId = ticket.Id,
            status = ticket.Status,
            message = "Your support request has been received."
        });
    }
}

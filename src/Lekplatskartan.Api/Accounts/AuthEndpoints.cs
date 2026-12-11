using System.ComponentModel.DataAnnotations;
using System.Text;
using Lekplatskartan.Api.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lekplatskartan.Api.Accounts;

internal static class AuthEndpoints
{
    internal sealed record Registration(string? Email, string? Password, string? DisplayName, bool AcceptTerms, bool ConfirmAdult);
    private sealed record Credentials(string? Email, string? Password, bool RememberMe);
    private sealed record EmailRequest(string? Email);
    private sealed record ResetRequest(Guid UserId, string? Code, string? Password);

    public static void MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth");
        auth.MapGet("/csrf", (HttpContext ctx, IAntiforgery antiforgery) =>
            Results.Ok(new { token = antiforgery.GetAndStoreTokens(ctx).RequestToken }));
        auth.MapGet("/providers", (IConfiguration config) => Results.Ok(new { google = AccountServices.GoogleConfigured(config) }));
        auth.MapPost("/register", Register).RequireRateLimiting(AccountServices.AuthLimit);
        auth.MapGet("/confirm-email", ConfirmEmail);
        auth.MapPost("/resend-confirmation", ResendConfirmation).RequireRateLimiting(AccountServices.AuthLimit);
        auth.MapPost("/login", Login).RequireRateLimiting(AccountServices.AuthLimit);
        auth.MapPost("/logout", async (SignInManager<AppUser> signIn) =>
        {
            await signIn.SignOutAsync();
            return Results.NoContent();
        }).RequireAuthorization();
        auth.MapPost("/forgot-password", ForgotPassword).RequireRateLimiting(AccountServices.AuthLimit);
        auth.MapPost("/reset-password", ResetPassword).RequireRateLimiting(AccountServices.AuthLimit);
    }

    private static async Task<IResult> Register(Registration input, HttpContext ctx, AppDbContext db,
        UserManager<AppUser> users, IEmailSender<AppUser> emailSender, TimeProvider clock, ILogger<AppUser> logger, CancellationToken ct)
    {
        var errors = RegistrationErrors(input.DisplayName, input.AcceptTerms, input.ConfirmAdult);
        var email = input.Email?.Trim();
        if (!ValidEmail(email))
        {
            errors["email"] = ["Enter a valid email address."];
        }
        if (!ValidNewPassword(input.Password))
        {
            errors["password"] = ["Use a password of 10 to 256 characters."];
        }
        if (errors.Count != 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = NewUser(email!, input.DisplayName!, clock.GetUtcNow());
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        IdentityResult result;
        try
        {
            result = await users.CreateAsync(user, input.Password!);
            if (result.Succeeded)
            {
                result = await users.AddToRoleAsync(user, AccountRoles.User);
            }
            if (!result.Succeeded)
            {
                return IdentityError(result);
            }
            try
            {
                await SendConfirmation(ctx, user, users, emailSender);
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                logger.LogError(error, "Registration confirmation email could not be sent.");
                return Results.Problem(statusCode: 503, title: "Kunde inte skicka bekräftelsemejl, försök igen");
            }
            await transaction.CommitAsync(CancellationToken.None);
        }
        catch (DbUpdateException e) when (IsDuplicate(e))
        {
            return Results.Problem(statusCode: 400, title: "Unable to register this account");
        }

        return Results.Json(new { email = user.Email }, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> ConfirmEmail(string? userId, string? code, UserManager<AppUser> users)
    {
        var token = Decode(code);
        var user = Guid.TryParse(userId, out var id) && token is not null ? await users.FindByIdAsync(id.ToString()) : null;
        var confirmed = user is not null && (await users.ConfirmEmailAsync(user, token!)).Succeeded;
        return Results.LocalRedirect(confirmed ? "/bekrafta-epost?status=confirmed" : "/bekrafta-epost?status=invalid");
    }

    private static async Task<IResult> ResendConfirmation(EmailRequest input, HttpContext ctx,
        UserManager<AppUser> users, IEmailSender<AppUser> emailSender)
    {
        if (await FindByEmail(users, input.Email) is { EmailConfirmed: false } user)
        {
            await SendConfirmation(ctx, user, users, emailSender);
        }
        return Results.Accepted();
    }

    private static async Task<IResult> Login(Credentials input, UserManager<AppUser> users,
        SignInManager<AppUser> signIn, IConfiguration config)
    {
        var user = await FindByEmail(users, input.Email);
        if (user is null || input.Password is not { Length: > 0 and <= 256 })
        {
            return InvalidLogin();
        }

        var result = await signIn.CheckPasswordSignInAsync(user, input.Password, lockoutOnFailure: true);
        if (result.IsNotAllowed)
        {
            // Check the credentials before disclosing confirmation status. Include failed attempts in lockout.
            if (await users.IsLockedOutAsync(user))
            {
                return LockedOut();
            }
            if (await users.CheckPasswordAsync(user, input.Password))
            {
                return Results.Problem(statusCode: 403, title: "Email confirmation required");
            }
            await users.AccessFailedAsync(user);
            return await users.IsLockedOutAsync(user) ? LockedOut() : InvalidLogin();
        }
        if (result.IsLockedOut)
        {
            return LockedOut();
        }
        if (!result.Succeeded)
        {
            return InvalidLogin();
        }

        await GrantConfiguredAdmin(user, users, config);
        await signIn.SignInAsync(user, input.RememberMe);
        return Results.Ok(await AccountEndpoints.Profile(user, users));
    }

    private static async Task<IResult> ForgotPassword(EmailRequest input, HttpContext ctx, UserManager<AppUser> users,
        IEmailSender<AppUser> emailSender)
    {
        if (await FindByEmail(users, input.Email) is { EmailConfirmed: true, PasswordHash: not null } user)
        {
            var code = Encode(await users.GeneratePasswordResetTokenAsync(user));
            var url = Link(ctx, "/aterstall-losenord", user.Id, code);
            await emailSender.SendPasswordResetLinkAsync(user, user.Email!, url);
        }
        return Results.Accepted();
    }

    private static async Task<IResult> ResetPassword(ResetRequest input, UserManager<AppUser> users)
    {
        if (!ValidNewPassword(input.Password))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["password"] = ["Use a password of 10 to 256 characters."] });
        }
        var token = Decode(input.Code);
        var user = token is not null ? await users.FindByIdAsync(input.UserId.ToString()) : null;
        if (user is not { EmailConfirmed: true, PasswordHash: not null })
        {
            return Results.Problem(statusCode: 400, title: "Invalid password reset link");
        }
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        var result = await users.ResetPasswordAsync(user, token!, input.Password!);
        return result.Succeeded ? Results.NoContent() : IdentityError(result);
    }

    internal static async Task GrantConfiguredAdmin(AppUser user, UserManager<AppUser> users, IConfiguration config)
    {
        // Development may permit unconfirmed password sign-in. Privileged bootstrap still requires verified ownership.
        if (user.EmailConfirmed && (config.GetSection("Auth:AdminEmails").Get<string[]>() ?? [])
            .Any(email => string.Equals(email.Trim(), user.Email, StringComparison.OrdinalIgnoreCase)) &&
            !await users.IsInRoleAsync(user, AccountRoles.Admin))
        {
            var result = await users.AddToRoleAsync(user, AccountRoles.Admin);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException("Could not grant configured admin role.");
            }
        }
    }

    internal static Dictionary<string, string[]> RegistrationErrors(string? displayName, bool acceptTerms, bool confirmAdult)
    {
        var errors = new Dictionary<string, string[]>();
        if (!ValidDisplayName(displayName))
        {
            errors["displayName"] = ["Enter a display name of 1 to 80 characters."];
        }
        if (!acceptTerms)
        {
            errors["acceptTerms"] = ["Accept the terms to register."];
        }
        if (!confirmAdult)
        {
            errors["confirmAdult"] = ["Confirm that you are at least 18 years old."];
        }
        return errors;
    }

    internal static bool ValidDisplayName(string? name) => name?.Trim().Length is > 0 and <= 80;
    internal static bool ValidEmail(string? email) => email is { Length: > 0 and <= 256 } && new EmailAddressAttribute().IsValid(email);
    private static bool ValidNewPassword(string? password) => password is { Length: >= 10 and <= 256 };

    internal static AppUser NewUser(string email, string displayName, DateTimeOffset now) => new()
    {
        UserName = email,
        Email = email,
        DisplayName = displayName.Trim(),
        CreatedAt = now,
        AcceptedTermsAt = now,
        ConfirmedAdultAt = now
    };

    internal static bool IsDuplicate(DbUpdateException e) =>
        e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    internal static IResult IdentityError(IdentityResult result) => Results.ValidationProblem(result.Errors
        .GroupBy(error => error.Code).ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray()));

    private static IResult InvalidLogin() => Results.Problem(statusCode: 401, title: "Invalid email or password");
    private static IResult LockedOut() => Results.Problem(statusCode: 423, title: "Account temporarily locked");

    private static Task<AppUser?> FindByEmail(UserManager<AppUser> users, string? email) =>
        email?.Trim() is { } trimmed && ValidEmail(trimmed) ? users.FindByEmailAsync(trimmed) : Task.FromResult<AppUser?>(null);

    private static async Task SendConfirmation(HttpContext ctx, AppUser user, UserManager<AppUser> users,
        IEmailSender<AppUser> emailSender)
    {
        var code = Encode(await users.GenerateEmailConfirmationTokenAsync(user));
        await emailSender.SendConfirmationLinkAsync(user, user.Email!, Link(ctx, "/api/auth/confirm-email", user.Id, code));
    }

    private static string Link(HttpContext ctx, string path, Guid userId, string code)
    {
        var config = ctx.RequestServices.GetRequiredService<IConfiguration>();
        var env = ctx.RequestServices.GetRequiredService<IWebHostEnvironment>();
        var configured = config["Auth:PublicOrigin"] ?? (env.IsProduction() ? config["Site:BaseUrl"] : null);
        var requestOrigin = $"{ctx.Request.Scheme}://{ctx.Request.Host}";
        var local = env.IsDevelopment() || env.IsEnvironment("E2E");
        if (!Uri.TryCreate(configured ?? requestOrigin, UriKind.Absolute, out var origin) ||
            origin.AbsolutePath != "/" || origin.Query.Length != 0 || origin.Fragment.Length != 0 || origin.UserInfo.Length != 0 ||
            !(origin.Scheme == "https" && configured is not null || local && origin.IsLoopback && origin.Scheme is "http" or "https"))
        {
            throw new InvalidOperationException("Set Auth:PublicOrigin to the public HTTPS origin.");
        }
        return QueryHelpers.AddQueryString(new Uri(origin, path).AbsoluteUri, new Dictionary<string, string?>
        {
            ["userId"] = userId.ToString(),
            ["code"] = code
        });
    }

    private static string Encode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    private static string? Decode(string? code)
    {
        if (code is not { Length: > 0 and <= 2048 })
        {
            return null;
        }
        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

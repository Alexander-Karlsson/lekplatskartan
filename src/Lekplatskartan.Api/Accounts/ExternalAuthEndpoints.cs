using System.Security.Claims;
using Lekplatskartan.Api.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Accounts;

internal static class ExternalAuthEndpoints
{
    private const string CallbackPath = "/api/auth/external/callback";
    private const string ReturnUrlKey = "returnUrl";
    private const string Failed = "/logga-in?google=failed";
    private const string ExistingAccount = "/logga-in?google=existing";

    private sealed record GoogleRegistration(string? DisplayName, bool AcceptTerms, bool ConfirmAdult);

    public static void MapExternalAuthEndpoints(this WebApplication app)
    {
        var external = app.MapGroup("/api/auth/external");
        external.MapGet("/google", ChallengeGoogle).RequireRateLimiting(AccountServices.AuthLimit);
        external.MapGet("/callback", Callback);
        external.MapPost("/google/complete", CompleteRegistration).RequireRateLimiting(AccountServices.AuthLimit);
        external.MapPost("/google/link", Link).RequireAuthorization().RequireRateLimiting(AccountServices.AuthLimit);
    }

    private static IResult ChallengeGoogle(string? returnUrl, bool? link, HttpContext ctx, IConfiguration config,
        UserManager<AppUser> users, SignInManager<AppUser> signIn)
    {
        if (!AccountServices.GoogleConfigured(config))
        {
            return Results.Problem(statusCode: 503, title: "Google sign-in is unavailable");
        }
        if (returnUrl is not null && !IsLocal(returnUrl))
        {
            return Results.Problem(statusCode: 400, title: "Invalid return URL");
        }
        var userId = link is true ? users.GetUserId(ctx.User) : null;
        if (link is true && userId is null)
        {
            return Results.Challenge();
        }

        var callback = link is true ? QueryHelpers.AddQueryString(CallbackPath, "link", "true") : CallbackPath;
        var properties = signIn.ConfigureExternalAuthenticationProperties(GoogleDefaults.AuthenticationScheme, callback, userId);
        properties.Items[ReturnUrlKey] = returnUrl ?? "/";
        return Results.Challenge(properties, [GoogleDefaults.AuthenticationScheme]);
    }

    private static async Task<IResult> Callback(bool? link, HttpContext ctx, UserManager<AppUser> users,
        SignInManager<AppUser> signIn, IConfiguration config)
    {
        if (link is true)
        {
            var id = users.GetUserId(ctx.User);
            var connection = id is null ? null : await signIn.GetExternalLoginInfoAsync(id);
            if (GoogleEmail(connection) is null)
            {
                return await Reject(ctx, "/profil?google=failed");
            }
            return Results.LocalRedirect("/profil?google=link");
        }

        var info = await signIn.GetExternalLoginInfoAsync();
        if (GoogleEmail(info) is not { } email || IsLink(info))
        {
            return await Reject(ctx, Failed);
        }

        var user = await users.FindByLoginAsync(info!.LoginProvider, info.ProviderKey);
        if (user is null)
        {
            if (await users.FindByEmailAsync(email) is not null)
            {
                return await Reject(ctx, ExistingAccount);
            }
            return Results.LocalRedirect("/registrera?google=1");
        }

        if (!await signIn.CanSignInAsync(user) || await users.IsLockedOutAsync(user))
        {
            return await Reject(ctx, Failed);
        }
        await AuthEndpoints.GrantConfiguredAdmin(user, users, config);
        await signIn.SignInAsync(user, isPersistent: false, GoogleDefaults.AuthenticationScheme);
        await ctx.SignOutAsync(IdentityConstants.ExternalScheme);
        return Results.LocalRedirect(ReturnUrl(info));
    }

    private static async Task<IResult> CompleteRegistration(GoogleRegistration input, HttpContext ctx, AppDbContext db,
        UserManager<AppUser> users, SignInManager<AppUser> signIn, IConfiguration config, TimeProvider clock, CancellationToken ct)
    {
        var info = await signIn.GetExternalLoginInfoAsync();
        if (GoogleEmail(info) is not { } email || IsLink(info))
        {
            return Results.Problem(statusCode: 400, title: "Google sign-in has expired");
        }
        var errors = AuthEndpoints.RegistrationErrors(input.DisplayName, input.AcceptTerms, input.ConfirmAdult);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await users.FindByEmailAsync(email) is not null)
        {
            return Results.Problem(statusCode: 409, title: "Sign in to the existing account to link Google");
        }

        var user = AuthEndpoints.NewUser(email, input.DisplayName!, clock.GetUtcNow());
        user.EmailConfirmed = true;
        try
        {
            var result = await users.CreateAsync(user);
            if (result.Succeeded)
            {
                result = await users.AddToRoleAsync(user, AccountRoles.User);
            }
            if (result.Succeeded)
            {
                result = await users.AddLoginAsync(user, info!);
            }
            if (!result.Succeeded)
            {
                return AuthEndpoints.IdentityError(result);
            }
            await AuthEndpoints.GrantConfiguredAdmin(user, users, config);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException e) when (AuthEndpoints.IsDuplicate(e))
        {
            return Results.Problem(statusCode: 409, title: "This account already exists");
        }
        await signIn.SignInAsync(user, isPersistent: false, GoogleDefaults.AuthenticationScheme);
        await ctx.SignOutAsync(IdentityConstants.ExternalScheme);
        return Results.Ok(new { user = await AccountEndpoints.Profile(user, users), returnUrl = ReturnUrl(info!) });
    }

    private static async Task<IResult> Link(HttpContext ctx, UserManager<AppUser> users, SignInManager<AppUser> signIn)
    {
        var user = await users.GetUserAsync(ctx.User);
        var info = user is null ? null : await signIn.GetExternalLoginInfoAsync(user.Id.ToString());
        if (GoogleEmail(info) is not { } email || user is not { EmailConfirmed: true } ||
            users.NormalizeEmail(email) != user.NormalizedEmail)
        {
            await ctx.SignOutAsync(IdentityConstants.ExternalScheme);
            return Results.Problem(statusCode: 400, title: "Link Google using the same confirmed email address");
        }
        IdentityResult result;
        try
        {
            result = await users.AddLoginAsync(user, info!);
        }
        catch (DbUpdateException e) when (AuthEndpoints.IsDuplicate(e))
        {
            return Results.Problem(statusCode: 409, title: "The Google account is already linked");
        }
        await ctx.SignOutAsync(IdentityConstants.ExternalScheme);
        return result.Succeeded ? Results.Ok(await AccountEndpoints.Profile(user, users)) : AuthEndpoints.IdentityError(result);
    }

    private static string? GoogleEmail(ExternalLoginInfo? info)
    {
        var email = info?.Principal.FindFirstValue(ClaimTypes.Email);
        return info?.LoginProvider == GoogleDefaults.AuthenticationScheme &&
            bool.TryParse(info.Principal.FindFirstValue(AccountServices.VerifiedEmail), out var verified) && verified &&
            AuthEndpoints.ValidEmail(email) ? email : null;
    }

    private static bool IsLink(ExternalLoginInfo? info) =>
        info?.AuthenticationProperties?.Items.ContainsKey("XsrfId") is true;

    private static string ReturnUrl(ExternalLoginInfo info) =>
        info.AuthenticationProperties?.Items.TryGetValue(ReturnUrlKey, out var url) is true && url is not null &&
        IsLocal(url) ? url : "/";

    private static bool IsLocal(string url)
    {
        var path = Uri.UnescapeDataString(url.Split('?', '#')[0]);
        return url.StartsWith('/') && path.StartsWith('/') && !path.StartsWith("//", StringComparison.Ordinal) &&
            !path.Contains('\\') && !url.Any(char.IsControl) && !path.Any(char.IsControl);
    }

    private static async Task<IResult> Reject(HttpContext ctx, string location)
    {
        await ctx.SignOutAsync(IdentityConstants.ExternalScheme);
        return Results.LocalRedirect(location);
    }
}

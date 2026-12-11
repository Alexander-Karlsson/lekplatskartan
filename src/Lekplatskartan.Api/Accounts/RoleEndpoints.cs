using Lekplatskartan.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Accounts;

internal static class RoleEndpoints
{
    private sealed record RoleInput(string[]? Roles);

    public static void MapRoleEndpoints(this WebApplication app)
    {
        app.MapGet("/api/moderation/ping", () => Results.Ok(new { status = "ok" }))
            .RequireAuthorization(AccountRoles.RequireModerator);
        var admin = app.MapGroup("/api/admin/users").RequireAuthorization(AccountRoles.RequireAdmin);
        admin.MapGet("", List);
        admin.MapPut("/{id:guid}/roles", SetRoles);
    }

    private static async Task<IResult> List(int? page, int? pageSize, AppDbContext db, CancellationToken ct)
    {
        var number = page ?? 1;
        var size = pageSize ?? 25;
        if (number < 1 || size is < 1 or > 100 || (long)(number - 1) * size > int.MaxValue)
        {
            return Results.Problem(statusCode: 400, title: "Invalid pagination");
        }
        var users = await db.Users.AsNoTracking().OrderBy(u => u.Id).Skip((number - 1) * size).Take(size)
            .Select(u => new
            {
                u.Id,
                u.Email,
                roles = (from assigned in db.UserRoles
                         join role in db.Roles on assigned.RoleId equals role.Id
                         where assigned.UserId == u.Id
                         orderby role.Name
                         select role.Name).ToArray()
            }).ToListAsync(ct);
        return Results.Ok(new { page = number, pageSize = size, users });
    }

    private static async Task<IResult> SetRoles(Guid id, RoleInput input, UserManager<AppUser> users,
        AppDbContext db, CancellationToken ct)
    {
        if (input.Roles is null || input.Roles.Length > AccountRoles.All.Length ||
            input.Roles.Any(role => !AccountRoles.All.Contains(role, StringComparer.Ordinal)))
        {
            return Results.Problem(statusCode: 400, title: "Invalid roles");
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await users.FindByIdAsync(id.ToString()) is not { } user)
        {
            return Results.Problem(statusCode: 404, title: "User not found");
        }

        var current = await users.GetRolesAsync(user);
        var remove = current.Except(input.Roles, StringComparer.Ordinal).ToArray();
        var add = input.Roles.Except(current, StringComparer.Ordinal).ToArray();
        if (remove.Length == 0 && add.Length == 0)
        {
            return Results.NoContent();
        }
        var result = await users.RemoveFromRolesAsync(user, remove);
        if (result.Succeeded)
        {
            result = await users.AddToRolesAsync(user, add);
        }
        if (result.Succeeded)
        {
            result = await users.UpdateSecurityStampAsync(user);
        }
        if (!result.Succeeded)
        {
            return AuthEndpoints.IdentityError(result);
        }
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }
}

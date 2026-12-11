using Lekplatskartan.Domain;
using Microsoft.AspNetCore.Identity;

namespace Lekplatskartan.Api.Accounts;

public sealed class AppUser : IdentityUser<Guid>
{
    public DateTimeOffset? BannedUntil { get; set; }
    public bool TemporarilyHidden { get; set; }
    public string DisplayName { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset AcceptedTermsAt { get; set; }
    public DateTimeOffset ConfirmedAdultAt { get; set; }
}

public sealed class Favorite
{
    public Guid UserId { get; set; }
    public Guid PlaceId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Place Place { get; set; } = null!;
}

internal static class AccountRoles
{
    public const string User = "user";
    public const string Moderator = "moderator";
    public const string Admin = "admin";
    public const string RequireModerator = "RequireModerator";
    public const string RequireAdmin = "RequireAdmin";
    public static readonly string[] All = [User, Moderator, Admin];
}

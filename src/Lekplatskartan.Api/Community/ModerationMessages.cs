using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Community;

internal sealed class ModerationMessages(AppDbContext db, IEmailSender<AppUser> sender,
    IConfiguration config, ILogger<ModerationMessages> logger)
{
    internal string Contact => config["Site:ModerationEmail"] ?? "moderering@lekplatskartan.se";

    internal async Task<Mail?> Notify(Guid? owner, string title, string statement, DateTimeOffset now, CancellationToken ct)
    {
        if (owner is not Guid userId) return null;
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return null;

        var notification = new Notification
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Kind = "moderation",
            Title = title,
            Body = statement,
            CreatedAt = now
        };
        db.Notifications.Add(notification);
        return user.EmailConfirmed && user.Email is { } email ? new(email, title, statement) : null;
    }

    internal string Statement(string what, string reason, Guid id) =>
        $"{what}\n\n{reason}\n\nBegär omprövning genom att kontakta {Contact}. Ange ärende {id}.";

    internal async Task Send(Mail? mail)
    {
        if (mail is null) return;
        try
        {
            if (sender is not IModerationEmailSender moderationEmail)
                throw new InvalidOperationException("The configured mailer has no moderation support.");
            await moderationEmail.SendModerationAsync(mail.Email, mail.Subject, mail.Body);
        }
        catch (Exception error)
        {
            logger.LogWarning("Moderation email failed ({ErrorType}).", error.GetType().Name);
        }
    }

    internal sealed record Mail(string Email, string Subject, string Body);
}

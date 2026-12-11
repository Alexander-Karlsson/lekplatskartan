using System.Net;
using System.Net.Mail;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;

namespace Lekplatskartan.Api.Accounts;

public interface IModerationEmailSender : IEmailSender<AppUser>
{
    Task SendModerationAsync(string email, string subject, string body);
}

internal abstract class AccountEmail : IModerationEmailSender
{
    public Task SendConfirmationLinkAsync(AppUser user, string email, string confirmationLink) =>
        Send(email, "Bekräfta din e-postadress på Lekplatskartan",
            $"Bekräfta din e-postadress genom att öppna länken:\n{confirmationLink}", confirmationLink);

    public Task SendPasswordResetLinkAsync(AppUser user, string email, string resetLink) =>
        Send(email, "Återställ ditt lösenord på Lekplatskartan",
            $"Öppna länken för att välja ett nytt lösenord. Du kan bortse från brevet om du inte begärde det.\n{resetLink}", resetLink);

    public Task SendPasswordResetCodeAsync(AppUser user, string email, string resetCode) =>
        Send(email, "Kod för lösenordsåterställning på Lekplatskartan",
            $"Din kod för lösenordsåterställning är {resetCode}.", null);

    public Task SendModerationAsync(string email, string subject, string body) => Send(email, subject, body, null);

    protected abstract Task Send(string email, string subject, string body, string? link);
}

internal sealed class PickupAccountEmail(
    IConfiguration config, IWebHostEnvironment environment, ILogger<PickupAccountEmail> logger) : AccountEmail
{
    protected override async Task Send(string email, string subject, string body, string? link)
    {
        var directory = Path.GetFullPath(config["Email:PickupDirectory"] ?? "App_Data/mail", environment.ContentRootPath);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(new { email, subject, body, link }));
        File.Move(path + ".tmp", path);
        logger.LogInformation("Development email written to {Path}. Link: {Link}", path, link);
    }
}

internal sealed class SmtpAccountEmail(IConfiguration config) : AccountEmail
{
    protected override async Task Send(string email, string subject, string body, string? link)
    {
        var smtp = config.GetSection("Email:Smtp");
        var host = smtp["Host"] ?? throw new InvalidOperationException("Email:Smtp:Host is required.");
        var from = smtp["From"] ?? throw new InvalidOperationException("Email:Smtp:From is required.");
        using var client = new SmtpClient(host, smtp.GetValue("Port", 587)) { EnableSsl = true };
        if (smtp["User"] is { Length: > 0 } user)
        {
            client.Credentials = new NetworkCredential(user, smtp["Password"]);
        }
        using var message = new MailMessage(from, email, subject, body);
        await client.SendMailAsync(message);
    }
}

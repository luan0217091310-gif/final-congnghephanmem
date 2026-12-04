using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using SaigonBite.Core.Security;

namespace SaigonBite.Data.Email;

public sealed record EmailMessage(string To, string Subject, string TextBody, string? HtmlBody = null);

/// <summary>
/// Outgoing mail port. Controllers and the order notifier depend on this interface, never on SMTP, so the tests use an
/// in-memory fake and a deployment without SMTP credentials keeps the simulated codes of the Specification (section 2.A).
/// </summary>
public interface IEmailSender
{
    bool Enabled { get; }
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}

/// <summary>Used when SMTP is not configured: registration and password reset fall back to the on-screen simulated code.</summary>
public sealed class DisabledEmailSender : IEmailSender
{
    public bool Enabled => false;

    public Task SendAsync(EmailMessage message, CancellationToken ct = default) =>
        throw new InvalidOperationException("SMTP is not configured.");
}

/// <summary>
/// The "Smtp" configuration section. The user name and the password are secrets: they come from environment variables
/// (Azure App Service application settings) or from the git-ignored appsettings.Local.json, never from source control.
/// </summary>
public sealed class SmtpSettings
{
    public bool Enabled { get; set; }
    public string Host { get; set; } = "smtp.gmail.com";
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string? FromAddress { get; set; }
    public string FromName { get; set; } = "SaigonBite";
    /// <summary>Public address of the site (for example the Azure URL); order emails link to the order when it is set.</summary>
    public string? PublicUrl { get; set; }
    public bool OrderNotifications { get; set; } = true;

    public string Sender => string.IsNullOrWhiteSpace(FromAddress) ? UserName?.Trim() ?? "" : FromAddress.Trim();

    public bool IsComplete => !string.IsNullOrWhiteSpace(Host) && Port is > 0 and <= 65535 &&
                              !string.IsNullOrWhiteSpace(UserName) && !string.IsNullOrWhiteSpace(Password) &&
                              AccountRules.IsEmail(Sender);

    /// <summary>"https://site.example/Orders/Detail/12", or null without a valid absolute http(s) PublicUrl.</summary>
    public string? OrderLink(int orderId) =>
        Uri.TryCreate(PublicUrl?.Trim(), UriKind.Absolute, out var site) && site.Scheme is "https" or "http"
            ? $"{site.GetLeftPart(UriPartial.Authority)}/Orders/Detail/{orderId}"
            : null;
}

/// <summary>SMTP with STARTTLS (Gmail: smtp.gmail.com:587 with a 16-character app password).</summary>
public sealed class SmtpEmailSender(SmtpSettings settings) : IEmailSender
{
    public bool Enabled => true;

    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        using var mail = new MailMessage
        {
            From = new MailAddress(settings.Sender, settings.FromName, Encoding.UTF8),
            Subject = message.Subject,
            SubjectEncoding = Encoding.UTF8,
            Body = message.TextBody,
            BodyEncoding = Encoding.UTF8,
            IsBodyHtml = false
        };
        mail.To.Add(new MailAddress(message.To));
        if (message.HtmlBody is { } html)
            mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(html, Encoding.UTF8, MediaTypeNames.Text.Html));

        using var client = new SmtpClient(settings.Host, settings.Port)
        {
            EnableSsl = settings.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false,
            // Google shows app passwords in groups of four ("abcd efgh ijkl mnop"); the spaces are not part of the password.
            Credentials = new NetworkCredential(settings.UserName!.Trim(), settings.Password!.Replace(" ", "")),
            Timeout = 20_000
        };
        await client.SendMailAsync(mail, ct);
    }
}

public static class EmailAddresses
{
    // RFC 2606 and RFC 6761 names never receive mail. Seeded demo accounts use them, so the app does not send to them.
    private static readonly string[] ReservedDomains = ["example.com", "example.net", "example.org"];
    private static readonly string[] ReservedSuffixes = [".example", ".invalid", ".test", ".localhost", ".local"];

    public static bool IsDeliverable(string? address)
    {
        if (!AccountRules.IsEmail(address?.Trim())) return false;
        var host = address!.Trim()[(address.Trim().LastIndexOf('@') + 1)..].ToLowerInvariant();
        return !ReservedDomains.Any(domain => host == domain || host.EndsWith("." + domain, StringComparison.Ordinal)) &&
               !ReservedSuffixes.Any(suffix => host.EndsWith(suffix, StringComparison.Ordinal)) && host != "localhost";
    }

    /// <summary>"luan.nguyen@gmail.com" becomes "l***n@gmail.com", so a page can say where a code went without showing the address.</summary>
    public static string Mask(string address)
    {
        address = address.Trim();
        var at = address.LastIndexOf('@');
        if (at <= 0) return "***";
        var local = address[..at];
        var shown = local.Length <= 2 ? local[..1] + "***" : $"{local[0]}***{local[^1]}";
        return shown + address[at..];
    }
}

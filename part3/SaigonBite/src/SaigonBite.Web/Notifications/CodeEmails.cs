using System.Net;
using SaigonBite.Data.Email;
using SaigonBite.Web.Localization;

namespace SaigonBite.Web.Notifications;

/// <summary>The verification and password-reset code emails, in the language the visitor is using (NFR3).</summary>
public static class CodeEmails
{
    public enum Purpose { Registration, PasswordReset }

    public static EmailMessage Build(ITextProvider text, Purpose purpose, string code, string to)
    {
        var prefix = purpose == Purpose.Registration ? "Email.Register" : "Email.Reset";
        var subject = string.Format(text[prefix + ".Subject"], code);
        var intro = text[prefix + ".Intro"];
        var expiry = text["Email.Code.Expiry"];
        var ignore = text["Email.Code.Ignore"];

        var plain = $"{intro}\r\n\r\n    {code}\r\n\r\n{expiry}\r\n{ignore}\r\n\r\nSaigonBite\r\n";
        var html =
            "<!DOCTYPE html><html><body style=\"margin:0;background:#f6f4f1;font-family:Segoe UI,Arial,sans-serif;color:#222\">" +
            "<div style=\"max-width:520px;margin:24px auto;background:#fff;border-radius:12px;overflow:hidden;border:1px solid #eee\">" +
            "<div style=\"background:#c2410c;color:#fff;padding:16px 24px;font-size:18px;font-weight:600\">SaigonBite</div>" +
            $"<div style=\"padding:24px\"><p>{E(intro)}</p>" +
            $"<p style=\"font-size:32px;font-weight:700;letter-spacing:8px;text-align:center;margin:24px 0\">{E(code)}</p>" +
            $"<p style=\"color:#555\">{E(expiry)}<br>{E(ignore)}</p></div></div></body></html>";
        return new EmailMessage(to, subject, plain, html);
    }

    private static string E(string value) => WebUtility.HtmlEncode(value);
}

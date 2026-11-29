using Microsoft.AspNetCore.Mvc;
using SaigonBite.Web.Localization;

namespace SaigonBite.Web.Controllers;

/// <summary>Shared helpers for controllers: translated flash messages and mapping service error codes to ModelState.</summary>
public abstract class AppController : Controller
{
    protected AppController(ITextProvider text) => Text = text;

    protected ITextProvider Text { get; }

    protected void Flash(string messageKey, string kind = "success")
    {
        TempData["FlashKey"] = messageKey;
        TempData["FlashKind"] = kind;
    }

    /// <summary>Service errors are codes such as "Error.NameDuplicate"; field names match the form's input names.</summary>
    protected void AddErrors(IReadOnlyDictionary<string, string> errors)
    {
        foreach (var (field, code) in errors)
            ModelState.AddModelError(field, Text[code]);
    }

    protected static byte[] DecodeVersion(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) return Array.Empty<byte>();
        try { return Convert.FromBase64String(base64); }
        catch (FormatException) { return Array.Empty<byte>(); }
    }

    protected static string EncodeVersion(byte[]? version) => version is null ? "" : Convert.ToBase64String(version);
}

using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Core.Catalog;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Data.Services;
using SaigonBite.Web.Localization;
using SaigonBite.Web.Models;

namespace SaigonBite.Web.Controllers;

/// <summary>UC4 vouchers (FR9): create / edit / deactivate. Business rules live in VoucherValidator and VoucherService.</summary>
[Authorize(Roles = "Admin")]
public class VouchersController : AppController
{
    /// <summary>All dates the admin sees and types are Vietnam time (UTC+7, no daylight saving), as in BR4.</summary>
    public static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private const string DateFormat = "yyyy-MM-dd'T'HH:mm";

    private readonly VoucherService _vouchers;
    public VouchersController(VoucherService vouchers, ITextProvider text) : base(text) => _vouchers = vouchers;

    public async Task<IActionResult> Index() =>
        View(new VoucherListViewModel { Vouchers = await _vouchers.GetVouchersAsync() });

    [HttpGet]
    public IActionResult Create()
    {
        var now = DateTimeOffset.UtcNow.ToOffset(VietnamOffset);
        return View("Form", new VoucherFormViewModel
        {
            ValidFrom = now.ToString(DateFormat, CultureInfo.InvariantCulture),
            ValidTo = now.AddMonths(1).ToString(DateFormat, CultureInfo.InvariantCulture)
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(VoucherFormViewModel model)
    {
        var errors = Parse(model, out var input);
        if (errors.Count == 0)
        {
            var result = await _vouchers.CreateAsync(input!);
            if (result.Success) { Flash("Msg.Created"); return RedirectToAction(nameof(Index)); }
            foreach (var e in result.Errors) errors[e.Key] = e.Value;
        }
        AddErrors(errors);
        return View("Form", model);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var voucher = await _vouchers.FindAsync(id);
        if (voucher is null) { Flash("Msg.NotFound", "warning"); return RedirectToAction(nameof(Index)); }
        return View("Form", ToForm(voucher));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, VoucherFormViewModel model)
    {
        var errors = Parse(model, out var input);
        if (errors.Count == 0)
        {
            var result = await _vouchers.UpdateAsync(id, input!, DecodeVersion(model.RowVersion));
            if (result.Success) { Flash("Msg.Updated"); return RedirectToAction(nameof(Index)); }
            if (result.NotFound) { Flash("Msg.NotFound", "warning"); return RedirectToAction(nameof(Index)); }
            if (result.Conflict)
            {
                var latest = await _vouchers.FindAsync(id);
                if (latest is null) { Flash("Msg.NotFound", "warning"); return RedirectToAction(nameof(Index)); }
                ModelState.Clear();
                ModelState.AddModelError("", Text["Msg.StaleEdit"]);
                return View("Form", ToForm(latest));
            }
            foreach (var e in result.Errors) errors[e.Key] = e.Value;
        }
        AddErrors(errors);
        return View("Form", model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive(int id, bool active)
    {
        var result = await _vouchers.SetActiveAsync(id, active);
        Flash(result.NotFound ? "Msg.NotFound" : active ? "Msg.Activated" : "Msg.Deactivated", result.NotFound ? "warning" : "success");
        return RedirectToAction(nameof(Index));
    }

    // ------------------------------------------------------------------ helpers
    /// <summary>Turns the typed text into numbers and dates, then applies VoucherValidator to what parsed so every problem is reported in one go.</summary>
    private static Dictionary<string, string> Parse(VoucherFormViewModel m, out VoucherInput? input)
    {
        var errors = new Dictionary<string, string>();
        input = null;

        if (!CatalogValidator.TryParsePrice(m.Value, out var value)) errors["Value"] = "Error.NumberInvalid";
        if (!CatalogValidator.TryParsePrice(m.MinSubtotal, out var min)) errors["MinSubtotal"] = "Error.NumberInvalid";

        decimal? cap = null;
        if (m.Type == VoucherType.Percent && !string.IsNullOrWhiteSpace(m.MaxDiscount))
        {
            if (CatalogValidator.TryParsePrice(m.MaxDiscount, out var parsedCap)) cap = parsedCap;
            else errors["MaxDiscount"] = "Error.NumberInvalid";
        }

        var fromOk = TryParseDate(m.ValidFrom, out var from);
        var toOk = TryParseDate(m.ValidTo, out var to);
        if (!fromOk) errors["ValidFrom"] = "Error.DateInvalid";
        if (!toOk) errors["ValidTo"] = "Error.DateInvalid";

        // run the real rules on whatever did parse, so the admin sees every problem at once instead of one round trip per mistake
        var candidate = new VoucherInput(m.Code, m.Type, value, cap, min, fromOk ? from : default, toOk ? to : default);
        foreach (var (field, code) in VoucherValidator.Validate(candidate))
        {
            if (errors.ContainsKey(field)) continue;                       // a number that did not parse already has its message
            if (field == "ValidTo" && !(fromOk && toOk)) continue;         // order cannot be judged without both dates
            errors[field] = code;
        }

        if (errors.Count == 0) input = candidate;
        return errors;
    }

    private static bool TryParseDate(string? text, out DateTimeOffset result)
    {
        result = default;
        if (!DateTime.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) return false;
        result = new DateTimeOffset(local, VietnamOffset);
        return true;
    }

    private static VoucherFormViewModel ToForm(Voucher v) => new()
    {
        Id = v.VoucherId, Code = v.Code, Type = v.Type,
        Value = decimal.Truncate(v.Value) == v.Value ? decimal.Truncate(v.Value).ToString(CultureInfo.InvariantCulture) : v.Value.ToString(CultureInfo.InvariantCulture),
        MaxDiscount = v.MaxDiscount is null ? null : decimal.Truncate(v.MaxDiscount.Value).ToString(CultureInfo.InvariantCulture),
        MinSubtotal = decimal.Truncate(v.MinSubtotal).ToString(CultureInfo.InvariantCulture),
        ValidFrom = v.ValidFrom.ToOffset(VietnamOffset).ToString(DateFormat, CultureInfo.InvariantCulture),
        ValidTo = v.ValidTo.ToOffset(VietnamOffset).ToString(DateFormat, CultureInfo.InvariantCulture),
        RowVersion = EncodeVersion(v.RowVersion)
    };
}


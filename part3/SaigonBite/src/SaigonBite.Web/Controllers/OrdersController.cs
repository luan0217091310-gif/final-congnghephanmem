using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Data.Services;
using SaigonBite.Web.Localization;
using SaigonBite.Web.Models;

namespace SaigonBite.Web.Controllers;

[Authorize(Roles = "LocalCustomer,ForeignTourist")]
public sealed class OrdersController(OrderService orders, OrderCancellationService cancellations, CatalogService catalog,
    PayPalCheckoutService paypal,
    AccountService accounts, IConfiguration configuration,
    ITextProvider text) : AppController(text)
{
    private int CustomerId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private bool IsDemo => configuration.GetValue<bool>("Database:SeedDemoData");

    [HttpGet]
    public async Task<IActionResult> Checkout(int id, [FromQuery] Dictionary<int, int>? items, CancellationToken ct)
    {
        var model = new CheckoutViewModel { RequestId = Guid.NewGuid() };
        if (items is not null)
            model.Items = items.Where(item => item.Value is > 0 and <= 20).ToDictionary(item => item.Key, item => (int?)item.Value);
        if (User.IsInRole(nameof(UserRole.ForeignTourist)) && await accounts.FindAsync(CustomerId, ct) is { } profile)
        {
            model.Hotel = profile.Hotel;
            model.Room = profile.Room;
        }
        return await CheckoutViewAsync(id, model, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel([FromRoute] int id, CancellationToken ct)
    {
        var result = await cancellations.CancelAsync(id, CustomerId, null, ct);
        if (result.NotFound) return NotFound();
        Flash(result.Success ? "Orders.Cancelled" : result.Decision.Code == "RefundFailed"
            ? "Orders.Cancel.RefundFailed" : "Orders.Cancel.Unavailable", result.Success ? "success" : "warning");
        return RedirectToAction(nameof(Detail), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Review([FromRoute] int id, CheckoutViewModel model, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            var quote = await orders.QuoteAsync(CustomerId, model.ToInput(id), ct);
            if (quote.Success) model.Quote = quote.Value;
            else AddErrors(quote.Errors);
        }
        return await CheckoutViewAsync(id, model, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Place([FromRoute] int id, CheckoutViewModel model, CancellationToken ct)
    {
        if (ModelState.IsValid && model.ExpectedTotal is decimal expected && model.PaymentMethod is { } method)
        {
            var result = await orders.PlaceAsync(CustomerId, model.ToInput(id), method, expected, model.RequestId,
                IsDemo && model.SimulateDecline, ct);
            if (result.Success) return RedirectToAction(nameof(Detail), new { id = result.Value });
            AddErrors(result.Errors);
            var updated = await orders.QuoteAsync(CustomerId, model.ToInput(id), ct);
            if (updated.Success) model.Quote = updated.Value;
        }
        else ModelState.AddModelError("", Text["Orders.Error.Review"]);
        return await CheckoutViewAsync(id, model, ct);
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await orders.ListAsync(CustomerId, ct));

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var order = await orders.DetailAsync(CustomerId, id, ct);
        if (order is null) return NotFound();
        if (order.Status != OrderStatus.Placed || order.Snapshot is null) return RedirectToAction(nameof(Detail), new { id });
        var model = new CheckoutViewModel
        {
            Items = order.Lines.GroupBy(line => line.ItemId).ToDictionary(group => group.Key,
                group => (int?)group.Sum(line => line.Quantity)),
            VoucherCode = order.Snapshot.VoucherCode, PaymentMethod = order.PaymentMethod,
            RowVersion = EncodeVersion(order.RowVersion)
        };
        return await EditViewAsync(order, model, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ReviewEdit([FromRoute] int id, CheckoutViewModel model, CancellationToken ct)
    {
        var order = await orders.DetailAsync(CustomerId, id, ct);
        if (order is null) return NotFound();
        if (order.Status != OrderStatus.Placed) return RedirectToAction(nameof(Detail), new { id });
        if (ModelState.IsValid)
        {
            if (!DecodeVersion(model.RowVersion).AsSpan().SequenceEqual(order.RowVersion))
            {
                Flash("Msg.StaleEdit", "warning");
                return RedirectToAction(nameof(Edit), new { id });
            }
            var result = await orders.QuoteEditAsync(CustomerId, id, model.ToEdit(), ct);
            if (result.Success) model.Quote = result.Value;
            else AddErrors(result.Errors);
        }
        return await EditViewAsync(order, model, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveEdit([FromRoute] int id, CheckoutViewModel model, CancellationToken ct)
    {
        var order = await orders.DetailAsync(CustomerId, id, ct);
        if (order is null) return NotFound();
        if (order.Status != OrderStatus.Placed) return RedirectToAction(nameof(Detail), new { id });
        if (ModelState.IsValid && model.ExpectedTotal is decimal expected && model.PaymentMethod is { } method)
        {
            var result = await orders.EditAsync(CustomerId, id, model.ToEdit(), method, expected,
                DecodeVersion(model.RowVersion), IsDemo && model.SimulateDecline, ct);
            if (result.NotFound) return NotFound();
            if (result.Conflict)
            {
                Flash("Msg.StaleEdit", "warning");
                return RedirectToAction(nameof(Edit), new { id });
            }
            if (result.Success)
            {
                Flash(result.Value ? "Orders.EditSaved" : "Orders.PaymentPending", result.Value ? "success" : "warning");
                return RedirectToAction(nameof(Detail), new { id });
            }
            AddErrors(result.Errors);
            var updated = await orders.QuoteEditAsync(CustomerId, id, model.ToEdit(), ct);
            if (updated.Success) model.Quote = updated.Value;
        }
        else ModelState.AddModelError("", Text["Orders.Error.Review"]);
        return await EditViewAsync(order, model, ct);
    }

    [HttpGet]
    public async Task<IActionResult> Detail(int id, CancellationToken ct)
    {
        var order = await orders.DetailAsync(CustomerId, id, ct);
        return order is null ? NotFound() : View(order);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> StartPayPal([FromRoute] int id, CancellationToken ct)
    {
        var result = await paypal.BeginAsync(CustomerId, id, ct);
        if (result.NotFound) return NotFound();
        if (result.Success) return Redirect(result.Value!.AbsoluteUri);
        Flash(result.Errors.Values.FirstOrDefault() ?? "PayPal.Unavailable", "warning");
        return RedirectToAction(nameof(Detail), new { id });
    }

    [HttpGet]
    public async Task<IActionResult> PayPalReturn([FromRoute] int id, string? token, CancellationToken ct)
    {
        var order = await orders.DetailAsync(CustomerId, id, ct);
        if (order?.PayPalRemoteOrderId is null || order.PayPalRemoteOrderId != token) return NotFound();
        if (OrderStateService.IsPaymentSettled(order)) return RedirectToAction(nameof(Detail), new { id });
        if (order.Status != OrderStatus.Placed || order.PayPalAttemptId is null) return NotFound();
        return View(order);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CompletePayPal([FromRoute] int id, string token, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest();
        var result = await paypal.CompleteAsync(CustomerId, id, token, ct);
        if (result.NotFound) return NotFound();
        Flash(result.Success ? "Orders.PaymentRetried" : result.Errors.Values.FirstOrDefault() ?? "PayPal.PendingCapture",
            result.Success ? "success" : "warning");
        return RedirectToAction(nameof(Detail), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RetryPayment([FromRoute] int id, Guid requestId, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest();
        var result = await orders.RetryPaymentAsync(CustomerId, id, requestId, ct);
        if (result.NotFound) return NotFound();
        if (result.Success && result.Value) Flash("Orders.PaymentRetried");
        else Flash(result.Errors.Values.FirstOrDefault() ?? "Orders.PaymentPending", "warning");
        return RedirectToAction(nameof(Detail), new { id });
    }

    private async Task<IActionResult> CheckoutViewAsync(int id, CheckoutViewModel model, CancellationToken ct)
    {
        model.Menu = await catalog.GetHubMenuAsync(id, ct);
        model.Demo = IsDemo;
        return model.Menu is null ? NotFound() : View("Checkout", model);
    }

    private async Task<IActionResult> EditViewAsync(Order order, CheckoutViewModel model, CancellationToken ct)
    {
        var menu = await catalog.GetHubMenuAsync(order.HubId, ct);
        if (menu is null) return NotFound();
        var orderableIds = menu.Brands.SelectMany(brand => brand.Items).Select(item => item.ItemId).ToHashSet();
        model.UnavailableLines = order.Lines.Where(line => !orderableIds.Contains(line.ItemId)).ToArray();
        model.EditOrderId = order.OrderId;
        model.Menu = menu;
        model.Demo = IsDemo;
        return View("Checkout", model);
    }
}

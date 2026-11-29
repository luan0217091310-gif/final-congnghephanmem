using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Catalog;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Payments;
using SaigonBite.Core.Pricing;
using SaigonBite.Data.Payments;

namespace SaigonBite.Data.Services;

public sealed record CheckoutItem(int ItemId, int Quantity);
public sealed record CheckoutInput(int HubId, string? Address, DeliveryPin? Pin, string? VoucherCode,
    IReadOnlyList<CheckoutItem> Items, string? Hotel = null, string? Room = null);
public sealed record CheckoutQuote(decimal DistanceKm, PriceBreakdown Price, IReadOnlyList<PaymentMethod> Methods);
public sealed record CustomerOrderRow(int Id, string HubName, DateTime CreatedAtUtc, OrderStatus Status,
    PaymentMethod Method, decimal Total);

public sealed partial class OrderService(SaigonBiteDbContext db, CatalogService catalog, WeatherSettingsService weather,
    PricingEngine pricing, PaymentSelector payments, TimeProvider clock, PayPalCheckoutSettings? sandbox = null)
{
    public async Task<ServiceResult<CheckoutQuote>> QuoteAsync(int customerId, CheckoutInput input,
        CancellationToken ct = default)
    {
        var prepared = await PrepareAsync(customerId, input, ct);
        if (!prepared.Success) return ServiceResult<CheckoutQuote>.Invalid(prepared.Errors);
        return ServiceResult<CheckoutQuote>.Ok(prepared.Value!.Quote);
    }

    public async Task<ServiceResult<int>> PlaceAsync(int customerId, CheckoutInput input, PaymentMethod method,
        decimal expectedTotal, Guid requestId, bool simulateDecline = false, CancellationToken ct = default)
    {
        if (requestId == Guid.Empty) return ServiceResult<int>.Invalid("", "Orders.Error.Request");
        var orderKey = $"place-{customerId}-{requestId:N}";

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var existingId = await db.Orders.Where(order => order.IdempotencyKey == orderKey && order.CustomerId == customerId)
                    .Select(order => (int?)order.OrderId).SingleOrDefaultAsync(ct);
                if (existingId is int found) return ServiceResult<int>.Ok(found);

                var prepared = await PrepareAsync(customerId, input, ct);
                if (!prepared.Success) return ServiceResult<int>.Invalid(prepared.Errors);
                var checkout = prepared.Value!;
                if (checkout.Quote.Price.Total != expectedTotal)
                    return ServiceResult<int>.Invalid("", "Orders.Error.PriceChanged");
                if (!checkout.Quote.Methods.Contains(method))
                    return ServiceResult<int>.Invalid("PaymentMethod", "Orders.Error.PaymentMethod");

                var order = new Order
                {
                    CustomerId = customerId, HubId = input.HubId, VoucherId = checkout.Voucher?.VoucherId,
                    Status = OrderStatus.Placed, PaymentMethod = method, DeliveryAddress = checkout.Address,
                    DeliveryLatitude = input.Pin?.Latitude, DeliveryLongitude = input.Pin?.Longitude,
                    DistanceKm = checkout.Quote.DistanceKm, CreatedAtUtc = checkout.At.UtcDateTime,
                    IdempotencyKey = orderKey, Lines = checkout.Lines,
                    Snapshot = new PriceSnapshot
                    {
                        PlacedAt = checkout.At, ActiveOrders = checkout.Load.ActiveOrders,
                        Capacity = checkout.Load.Capacity, HeavyRain = checkout.HeavyRain,
                        DistanceKm = checkout.Quote.DistanceKm, MenuVersionUtc = checkout.At.UtcDateTime,
                        VoucherCode = checkout.Voucher?.Code, VoucherType = checkout.Voucher?.Type,
                        VoucherValue = checkout.Voucher?.Value, VoucherMaxDiscount = checkout.Voucher?.MaxDiscount,
                        VoucherMinSubtotal = checkout.Voucher?.MinSubtotal
                    }
                };
                ApplyPrice(order, checkout.Quote.Price);
                if (method == PaymentMethod.PayPal && sandbox is not null)
                {
                    var quote = PayPalQuote.Lock(order.Total, sandbox.VndPerUsd);
                    order.PayPalAttemptId = Guid.NewGuid();
                    order.PayPalUsd = quote.Usd;
                    order.PayPalVndPerUsd = quote.VndPerUsd;
                }
                db.Orders.Add(order);
                await db.SaveChangesAsync(ct);
                if (method != PaymentMethod.Cod && order.PayPalAttemptId is null)
                {
                    RecordCharge(order, checkout.Role, (simulateDecline ? "FAIL-" : "charge-") + orderKey);
                    await db.SaveChangesAsync(ct);
                }
                await transaction.CommitAsync(ct);
                return ServiceResult<int>.Ok(order.OrderId);
            }
            catch (Exception ex) when (attempt < 2 && IsDeadlock(ex))
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    public async Task<ServiceResult<bool>> RetryPaymentAsync(int customerId, int orderId, Guid requestId,
        CancellationToken ct = default)
    {
        if (requestId == Guid.Empty) return ServiceResult<bool>.Invalid("", "Orders.Error.Request");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var order = await LockOrder(db, orderId).Where(order => order.CustomerId == customerId)
            .Include(order => order.Payments).SingleOrDefaultAsync(ct);
        if (order is null) return ServiceResult<bool>.Missing();
        var role = await CustomerRoleAsync(customerId, ct);
        if (role is not (UserRole.LocalCustomer or UserRole.ForeignTourist)) return ServiceResult<bool>.Missing();
        if (order.Status != OrderStatus.Placed || order.PaymentMethod == PaymentMethod.Cod)
            return ServiceResult<bool>.Invalid("", "Orders.Error.RetryUnavailable");
        if (OrderStateService.IsPaymentSettled(order)) return ServiceResult<bool>.Ok(true);
        if (order.PayPalAttemptId is not null)
            return ServiceResult<bool>.Invalid("", "PayPal.UseApproval");

        var key = $"retry-{orderId}-{requestId:N}";
        var prior = order.Payments.SingleOrDefault(payment => payment.IdempotencyKey == key);
        if (prior is not null) return ServiceResult<bool>.Ok(prior.Succeeded);
        var net = order.Payments.Where(payment => payment.Succeeded)
            .Sum(payment => payment.Kind == PaymentTxnKind.Refund ? -payment.Amount : payment.Amount);
        if (net != 0 || !payments.Allowed(role.Value, order.Total).Contains(order.PaymentMethod))
            return ServiceResult<bool>.Invalid("", "Orders.Error.RetryUnavailable");

        var succeeded = RecordCharge(order, role.Value, key);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<bool>.Ok(succeeded);
    }

    // Call inside a transaction to serialize payment/price mutations for this order.
    internal static IQueryable<Order> LockOrder(SaigonBiteDbContext db, int orderId) =>
        db.Orders.FromSqlInterpolated($"SELECT * FROM [Orders] WITH (UPDLOCK) WHERE [OrderId] = {orderId}");

    public Task<List<CustomerOrderRow>> ListAsync(int customerId, CancellationToken ct = default) =>
        CustomerOrders(customerId).OrderByDescending(order => order.CreatedAtUtc).ThenByDescending(order => order.OrderId)
            .Select(order => new CustomerOrderRow(order.OrderId, order.Hub.Name, order.CreatedAtUtc, order.Status,
                order.PaymentMethod, order.Total)).ToListAsync(ct);

    public Task<Order?> DetailAsync(int customerId, int orderId, CancellationToken ct = default) =>
        CustomerOrders(customerId).AsNoTracking().Include(order => order.Hub).Include(order => order.Snapshot)
            .Include(order => order.Lines).Include(order => order.Payments).Include(order => order.History)
            .AsSplitQuery().SingleOrDefaultAsync(order => order.OrderId == orderId, ct);

    private IQueryable<Order> CustomerOrders(int customerId) =>
        db.Orders.Where(order => order.CustomerId == customerId && order.Customer.Active &&
            (order.Customer.Role == UserRole.LocalCustomer || order.Customer.Role == UserRole.ForeignTourist));

    private Task<UserRole?> CustomerRoleAsync(int id, CancellationToken ct) =>
        db.Users.Where(user => user.UserId == id && user.Active)
            .Select(user => (UserRole?)user.Role).SingleOrDefaultAsync(ct);

    private async Task<ServiceResult<PreparedCheckout>> PrepareAsync(int customerId, CheckoutInput input,
        CancellationToken ct)
    {
        var role = await CustomerRoleAsync(customerId, ct);
        if (role is not (UserRole.LocalCustomer or UserRole.ForeignTourist))
            return ServiceResult<PreparedCheckout>.Invalid("", "Orders.Error.Customer");

        var address = input.Address?.Trim();
        var hotel = input.Hotel?.Trim();
        var room = input.Room?.Trim();
        if (role == UserRole.ForeignTourist && (!string.IsNullOrEmpty(hotel) || !string.IsNullOrEmpty(room)))
        {
            if (string.IsNullOrWhiteSpace(hotel) || string.IsNullOrWhiteSpace(room))
                return ServiceResult<PreparedCheckout>.Invalid("Hotel", "Orders.Error.Hotel");
            address = $"{hotel}, {room}" + (string.IsNullOrEmpty(address) ? "" : $", {address}");
        }
        if (string.IsNullOrEmpty(address) || address.Length > 300)
            return ServiceResult<PreparedCheckout>.Invalid("Address", "Orders.Error.Address");
        if (input.Pin is not { IsValid: true } pin)
            return ServiceResult<PreparedCheckout>.Invalid("Latitude", "Orders.Error.Pin");
        var hub = await db.Hubs.Where(row => row.HubId == input.HubId && row.Active)
            .Select(row => new { row.Latitude, row.Longitude, row.Capacity,
                ActiveOrders = HubService.ActiveOrders(db).Count(order => order.HubId == row.HubId) })
            .SingleOrDefaultAsync(ct);
        if (hub is null) return ServiceResult<PreparedCheckout>.Invalid("", "Orders.Error.HubUnavailable");
        var resolved = await ResolveLinesAsync(input.HubId, input.Items, ct);
        if (!resolved.Success) return ServiceResult<PreparedCheckout>.Invalid(resolved.Errors);
        var lines = resolved.Value!;
        var voucherCode = VoucherValidator.NormalizeCode(input.VoucherCode);
        var voucher = await FindVoucherAsync(voucherCode, ct);
        if (voucherCode.Length != 0 && voucher is null)
            return ServiceResult<PreparedCheckout>.Invalid("VoucherCode", "Orders.Error.VoucherInvalid");

        var load = new HubLoad(hub.ActiveOrders, hub.Capacity);
        var distance = pin.DistanceFrom(new DeliveryPin(hub.Latitude, hub.Longitude));
        var rain = await weather.IsHeavyRainAsync(ct);
        var at = clock.GetUtcNow();
        var result = Calculate(lines, load, distance, at, rain, voucher is null ? null : VoucherService.ToTerms(voucher));
        if (!result.Success) return ServiceResult<PreparedCheckout>.Invalid(result.Errors);
        var price = result.Value!;
        return ServiceResult<PreparedCheckout>.Ok(new PreparedCheckout(role.Value, address, voucher, load, rain, at, lines,
            new CheckoutQuote(distance, price, payments.Allowed(role.Value, price.Total))));
    }

    private async Task<ServiceResult<List<OrderLine>>> ResolveLinesAsync(int hubId,
        IReadOnlyList<CheckoutItem> choices, CancellationToken ct)
    {
        if (choices.Count is < PricingEngine.MinLines or > PricingEngine.MaxLines ||
            choices.Select(item => item.ItemId).Distinct().Count() != choices.Count)
            return ServiceResult<List<OrderLine>>.Invalid("Items", "Orders.Error.LineCountInvalid");
        var menu = await catalog.GetHubMenuAsync(hubId, ct);
        if (menu is null) return ServiceResult<List<OrderLine>>.Invalid("", "Orders.Error.HubUnavailable");
        var items = menu.Brands.SelectMany(brand => brand.Items.Select(item => (item, brand.BrandName)))
            .ToDictionary(pair => pair.item.ItemId);
        var lines = new List<OrderLine>();
        foreach (var choice in choices)
        {
            if (!items.TryGetValue(choice.ItemId, out var dish))
                return ServiceResult<List<OrderLine>>.Invalid("Items", "Orders.Error.ItemUnavailable");
            lines.Add(new OrderLine
            {
                LineNo = lines.Count + 1, ItemId = choice.ItemId, Quantity = choice.Quantity,
                ItemName = dish.item.Name, ItemNameEn = dish.item.NameEn, BrandName = dish.BrandName,
                CategoryAtSale = dish.item.CategoryName, UnitPrice = dish.item.Price
            });
        }
        return ServiceResult<List<OrderLine>>.Ok(lines);
    }

    private Task<Voucher?> FindVoucherAsync(string normalized, CancellationToken ct) =>
        normalized.Length == 0 ? Task.FromResult<Voucher?>(null) :
            db.Vouchers.AsNoTracking().SingleOrDefaultAsync(row => row.Code == normalized, ct);

    private ServiceResult<PriceBreakdown> Calculate(List<OrderLine> lines, HubLoad load, decimal distance,
        DateTimeOffset at, bool rain, VoucherTerms? voucher)
    {
        var result = pricing.Price(new PricingRequest(lines.Select(line => new PricingLine(line.ItemId, line.UnitPrice, line.Quantity))
            .ToArray(), load, distance, at, rain, voucher));
        if (result.Breakdown is not { } price)
        {
            var errors = new Dictionary<string, string>();
            foreach (var violation in result.Violations)
            {
                var field = violation.Rule switch { "BR9" => "VoucherCode", "BR2" => "Latitude", "BR8" => "", _ => "Items" };
                errors.TryAdd(field, "Orders.Error." + violation.Code);
            }
            return ServiceResult<PriceBreakdown>.Invalid(errors);
        }
        return ServiceResult<PriceBreakdown>.Ok(price);
    }

    private bool RecordCharge(Order order, UserRole role, string key)
    {
        var strategy = payments.Resolve(role, order.PaymentMethod, order.Total);
        var outcome = strategy.Charge(new PaymentRequest(order.OrderId, order.Total, key, role));
        order.Payments.Add(new PaymentTransaction
        {
            Method = order.PaymentMethod, Kind = PaymentTxnKind.Charge, Amount = order.Total,
            Currency = outcome.Currency, ChargedAmount = outcome.ChargedAmount, FxRate = outcome.FxRate,
            Succeeded = outcome.Succeeded, ExternalReference = outcome.ExternalReference, IdempotencyKey = key,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        });
        return outcome.Succeeded;
    }

    private static void ApplyPrice(Order order, PriceBreakdown price)
    {
        order.Subtotal = price.Subtotal;
        order.QuietKitchen = price.QuietKitchen;
        order.VoucherDiscount = price.Voucher;
        order.FoodTotal = price.FoodTotal;
        order.DeliveryFee = price.DeliveryFee;
        order.RushSurcharge = price.RushSurcharge;
        order.RainSurcharge = price.RainSurcharge;
        order.RawTotal = price.RawTotal;
        order.Total = price.Total;
    }

    private static bool IsDeadlock(Exception exception) =>
        exception is SqlException { Number: 1205 } || exception.InnerException is SqlException { Number: 1205 };

    private sealed record PreparedCheckout(UserRole Role, string Address, Voucher? Voucher, HubLoad Load,
        bool HeavyRain, DateTimeOffset At, List<OrderLine> Lines, CheckoutQuote Quote);
}

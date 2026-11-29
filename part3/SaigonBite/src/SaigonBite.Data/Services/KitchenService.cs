using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Orders;

namespace SaigonBite.Data.Services;

public sealed record KitchenLine(string ItemName, string BrandName, int Quantity, string? ItemNameEn = null);
public sealed record KitchenOrder(int Id, OrderStatus Status, bool CanConfirm, DateTime CreatedAtUtc,
    IReadOnlyList<KitchenLine> Lines);
public sealed record KitchenQueue(string HubName, IReadOnlyList<KitchenOrder> Orders);

public sealed class KitchenService(SaigonBiteDbContext db, OrderStateService state)
{
    public async Task<KitchenQueue?> GetQueueAsync(Actor actor, CancellationToken ct = default)
    {
        if (actor.Role != UserRole.KitchenStaff || actor.HubId is not int hubId) return null;

        var hubName = await db.Hubs.Where(hub => hub.HubId == hubId).Select(hub => hub.Name).SingleOrDefaultAsync(ct);
        if (hubName is null) return null;
        var orders = await db.Orders.AsNoTracking()
            .Where(order => order.HubId == hubId && (order.Status == OrderStatus.Placed ||
                order.Status == OrderStatus.Confirmed || order.Status == OrderStatus.Preparing))
            .Include(order => order.Lines).Include(order => order.Payments).AsSplitQuery()
            .OrderBy(order => order.CreatedAtUtc).ThenBy(order => order.OrderId).ToListAsync(ct);
        return new KitchenQueue(hubName, orders.Select(order => new KitchenOrder(
            order.OrderId, order.Status, OrderStateService.IsPaymentSettled(order), order.CreatedAtUtc,
            order.Lines.OrderBy(line => line.LineNo)
                .Select(line => new KitchenLine(line.ItemName, line.BrandName, line.Quantity, line.ItemNameEn)).ToArray())).ToArray());
    }

    public async Task<TransitionOutcome> AdvanceAsync(int orderId, OrderStatus target, Actor actor,
        CancellationToken ct = default)
    {
        if (actor.Role != UserRole.KitchenStaff || actor.HubId is not int hubId ||
            target is not (OrderStatus.Confirmed or OrderStatus.Preparing or OrderStatus.Ready))
            return TransitionOutcome.Refused(TransitionDecision.Deny("NFR4", "Forbidden", "Invalid kitchen action."));
        if (!await db.Orders.AnyAsync(order => order.OrderId == orderId && order.HubId == hubId, ct))
            return TransitionOutcome.Missing();

        return await state.TransitionAsync(orderId, target, actor, ct: ct);
    }
}

using SaigonBite.Core.Entities;
using SaigonBite.Core.Pricing;

namespace SaigonBite.Web.Models;

public sealed record OrderPriceViewModel(decimal Subtotal, decimal QuietKitchen, decimal Voucher, decimal Food,
    decimal Delivery, decimal Rush, decimal Rain, decimal Raw, decimal Total)
{
    public OrderPriceViewModel(PriceBreakdown price) : this(price.Subtotal, price.QuietKitchen, price.Voucher,
        price.FoodTotal, price.DeliveryFee, price.RushSurcharge, price.RainSurcharge, price.RawTotal, price.Total) { }

    public OrderPriceViewModel(Order order) : this(order.Subtotal, order.QuietKitchen, order.VoucherDiscount,
        order.FoodTotal, order.DeliveryFee, order.RushSurcharge, order.RainSurcharge, order.RawTotal, order.Total) { }
}

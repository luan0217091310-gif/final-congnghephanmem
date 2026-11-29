using Microsoft.AspNetCore.Mvc.ModelBinding;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Pricing;
using SaigonBite.Data.Services;

namespace SaigonBite.Web.Models;

public sealed class CheckoutViewModel
{
    public string? Address { get; set; }
    public string? Hotel { get; set; }
    public string? Room { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? VoucherCode { get; set; }
    public PaymentMethod? PaymentMethod { get; set; }
    public Dictionary<int, int?> Items { get; set; } = [];
    public decimal? ExpectedTotal { get; set; }
    public Guid RequestId { get; set; }
    public string? RowVersion { get; set; }
    public bool SimulateDecline { get; set; }
    [BindNever] public HubMenu? Menu { get; set; }
    [BindNever] public CheckoutQuote? Quote { get; set; }
    [BindNever] public bool Demo { get; set; }
    [BindNever] public int? EditOrderId { get; set; }
    [BindNever] public IReadOnlyList<OrderLine> UnavailableLines { get; set; } = [];

    public CheckoutInput ToInput(int hubId) => new(hubId, Address,
        Latitude is double latitude && Longitude is double longitude ? new DeliveryPin(latitude, longitude) : null,
        VoucherCode, SelectedItems(), Hotel, Room);

    public OrderEditInput ToEdit() => new(SelectedItems(), VoucherCode);

    private CheckoutItem[] SelectedItems() => Items.Where(item => item.Value is not (null or 0))
        .Select(item => new CheckoutItem(item.Key, item.Value!.Value)).ToArray();
}

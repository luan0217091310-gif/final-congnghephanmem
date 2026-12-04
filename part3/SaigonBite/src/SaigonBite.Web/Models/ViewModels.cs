using Microsoft.AspNetCore.Mvc.Rendering;
using SaigonBite.Core.Domain;
using SaigonBite.Data.Services;

namespace SaigonBite.Web.Models;

/// <summary>Form for brand and category (a name plus the concurrency token).</summary>
public class NameFormViewModel
{
    public int Id { get; set; }
    public string? Name { get; set; }
    /// <summary>Base64 RowVersion read when the form was opened (optimistic concurrency).</summary>
    public string? RowVersion { get; set; }
}

public class MenuItemFormViewModel
{
    public string? NameEn { get; set; }
    public string? Description { get; set; }
    public string? DescriptionEn { get; set; }
    public string? PhotoPath { get; set; }
    public IReadOnlyList<SelectListItem> Photos { get; set; } = [];
    public int Id { get; set; }
    public string? Name { get; set; }
    public int BrandId { get; set; }
    public int CategoryId { get; set; }
    /// <summary>Bound as text so "abc" gives a translated message instead of a model-binding error in the browser's language.</summary>
    public string? Price { get; set; }
    public bool Available { get; set; } = true;
    public string? RowVersion { get; set; }
    public List<SelectListItem> Brands { get; set; } = new();
    public List<SelectListItem> Categories { get; set; } = new();
}

/// <summary>What the shared pager (Views/Shared/_Pager) needs: the page window, the action to link to and the filters to keep in each link.</summary>
public class PagerViewModel
{
    public SaigonBite.Core.Catalog.PageWindow Window { get; set; } = SaigonBite.Core.Catalog.PageWindow.For(0, 1, 10);
    public string Action { get; set; } = "Index";
    public IDictionary<string, string?> Route { get; set; } = new Dictionary<string, string?>();
}

public class MenuItemListViewModel
{
    public IReadOnlyList<MenuItemRow> Items { get; set; } = Array.Empty<MenuItemRow>();
    public PagerViewModel? Pager { get; set; }
    public List<SelectListItem> Brands { get; set; } = new();
    public List<SelectListItem> Categories { get; set; } = new();
    public int? BrandId { get; set; }
    public int? CategoryId { get; set; }
    public string? Search { get; set; }
}

public class VoucherFormViewModel
{
    public int Id { get; set; }
    public string? Code { get; set; }
    public VoucherType Type { get; set; } = VoucherType.Fixed;
    // numbers and dates are bound as text so a mistake gives a translated message, not a model-binding error
    public string? Value { get; set; }
    public string? MaxDiscount { get; set; }
    public string? MinSubtotal { get; set; } = "0";
    /// <summary>yyyy-MM-ddTHH:mm in Vietnam time (the value format of an HTML datetime-local input).</summary>
    public string? ValidFrom { get; set; }
    public string? ValidTo { get; set; }
    public string? RowVersion { get; set; }
}

public class VoucherListViewModel
{
    public IReadOnlyList<VoucherRow> Vouchers { get; set; } = Array.Empty<VoucherRow>();
}

public sealed record UtilizationViewModel(string From, string To, HubUtilizationReport? Report = null);

public sealed record DeliveryReportViewModel(string From, string To, int Target, DeliveryPerformanceReport? Report = null);

public class RevenueViewModel
{
    /// <summary>yyyy-MM-dd in Vietnam time (the value format of an HTML date input).</summary>
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public RevenueReport? Report { get; set; }
}

public class DeliveryBoardViewModel
{
    public bool IsAdmin { get; set; }
    public int CurrentUserId { get; set; }
    public IReadOnlyList<DeliveryRow> Rows { get; set; } = Array.Empty<DeliveryRow>();
    public IReadOnlyList<DeliveryHistoryRow> History { get; set; } = Array.Empty<DeliveryHistoryRow>();
    public IReadOnlyList<ShipperRow> Shippers { get; set; } = Array.Empty<ShipperRow>();
}

public class LoginViewModel
{
    public SaigonBite.Data.Services.AccountSignIn? AccountType { get; set; }
    [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever] public bool Demo { get; set; }
    // no [Required] attributes: DataAnnotation messages are English-only; the controller adds translated messages instead (NFR3)
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string? ReturnUrl { get; set; }
}

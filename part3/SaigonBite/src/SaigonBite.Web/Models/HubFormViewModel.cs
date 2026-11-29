using Microsoft.AspNetCore.Mvc.ModelBinding;
using SaigonBite.Data.Services;

namespace SaigonBite.Web.Models;

public sealed class HubFormViewModel
{
    [BindNever] public int Id { get; set; }
    [BindNever] public int ActiveOrders { get; set; }
    [BindNever] public int? CurrentCapacity { get; set; }
    [BindNever] public IReadOnlyList<HubBrandOption> BrandOptions { get; set; } = [];
    public string? Name { get; set; }
    public string? Address { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public int? Capacity { get; set; }
    public int[] BrandIds { get; set; } = [];
    public string? RowVersion { get; set; }

    public HubInput ToInput() => new(Name, Address, Latitude, Longitude, Capacity, BrandIds);
}

using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Pricing;

namespace SaigonBite.Data.Services;

public sealed record HubDetails(int HubId, string Name, string Address, double Latitude, double Longitude,
    int Capacity, bool Active, byte[] RowVersion, int ActiveOrders, IReadOnlyList<HubBrandOption> Brands)
{
    public HubLoad Load => new(ActiveOrders, Capacity);
}

public sealed record HubBrandOption(int Id, string Name, bool Active);
public sealed record HubInput(string? Name, string? Address, double? Latitude, double? Longitude,
    int? Capacity, IReadOnlyList<int> BrandIds);

/// <summary>UC3: admin-managed hubs, operating brands and current capacity (FR5, FR6, BR8).</summary>
public sealed class HubService(SaigonBiteDbContext db)
{
    internal static IQueryable<Order> ActiveOrders(SaigonBiteDbContext database) =>
        database.Orders.Where(o => o.Status == OrderStatus.Confirmed || o.Status == OrderStatus.Preparing);

    private IQueryable<HubDetails> Hubs(int? id = null)
    {
        var activeOrders = ActiveOrders(db);
        var query = db.Hubs.AsNoTracking();
        if (id is int hubId) query = query.Where(h => h.HubId == hubId);
        return query.OrderBy(h => h.Name).ThenBy(h => h.HubId)
            .Select(h => new HubDetails(h.HubId, h.Name, h.Address, h.Latitude, h.Longitude, h.Capacity,
                h.Active, h.RowVersion, activeOrders.Count(o => o.HubId == h.HubId),
                h.HubBrands.OrderBy(b => b.Brand.Name)
                    .Select(b => new HubBrandOption(b.BrandId, b.Brand.Name, b.Brand.Active)).ToList()));
    }

    public Task<List<HubDetails>> ListAsync(CancellationToken ct = default) => Hubs().ToListAsync(ct);

    public Task<HubDetails?> FindAsync(int id, CancellationToken ct = default) =>
        Hubs(id).SingleOrDefaultAsync(ct);

    public Task<List<HubBrandOption>> BrandOptionsAsync(int? hubId, CancellationToken ct = default) =>
        db.Brands.AsNoTracking().Where(b => b.Active || b.HubBrands.Any(hb => hb.HubId == hubId))
            .OrderBy(b => b.Name).Select(b => new HubBrandOption(b.BrandId, b.Name, b.Active)).ToListAsync(ct);

    public Task<ServiceResult<int>> CreateAsync(HubInput input, CancellationToken ct = default) =>
        SaveAsync(null, input, [], ct);

    public Task<ServiceResult<int>> UpdateAsync(int id, HubInput input, byte[] rowVersion, CancellationToken ct = default) =>
        SaveAsync(id, input, rowVersion, ct);

    private async Task<ServiceResult<int>> SaveAsync(int? id, HubInput input, byte[] rowVersion, CancellationToken ct)
    {
        var hub = id is null
            ? new Hub()
            : await db.Hubs.Include(h => h.HubBrands).SingleOrDefaultAsync(h => h.HubId == id, ct);
        if (hub is null) return ServiceResult<int>.Missing();
        if (id is not null && !hub.RowVersion.SequenceEqual(rowVersion))
            return ServiceResult<int>.Stale();

        var name = input.Name?.Trim() ?? "";
        var address = input.Address?.Trim() ?? "";
        var errors = new Dictionary<string, string>();
        if (name.Length == 0) errors["Name"] = "Error.NameRequired";
        else if (name.Length > 120) errors["Name"] = "Hubs.Error.NameLength";
        if (address.Length is 0 or > 255) errors["Address"] = "Hubs.Error.Address";
        if (input.Latitude is not double lat || !double.IsFinite(lat) || lat is < -90 or > 90)
            errors["Latitude"] = "Hubs.Error.Latitude";
        if (input.Longitude is not double lon || !double.IsFinite(lon) || lon is < -180 or > 180)
            errors["Longitude"] = "Hubs.Error.Longitude";
        if (input.Capacity is not > 0) errors["Capacity"] = "Hubs.Error.Capacity";

        var selected = input.BrandIds.ToHashSet();
        var existing = hub.HubBrands.Select(b => b.BrandId).ToHashSet();
        var newIds = selected.Except(existing).ToArray();
        if (newIds.Length != 0 && await db.Brands.CountAsync(b => b.Active && newIds.Contains(b.BrandId), ct) != newIds.Length)
            errors["BrandIds"] = "Hubs.Error.Brands";
        if (errors.Count != 0) return ServiceResult<int>.Invalid(errors);

        hub.Name = name;
        hub.Address = address;
        hub.Latitude = input.Latitude!.Value;
        hub.Longitude = input.Longitude!.Value;
        hub.Capacity = input.Capacity!.Value;
        hub.HubBrands.RemoveAll(b => !selected.Contains(b.BrandId));
        hub.HubBrands.AddRange(newIds.Select(brandId => new HubBrand { BrandId = brandId }));

        if (id is null)
            db.Hubs.Add(hub);
        else
        {
            // A brand-only update must advance the same token as a capacity or location update.
            db.Entry(hub).Property(h => h.Name).IsModified = true;
            db.Entry(hub).Property(h => h.RowVersion).OriginalValue = rowVersion;
        }

        return await CommitAsync(hub, ct);
    }

    public async Task<ServiceResult<int>> SetActiveAsync(int id, bool active, byte[] rowVersion, CancellationToken ct = default)
    {
        var hub = await db.Hubs.FindAsync([id], ct);
        if (hub is null) return ServiceResult<int>.Missing();
        if (!hub.RowVersion.SequenceEqual(rowVersion)) return ServiceResult<int>.Stale();
        hub.Active = active;
        db.Entry(hub).Property(h => h.RowVersion).OriginalValue = rowVersion;
        return await CommitAsync(hub, ct);
    }

    private async Task<ServiceResult<int>> CommitAsync(Hub hub, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return ServiceResult<int>.Ok(hub.HubId);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return ServiceResult<int>.Stale();
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            return ServiceResult<int>.Stale();
        }
    }
}

using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Entities;

namespace SaigonBite.Data.Services;

public sealed class WeatherSettingsService(SaigonBiteDbContext db)
{
    public const string HeavyRainKey = "HeavyRain";

    public async Task<bool> IsHeavyRainAsync(CancellationToken ct = default)
    {
        var value = await Setting.Select(setting => setting.Value).SingleOrDefaultAsync(ct);
        return bool.TryParse(value, out var active) && active;
    }

    public async Task SetHeavyRainAsync(bool active, CancellationToken ct = default)
    {
        var value = active ? "true" : "false";
        if (await WriteAsync(value, ct) != 0) return;

        var setting = new SystemSetting { Key = HeavyRainKey, Value = value };
        db.Settings.Add(setting);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            // Another request created the setting on an unseeded database.
            db.Entry(setting).State = EntityState.Detached;
            await WriteAsync(value, ct);
        }
    }

    private IQueryable<SystemSetting> Setting => db.Settings.Where(setting => setting.Key == HeavyRainKey);

    private Task<int> WriteAsync(string value, CancellationToken ct) =>
        Setting.ExecuteUpdateAsync(update => update.SetProperty(setting => setting.Value, value), ct);
}

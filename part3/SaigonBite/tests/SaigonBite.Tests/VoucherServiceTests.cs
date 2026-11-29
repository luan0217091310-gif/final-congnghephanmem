using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Catalog;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Pricing;
using SaigonBite.Data;
using SaigonBite.Data.Services;
using static SaigonBite.Tests.Fx;

namespace SaigonBite.Tests;

/// <summary>UC4 against a real SQL Server database (LocalDB): unique code index, row-version token and the CK_Voucher_* constraints.</summary>
[Collection(DatabaseCollection.Name)]
public class VoucherServiceTests
{
    private readonly LocalDbFixture _fx;
    public VoucherServiceTests(LocalDbFixture fx) => _fx = fx;

    private static string Code() => "V" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private (VoucherService svc, SaigonBiteDbContext db) New(TimeProvider? clock = null)
    {
        var db = _fx.CreateContext();
        return (new VoucherService(db, clock), db);
    }

    private static VoucherInput Fixed(string code, decimal value = 20_000, decimal min = 100_000) =>
        new(code, VoucherType.Fixed, value, null, min, At(0, 0).AddDays(-1), At(0, 0).AddDays(30));

    private static VoucherInput Percent(string code, decimal pct = 10, decimal? cap = 30_000, decimal min = 100_000) =>
        new(code, VoucherType.Percent, pct, cap, min, At(0, 0).AddDays(-1), At(0, 0).AddDays(30));

    [Fact(DisplayName = "T-107 FR9 a voucher is saved trimmed and in capitals; a fixed voucher keeps no cap; the same code in any letter case is refused")]
    public async Task Create_NormalizesAndRejectsDuplicates()
    {
        var (svc, db) = New(); await using var _ = db;
        var code = Code();

        var first = await svc.CreateAsync(Fixed("  " + code.ToLowerInvariant() + " ") with { MaxDiscount = 99_999 });
        Assert.True(first.Success);
        Assert.Equal(code, first.Value!.Code);
        Assert.Null(first.Value.MaxDiscount);                 // a cap typed on a fixed voucher is not stored
        Assert.True(first.Value.Active);

        var second = await svc.CreateAsync(Fixed(code));
        Assert.False(second.Success);
        Assert.Equal("Error.CodeDuplicate", second.Errors["Code"]);

        Assert.Contains(await svc.GetVouchersAsync(), v => v.Code == code);
    }

    [Fact(DisplayName = "T-107 FR9 an invalid voucher is refused and nothing is saved")]
    public async Task Create_Invalid_SavesNothing()
    {
        var (svc, db) = New(); await using var _ = db;
        var before = await db.Vouchers.CountAsync();

        var result = await svc.CreateAsync(Percent(Code(), pct: 150, cap: null));
        Assert.False(result.Success);
        Assert.Equal("Error.PercentRange", result.Errors["Value"]);
        Assert.Equal("Error.CapRequired", result.Errors["MaxDiscount"]);
        Assert.Equal(before, await db.Vouchers.CountAsync());
    }

    [Fact(DisplayName = "T-108 FR9 NFR5 two admins editing one voucher: the second save is refused as stale and the first change is kept")]
    public async Task Update_StaleEdit()
    {
        var (svc, db) = New(); await using var _ = db;
        var created = (await svc.CreateAsync(Fixed(Code()))).Value!;
        var openedVersion = created.RowVersion.ToArray();

        var (svcA, dbA) = New(); await using var __ = dbA;
        var a = await svcA.UpdateAsync(created.VoucherId, Fixed(created.Code, value: 25_000), openedVersion);
        Assert.True(a.Success);

        var (svcB, dbB) = New(); await using var ___ = dbB;
        var b = await svcB.UpdateAsync(created.VoucherId, Fixed(created.Code, value: 30_000), openedVersion);
        Assert.False(b.Success);
        Assert.True(b.Conflict);

        Assert.Equal(25_000, (await svc.FindAsync(created.VoucherId))!.Value);
    }

    [Fact(DisplayName = "T-108 FR9 editing keeps its own code, refuses another voucher's code, and an unknown id is reported not found")]
    public async Task Update_CodeRules()
    {
        var (svc, db) = New(); await using var _ = db;
        var one = (await svc.CreateAsync(Fixed(Code()))).Value!;
        var two = (await svc.CreateAsync(Fixed(Code()))).Value!;

        var same = await svc.UpdateAsync(one.VoucherId, Fixed(one.Code, value: 22_000), one.RowVersion.ToArray());
        Assert.True(same.Success);                            // saving under its own code is not a duplicate

        var (svc2, db2) = New(); await using var __ = db2;
        var clash = await svc2.UpdateAsync(two.VoucherId, Fixed(one.Code), two.RowVersion.ToArray());
        Assert.False(clash.Success);
        Assert.Equal("Error.CodeDuplicate", clash.Errors["Code"]);

        var (svc3, db3) = New(); await using var ___ = db3;
        Assert.True((await svc3.UpdateAsync(-5, Fixed(Code()), Array.Empty<byte>())).NotFound);
    }

    [Fact(DisplayName = "T-108 FR9 changing a voucher from percentage to fixed drops its cap")]
    public async Task Update_TypeChange_DropsCap()
    {
        var (svc, db) = New(); await using var _ = db;
        var created = (await svc.CreateAsync(Percent(Code()))).Value!;
        Assert.Equal(30_000, created.MaxDiscount);

        var (svc2, db2) = New(); await using var __ = db2;
        var updated = await svc2.UpdateAsync(created.VoucherId, Fixed(created.Code), created.RowVersion.ToArray());
        Assert.True(updated.Success);
        Assert.Null(updated.Value!.MaxDiscount);
    }

    [Fact(DisplayName = "T-109 FR9 FR34 deactivating keeps the row, hides it from the active list, and it can be switched back on")]
    public async Task SoftDelete_KeepsRow()
    {
        var (svc, db) = New(); await using var _ = db;
        var created = (await svc.CreateAsync(Fixed(Code()))).Value!;

        Assert.True((await svc.SetActiveAsync(created.VoucherId, false)).Success);
        Assert.True(await db.Vouchers.AnyAsync(v => v.VoucherId == created.VoucherId));       // the row is still there
        Assert.DoesNotContain(await svc.GetVouchersAsync(includeInactive: false), v => v.VoucherId == created.VoucherId);
        Assert.Equal(VoucherStatus.Inactive, (await svc.GetVouchersAsync()).Single(v => v.VoucherId == created.VoucherId).Status);

        Assert.True((await svc.SetActiveAsync(created.VoucherId, true)).Success);
        Assert.Contains(await svc.GetVouchersAsync(includeInactive: false), v => v.VoucherId == created.VoucherId);

        Assert.True((await svc.SetActiveAsync(-1, true)).NotFound);
    }

    [Fact(DisplayName = "T-109 FR9 the list status follows the clock: Scheduled, Running, Expired")]
    public async Task List_StatusFromClock()
    {
        var clock = new FixedClock(At(12, 0));
        var (svc, db) = New(clock); await using var _ = db;
        var running = (await svc.CreateAsync(new(Code(), VoucherType.Fixed, 10_000, null, 0, At(10, 0), At(18, 0)))).Value!;
        var scheduled = (await svc.CreateAsync(new(Code(), VoucherType.Fixed, 10_000, null, 0, At(13, 0), At(18, 0)))).Value!;
        var expired = (await svc.CreateAsync(new(Code(), VoucherType.Fixed, 10_000, null, 0, At(8, 0), At(11, 59)))).Value!;

        var rows = await svc.GetVouchersAsync();
        Assert.Equal(VoucherStatus.Running, rows.Single(v => v.VoucherId == running.VoucherId).Status);
        Assert.Equal(VoucherStatus.Scheduled, rows.Single(v => v.VoucherId == scheduled.VoucherId).Status);
        Assert.Equal(VoucherStatus.Expired, rows.Single(v => v.VoucherId == expired.VoucherId).Status);
    }

    // ------------------------------------------------------------------ checkout lookup (FR10)
    [Fact(DisplayName = "T-151 FR10 BR9 an unknown or blank code is reported as NotFound, not as an error")]
    public async Task Check_UnknownCode()
    {
        var (svc, db) = New(); await using var _ = db;
        var unknown = await svc.CheckForOrderAsync("NO-SUCH-" + Code(), 200_000, At(12, 0));
        Assert.Equal(VoucherCheck.NotFound, unknown.Check);
        Assert.Null(unknown.Terms);
        Assert.False(unknown.IsUsable);

        Assert.Equal(VoucherCheck.NotFound, (await svc.CheckForOrderAsync("   ", 200_000, At(12, 0))).Check);
        Assert.Equal(VoucherCheck.NotFound, (await svc.CheckForOrderAsync(null, 200_000, At(12, 0))).Check);
    }

    [Fact(DisplayName = "T-151 FR10 BR9 the code is found in any letter case, and refusals carry the reason")]
    public async Task Check_FindsCodeAndExplainsRefusal()
    {
        var (svc, db) = New(); await using var _ = db;
        var code = Code();
        await svc.CreateAsync(new(code, VoucherType.Fixed, 20_000, null, 100_000, At(10, 0), At(18, 0)));

        var ok = await svc.CheckForOrderAsync(" " + code.ToLowerInvariant() + " ", 100_000, At(12, 0));
        Assert.True(ok.IsUsable);
        Assert.Equal(code, ok.Terms!.Code);

        Assert.Equal(VoucherCheck.BelowMinimum, (await svc.CheckForOrderAsync(code, 99_999, At(12, 0))).Check);
        Assert.Equal(VoucherCheck.NotYetValid, (await svc.CheckForOrderAsync(code, 200_000, At(9, 59))).Check);
        Assert.Equal(VoucherCheck.Expired, (await svc.CheckForOrderAsync(code, 200_000, At(18, 1))).Check);

        var id = (await db.Vouchers.AsNoTracking().SingleAsync(v => v.Code == code)).VoucherId;
        await svc.SetActiveAsync(id, false);
        Assert.Equal(VoucherCheck.Inactive, (await svc.CheckForOrderAsync(code, 200_000, At(12, 0))).Check);
    }

    [Fact(DisplayName = "T-154 FR10 FR19 BR9 BR10 the terms read from the database price correctly in the engine (10 % of S-Q, capped)")]
    public async Task Check_TermsFeedThePricingEngine()
    {
        var (svc, db) = New(); await using var _ = db;
        var code = Code();
        await svc.CreateAsync(Percent(code, pct: 10, cap: 30_000, min: 100_000));

        // same worked example as T-66: S = 200,000, load 20 % so Q = 20,000, V = 10 % of 180,000 = 18,000
        var lookup = await svc.CheckForOrderAsync(code, 200_000, At(15, 0));
        Assert.True(lookup.IsUsable);
        var outcome = new PricingEngine().Price(Req(price: 200_000, active: 2, capacity: 10, voucher: lookup.Terms));
        var b = Accepted(outcome);
        Assert.Equal(18_000, b.Voucher);
        Assert.Equal(162_000, b.FoodTotal);
    }

    // ------------------------------------------------------------------ database refuses nonsense on its own
    [Theory(DisplayName = "T-155 NFR5 BR9 the database itself refuses a voucher that breaks a CK_Voucher_* rule")]
    [InlineData("value zero")]
    [InlineData("percent over 100")]
    [InlineData("negative minimum")]
    [InlineData("end before start")]
    public async Task Database_RefusesBadVoucher(string which)
    {
        await using var db = _fx.CreateContext();
        var v = new Voucher { Code = Code(), Type = VoucherType.Fixed, Value = 20_000, MinSubtotal = 0, ValidFrom = At(10, 0), ValidTo = At(18, 0) };
        switch (which)
        {
            case "value zero": v.Value = 0; break;
            case "percent over 100": v.Type = VoucherType.Percent; v.Value = 101; v.MaxDiscount = 10_000; break;
            case "negative minimum": v.MinSubtotal = -1; break;
            case "end before start": v.ValidTo = At(9, 0); break;
        }
        db.Vouchers.Add(v);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private sealed class FixedClock : TimeProvider
    {
        private readonly DateTimeOffset _now;
        public FixedClock(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
    }
}

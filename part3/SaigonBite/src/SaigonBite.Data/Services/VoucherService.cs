using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Catalog;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Pricing;

namespace SaigonBite.Data.Services;

public sealed record VoucherRow(int VoucherId, string Code, VoucherType Type, decimal Value, decimal? MaxDiscount, decimal MinSubtotal,
    DateTimeOffset ValidFrom, DateTimeOffset ValidTo, bool Active, VoucherStatus Status, byte[] RowVersion);

/// <summary>What the checkout gets back: either the frozen terms to hand to PricingEngine, or the reason the code cannot be used.</summary>
public sealed record VoucherLookup(VoucherCheck Check, VoucherTerms? Terms)
{
    public bool IsUsable => Check == VoucherCheck.Ok && Terms is not null;
}

/// <summary>
/// UC4 Manage Vouchers (owner 524H0050): FR9 create / view / edit / deactivate, FR10 check a code at checkout. BR9, BR17.
/// "Delete" is a soft delete (Active = false): an order keeps the voucher terms it was priced with (PriceSnapshot, A-07), so editing
/// or deactivating a voucher never changes an existing order or a report.
/// </summary>
public sealed class VoucherService
{
    private readonly SaigonBiteDbContext _db;
    private readonly TimeProvider _clock;

    public VoucherService(SaigonBiteDbContext db, TimeProvider? clock = null)
    {
        _db = db;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<List<VoucherRow>> GetVouchersAsync(bool includeInactive = true, CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow();
        var vouchers = await _db.Vouchers.AsNoTracking()
            .Where(v => includeInactive || v.Active)
            .OrderByDescending(v => v.Active).ThenBy(v => v.Code)
            .ToListAsync(ct);
        return vouchers.Select(v => ToRow(v, now)).ToList();
    }

    public Task<Voucher?> FindAsync(int id, CancellationToken ct = default) =>
        _db.Vouchers.AsNoTracking().FirstOrDefaultAsync(v => v.VoucherId == id, ct);

    public async Task<ServiceResult<Voucher>> CreateAsync(VoucherInput input, CancellationToken ct = default)
    {
        var errors = VoucherValidator.Validate(input);
        if (errors.Count > 0) return ServiceResult<Voucher>.Invalid(errors);

        var code = VoucherValidator.NormalizeCode(input.Code);
        if (await _db.Vouchers.AnyAsync(v => v.Code == code, ct)) return ServiceResult<Voucher>.Invalid("Code", "Error.CodeDuplicate");

        var voucher = new Voucher { Active = true };
        Apply(voucher, input, code);
        _db.Vouchers.Add(voucher);
        try
        {
            await _db.SaveChangesAsync(ct);
            return ServiceResult<Voucher>.Ok(voucher);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            _db.ChangeTracker.Clear();      // another admin created the same code between our check and our save; the unique index decided
            return ServiceResult<Voucher>.Invalid("Code", "Error.CodeDuplicate");
        }
    }

    public async Task<ServiceResult<Voucher>> UpdateAsync(int id, VoucherInput input, byte[] rowVersion, CancellationToken ct = default)
    {
        var errors = VoucherValidator.Validate(input);
        if (errors.Count > 0) return ServiceResult<Voucher>.Invalid(errors);

        var voucher = await _db.Vouchers.FirstOrDefaultAsync(v => v.VoucherId == id, ct);
        if (voucher is null) return ServiceResult<Voucher>.Missing();

        var code = VoucherValidator.NormalizeCode(input.Code);
        if (await _db.Vouchers.AnyAsync(v => v.Code == code && v.VoucherId != id, ct)) return ServiceResult<Voucher>.Invalid("Code", "Error.CodeDuplicate");

        Apply(voucher, input, code);
        _db.Entry(voucher).Property(v => v.RowVersion).OriginalValue = rowVersion;
        try
        {
            await _db.SaveChangesAsync(ct);
            return ServiceResult<Voucher>.Ok(voucher);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ServiceResult<Voucher>.Stale();
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            _db.ChangeTracker.Clear();
            return ServiceResult<Voucher>.Invalid("Code", "Error.CodeDuplicate");
        }
    }

    public async Task<ServiceResult<Voucher>> SetActiveAsync(int id, bool active, CancellationToken ct = default)
    {
        var voucher = await _db.Vouchers.FirstOrDefaultAsync(v => v.VoucherId == id, ct);
        if (voucher is null) return ServiceResult<Voucher>.Missing();
        voucher.Active = active;
        await _db.SaveChangesAsync(ct);
        return ServiceResult<Voucher>.Ok(voucher);
    }

    /// <summary>
    /// FR10 / BR9 at checkout: find the code (any letter case) and test it against the subtotal S and the placement time.
    /// The caller passes the terms to PricingEngine, which computes the discount; nothing here knows how a discount is calculated.
    /// A code that does not exist comes back as Check = NotFound with no terms, never as an exception.
    /// </summary>
    public async Task<VoucherLookup> CheckForOrderAsync(string? code, decimal subtotal, DateTimeOffset placedAt, CancellationToken ct = default)
    {
        var normalized = VoucherValidator.NormalizeCode(code);
        var voucher = normalized.Length == 0
            ? null
            : await _db.Vouchers.AsNoTracking().FirstOrDefaultAsync(v => v.Code == normalized, ct);
        if (voucher is null) return new VoucherLookup(VoucherCheck.NotFound, null);

        var terms = ToTerms(voucher);
        return new VoucherLookup(VoucherRules.Check(terms, subtotal, placedAt), terms);
    }

    public static VoucherTerms ToTerms(Voucher v) =>
        new(v.Code, v.Type, v.Value, v.MaxDiscount, v.MinSubtotal, v.ValidFrom, v.ValidTo, v.Active);

    private static void Apply(Voucher voucher, VoucherInput input, string code)
    {
        voucher.Code = code;
        voucher.Type = input.Type;
        voucher.Value = input.Value;
        // a fixed-amount voucher has no cap; storing one would only confuse the next person who reads the row
        voucher.MaxDiscount = input.Type == VoucherType.Percent ? input.MaxDiscount : null;
        voucher.MinSubtotal = input.MinSubtotal;
        voucher.ValidFrom = input.ValidFrom;
        voucher.ValidTo = input.ValidTo;
    }

    private static VoucherRow ToRow(Voucher v, DateTimeOffset now) =>
        new(v.VoucherId, v.Code, v.Type, v.Value, v.MaxDiscount, v.MinSubtotal, v.ValidFrom, v.ValidTo, v.Active,
            VoucherRules.StatusAt(v.Active, v.ValidFrom, v.ValidTo, now), v.RowVersion);
}

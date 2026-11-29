namespace SaigonBite.Core.Domain;

/// <summary>Order lifecycle states (Specification section 2.C, BR15). Delivered, Cancelled and Failed are terminal.</summary>
public enum OrderStatus
{
    Placed,
    Confirmed,
    Preparing,
    Ready,
    OutForDelivery,
    Delivered,
    Cancelled,
    Failed
}

/// <summary>
/// Single role column for every account (Specification 2.A: one schema, discriminator per type).
/// LocalCustomer and ForeignTourist both specialise the abstract Customer actor.
/// </summary>
public enum UserRole
{
    LocalCustomer,
    ForeignTourist,
    KitchenStaff,
    Shipper,
    Admin
}

/// <summary>Payment methods (BR13). Local: MoMo, VNPay, COD. Tourist: ApplePay, PayPal, COD.</summary>
public enum PaymentMethod
{
    MoMo,
    VNPay,
    ApplePay,
    PayPal,
    Cod
}

public enum VoucherType
{
    Percent,
    Fixed
}

public enum PaymentTxnKind
{
    Charge,
    Refund,
    CodCollect
}

public static class UserRoleExtensions
{
    /// <summary>True for the two concrete customer roles (the abstract Customer actor).</summary>
    public static bool IsCustomer(this UserRole role) =>
        role is UserRole.LocalCustomer or UserRole.ForeignTourist;
}

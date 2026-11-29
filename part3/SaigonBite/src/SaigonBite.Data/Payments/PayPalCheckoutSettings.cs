namespace SaigonBite.Data.Payments;

public sealed record PayPalCheckoutSettings(decimal VndPerUsd, Uri Origin);

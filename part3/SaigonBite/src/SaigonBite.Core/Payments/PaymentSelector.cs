using SaigonBite.Core.Domain;

namespace SaigonBite.Core.Payments;

/// <summary>
/// Selection mechanism of the Strategy pattern (BR13). It receives every registered <see cref="IPaymentStrategy"/>
/// from dependency injection, so adding a method means adding a class plus one registration line. This class
/// contains no per-method code and therefore never changes when a payment method is added (NFR2).
/// </summary>
public sealed class PaymentSelector
{
    private readonly IReadOnlyDictionary<PaymentMethod, IPaymentStrategy> _strategies;

    public PaymentSelector(IEnumerable<IPaymentStrategy> strategies)
    {
        var map = new Dictionary<PaymentMethod, IPaymentStrategy>();
        foreach (var s in strategies)
        {
            if (!map.TryAdd(s.Method, s))
                throw new InvalidOperationException($"Payment method {s.Method} is registered twice.");
        }
        _strategies = map;
    }

    /// <summary>Methods the customer may pick for this rounded total (BR13 group rule + BR14 method rule).</summary>
    public IReadOnlyList<PaymentMethod> Allowed(UserRole customerRole, decimal roundedTotalVnd) =>
        _strategies.Values
            .Where(s => s.IsAvailableFor(customerRole) && s.IsEligible(roundedTotalVnd))
            .Select(s => s.Method)
            .OrderBy(m => m)
            .ToList();

    /// <summary>
    /// The strategy that handled a payment, looked up by method only. Used to REFUND: money that was legitimately taken must be
    /// returnable even if BR13/BR14 would not allow the same payment today (a rule changed, a customer's group changed).
    /// Null when the method is not registered.
    /// </summary>
    public IPaymentStrategy? Find(PaymentMethod method) => _strategies.GetValueOrDefault(method);

    /// <summary>Enforced in the business layer even if a client posts another method (Part 2 section 2.4.2).</summary>
    public IPaymentStrategy Resolve(UserRole customerRole, PaymentMethod method, decimal roundedTotalVnd)
    {
        if (!_strategies.TryGetValue(method, out var strategy))
            throw new PaymentNotAllowedException("BR13", $"Payment method {method} is not supported.");
        if (!strategy.IsAvailableFor(customerRole))
            throw new PaymentNotAllowedException("BR13", $"{method} is not available to a {customerRole}.");
        if (!strategy.IsEligible(roundedTotalVnd))
            throw new PaymentNotAllowedException("BR14", $"{method} is not allowed for a total of {roundedTotalVnd:N0} VND.");
        return strategy;
    }
}

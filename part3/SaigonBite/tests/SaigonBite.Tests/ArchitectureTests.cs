using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Core.Payments;
using SaigonBite.Core.Pricing;
using SaigonBite.Data;
using SaigonBite.Data.Services;
using SaigonBite.Web.Controllers;

namespace SaigonBite.Tests;

/// <summary>
/// NFR2 and the MVC review of the Part 1 plan P1-56: business rules live in SaigonBite.Core, persistence in SaigonBite.Data,
/// and controllers only call application services, so pricing and payment rules cannot be duplicated in the web layer.
/// </summary>
public class ArchitectureTests
{
    private static readonly Assembly Core = typeof(PricingEngine).Assembly;
    private static readonly Assembly Data = typeof(SaigonBiteDbContext).Assembly;
    private static readonly Assembly Web = typeof(AppController).Assembly;

    private static IEnumerable<Type> Controllers() =>
        Web.GetTypes().Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract);

    [Fact(DisplayName = "T-242 NFR2 layers: Core uses neither EF nor ASP.NET, Data uses no ASP.NET, and controllers reach rules only through services")]
    public void LayersKeepRulesOutOfControllers()
    {
        static string[] References(Assembly assembly) => assembly.GetReferencedAssemblies().Select(name => name.Name!).ToArray();
        Assert.DoesNotContain(References(Core), name => name.StartsWith("Microsoft.EntityFrameworkCore") ||
                                                        name.StartsWith("Microsoft.AspNetCore"));
        Assert.DoesNotContain(References(Data), name => name.StartsWith("Microsoft.AspNetCore"));
        Assert.DoesNotContain(References(Core), name => name is "SaigonBite.Data" or "SaigonBite.Web");
        Assert.DoesNotContain(References(Data), name => name == "SaigonBite.Web");

        // A controller that received the engine, a payment strategy, the gateway or the DbContext could compute prices or
        // write data itself. Every controller must instead depend on application services and presentation helpers.
        var forbidden = new[] { typeof(PricingEngine), typeof(PaymentSelector), typeof(IPaymentStrategy), typeof(IGatewayClient),
            typeof(SaigonBiteDbContext) };
        var controllers = Controllers().ToList();
        Assert.True(controllers.Count >= 15, $"Only {controllers.Count} controllers were found.");
        foreach (var controller in controllers)
        {
            var dependencies = controller.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType)
                .Concat(controller.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).Select(f => f.FieldType))
                .ToList();
            foreach (var type in forbidden)
                Assert.False(dependencies.Any(type.IsAssignableFrom), $"{controller.Name} depends on {type.Name}.");
        }

        // Pricing and payment rules have exactly one home: no web or data type implements a payment strategy.
        Assert.Empty(Web.GetTypes().Concat(Data.GetTypes()).Where(type => typeof(IPaymentStrategy).IsAssignableFrom(type)));
        Assert.Contains(controllers, controller => controller.GetConstructors()
            .SelectMany(c => c.GetParameters()).Any(p => p.ParameterType == typeof(OrderService)));
    }
}

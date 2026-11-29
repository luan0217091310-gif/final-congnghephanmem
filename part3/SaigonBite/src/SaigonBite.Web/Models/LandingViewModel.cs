namespace SaigonBite.Web.Models;

/// <summary>Public landing page for signed-out visitors: the hub to order from now and the live state of every open hub.</summary>
public sealed record LandingViewModel(int? OrderHubId, IReadOnlyList<LandingHub> Hubs);

/// <summary>Busy = load at or above 90 % (BR8, no new orders); Quiet = load below 30 % (BR7, 10 % off dishes).</summary>
public sealed record LandingHub(int HubId, string Name, string Address, IReadOnlyList<string> Brands, bool Busy, bool Quiet);

using SaigonBite.Data.Services;

namespace SaigonBite.Web.Models;

public sealed record HubIndexViewModel(IReadOnlyList<HubDetails> Hubs, bool HeavyRain);

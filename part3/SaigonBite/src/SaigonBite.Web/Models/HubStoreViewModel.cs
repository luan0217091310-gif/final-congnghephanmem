using SaigonBite.Data.Services;

namespace SaigonBite.Web.Models;

public sealed record HubStoreViewModel(HubMenu Menu, HubDetails Hub, IReadOnlyList<HubDetails> Nearby, bool HeavyRain);

public static class MenuVisuals
{
    public static string Name(string name, string? nameEn, string language) =>
        language == "en" && !string.IsNullOrWhiteSpace(nameEn) ? nameEn : name;

    public static string? Description(HubMenuItem item, string language) =>
        language == "en" ? item.DescriptionEn ?? item.Description : item.Description;
}

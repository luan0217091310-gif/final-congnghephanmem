namespace SaigonBite.Core.Pricing;

public readonly record struct DeliveryPin(double Latitude, double Longitude)
{
    public bool IsValid => Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180;

    public decimal DistanceFrom(DeliveryPin origin)
    {
        const double radians = Math.PI / 180;
        const double earthRadiusKm = 6371.0088;
        var latitude = Math.Sin((Latitude - origin.Latitude) * radians / 2);
        var longitude = Math.Sin((Longitude - origin.Longitude) * radians / 2);
        var chord = latitude * latitude + Math.Cos(origin.Latitude * radians) *
            Math.Cos(Latitude * radians) * longitude * longitude;
        var distance = 2 * earthRadiusKm * Math.Asin(Math.Sqrt(Math.Clamp(chord, 0, 1)));
        return Math.Round((decimal)distance, 2, MidpointRounding.AwayFromZero);
    }
}

namespace SkyControl;

public sealed record TourStop(string Name, double Latitude, double Longitude, double RadiusNm, string Narration);
public sealed record FlightTour(string Name, string SuggestedAirport, IReadOnlyList<TourStop> Stops)
{
    public override string ToString() => Name;
}

public sealed class TourSession
{
    public FlightTour? Tour { get; private set; }
    public int NextIndex { get; private set; }
    public bool Active { get; private set; }

    public void Start(FlightTour tour)
    {
        Tour = tour;
        NextIndex = 0;
        Active = tour.Stops.Count > 0;
    }

    public void Stop() => Active = false;

    public TourStop? Observe(AircraftPosition? aircraft)
    {
        if (!Active || aircraft?.Motion is not { OnGround: false } || Tour is not { } tour) return null;
        var target = tour.Stops[NextIndex];
        if (AirportDirectory.DistanceNm(aircraft.Latitude, aircraft.Longitude, target.Latitude, target.Longitude) > target.RadiusNm)
            return null;
        Skip();
        return target;
    }

    public void Skip()
    {
        if (!Active || Tour is not { } tour) return;
        NextIndex++;
        if (NextIndex >= tour.Stops.Count) Active = false;
    }

    public static double Bearing(double latitude, double longitude, double targetLatitude, double targetLongitude)
    {
        const double radians = Math.PI / 180;
        double from = latitude * radians, to = targetLatitude * radians;
        double delta = (targetLongitude - longitude) * radians;
        double east = Math.Sin(delta) * Math.Cos(to);
        double north = Math.Cos(from) * Math.Sin(to) - Math.Sin(from) * Math.Cos(to) * Math.Cos(delta);
        return (Math.Atan2(east, north) / radians + 360) % 360;
    }
}


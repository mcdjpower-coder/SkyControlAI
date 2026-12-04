namespace SkyControl;

public sealed record LightSetting(bool Navigation, bool Beacon, bool Taxi, bool Strobe, bool Landing);

/// <summary>
/// Der Copilot schaltet die Beleuchtung nach Flugphase: Navigation, Beacon vor dem Pushback, Rolllicht beim Rollen,
/// Strobes und Landelicht ab Startfreigabe, Landelicht unter 10 000 ft, nach der Landung Rolllicht statt Landelicht
/// und am Stand Beacon aus. Er schaltet nur bei einem Phasenwechsel; was der Pilot dazwischen von Hand ändert, bleibt stehen.
/// </summary>
public sealed class CopilotLights
{
    public const double LandingLightCeilingFeet = 10000;
    private LightSetting? last;
    private DateTimeOffset? stationarySince;

    public void Reset() { last = null; stationarySince = null; }

    /// <summary>Liefert die neue Lichtstellung nur, wenn sie sich seit der letzten Auswertung ändert. Die erste Auswertung setzt nur die Basis.</summary>
    public LightSetting? Update(FlightSituation situation, AircraftPosition? position, bool departureCleared, bool takeoffCleared, DateTimeOffset now)
    {
        if (position?.Motion is { OnGround: true, GroundSpeedKt: < 1 }) stationarySince ??= now; else stationarySince = null;
        double stationary = stationarySince is { } since ? (now - since).TotalSeconds : 0;
        var desired = Desired(situation, position, departureCleared, takeoffCleared, stationary);
        if (desired is null) return null;
        if (last is null) { last = desired; return null; }
        if (desired == last) return null;
        last = desired;
        return desired;
    }

    public static LightSetting? Desired(FlightSituation situation, AircraftPosition? position, bool departureCleared, bool takeoffCleared, double stationarySeconds)
    {
        if (position?.Motion is not { } motion || situation.Stage == FlightStage.Unavailable) return null;
        if (!motion.OnGround)
            return new LightSetting(true, true, false, true, position.AltitudeFeet < LandingLightCeilingFeet);
        switch (situation.Stage)
        {
            case FlightStage.Arrived:
                if (motion.GroundSpeedKt > 40) return new LightSetting(true, true, false, true, true);
                bool atStand = stationarySeconds >= 45;
                return new LightSetting(true, !atStand, !atStand, false, false);
            case FlightStage.Parked or FlightStage.GroundRoll when situation.DepartureDistance is <= 5:
                bool moving = situation.Stage == FlightStage.GroundRoll;
                return new LightSetting(true, departureCleared || moving, (departureCleared || moving) && !takeoffCleared, takeoffCleared, takeoffCleared);
            default:
                return null;
        }
    }
}

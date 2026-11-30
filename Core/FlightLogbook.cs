using System.Text.Json;

namespace SkyControl;

public sealed record LoggedFlight(Guid Id, string Callsign, string Departure, string Arrival, FlightRules Rules,
    DateTimeOffset Started, DateTimeOffset Ended, TimeSpan AirTime, double DistanceNm, bool Landed, int? LandingRateFpm = null);

public sealed class FlightRecorder
{
    private FlightPlan? plan;
    private FlightRules rules;
    private DateTimeOffset? started, lastAirTime;
    private AircraftPosition? lastPosition;
    private TimeSpan airTime;
    private double distance;
    private int? landingRate;
    private Guid id;
    private DateTimeOffset? groundSince;
    private bool waitForGround;

    public bool Active => started.HasValue;

    public void SetPlan(FlightPlan flightPlan, FlightRules flightRules)
    {
        if (plan is not null && plan.Callsign == flightPlan.Callsign && plan.Departure == flightPlan.Departure &&
            plan.Arrival == flightPlan.Arrival && rules == flightRules) return;
        Reset();
        waitForGround = false;
        plan = flightPlan;
        rules = flightRules;
    }

    public LoggedFlight? Observe(AircraftPosition? aircraft, DateTimeOffset now)
    {
        if (plan is null || aircraft?.Motion is not { } motion)
        {
            lastPosition = null;
            lastAirTime = null;
            groundSince = null;
            return null;
        }
        if (waitForGround && !motion.OnGround) return null;
        if (motion.OnGround)
        {
            waitForGround = false;
            if (groundSince is null)
                landingRate = lastAirTime is { } previousAir && now >= previousAir && now - previousAir <= TimeSpan.FromSeconds(3) &&
                    lastPosition?.Motion?.VerticalSpeedFpm is <= 0 and > -60000 and { } rate
                    ? (int)Math.Round(rate) : null;
            lastPosition = null;
            lastAirTime = null;
            if (!Active) return null;
            groundSince ??= now;
            return now - groundSince >= TimeSpan.FromSeconds(8) ? Finish(now, landed: true) : null;
        }

        groundSince = null;
        if (!Active)
        {
            started = now;
            id = Guid.NewGuid();
        }
        if (lastAirTime is { } previous)
        {
            var interval = now - previous;
            if (interval > TimeSpan.Zero && interval <= TimeSpan.FromSeconds(5))
            {
                airTime += interval;
                if (lastPosition is { } last)
                {
                    double segment = AirportDirectory.DistanceNm(last.Latitude, last.Longitude, aircraft.Latitude, aircraft.Longitude);
                    if (segment <= 1 + interval.TotalSeconds * 0.35) distance += segment;
                }
            }
        }
        lastAirTime = now;
        lastPosition = aircraft;
        return null;
    }

    public LoggedFlight? Finish(DateTimeOffset now, bool landed = false)
    {
        if (plan is null || started is not { } first) return null;
        var entry = new LoggedFlight(id, plan.Callsign, plan.Departure, plan.Arrival, rules,
            first, now, airTime, distance, landed, landed ? landingRate : null);
        Reset();
        waitForGround = !landed;
        return entry;
    }

    private void Reset()
    {
        started = lastAirTime = groundSince = null;
        lastPosition = null;
        airTime = TimeSpan.Zero;
        distance = 0;
        landingRate = null;
    }
}

public sealed class FlightLogbook(string path)
{
    public IReadOnlyList<LoggedFlight> Read()
    {
        if (!File.Exists(path)) return [];
        var entries = new Dictionary<Guid, LoggedFlight>();
        foreach (string line in File.ReadLines(path))
        {
            try
            {
                if (JsonSerializer.Deserialize<LoggedFlight>(line) is { } entry) entries[entry.Id] = entry;
            }
            catch (JsonException) { }
        }
        return entries.Values.OrderByDescending(entry => entry.Ended).ToArray();
    }

    public void Append(LoggedFlight flight)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.AppendAllText(path, JsonSerializer.Serialize(flight) + Environment.NewLine);
    }
}


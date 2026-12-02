namespace SkyControl;

public enum FlightStage { Unavailable, Parked, GroundRoll, EnRoute, Arrival, Arrived }

public sealed record FlightSituation(FlightStage Stage, double? DepartureDistance, double? ArrivalDistance,
    string? AirportCode, RunwayEnd? SuggestedRunway, string? PlannedRunway = null);

internal sealed class FlightOperations
{
    private readonly AirportDirectory? airports;
    private AircraftPosition? position;
    private double destinationElevation;
    private bool centerContact, hasCruiseAltitude;
    public (string Station, int Feet, string Instruction)? PendingAltitude { get; private set; }

    private string AltitudeInstruction(string station, int feet, string verb)
    {
        string level = feet >= 18000 ? $"flight level {feet / 100}" : $"{feet} feet";
        string instruction = $"{verb} {level}";
        PendingAltitude = (station, feet, instruction);
        return $"{instruction}. Read back altitude.";
    }

    public void ConfirmAltitude() => PendingAltitude = null;

    private string ContactInstruction(FlightPlan plan, string station, bool departure)
    {
        checkedIn = true;
        centerContact = !departure;
        if (flightRules != FlightRules.Ifr) return "Continue on your flight planned route.";
        if (PendingAltitude is { } pending) return $"{pending.Instruction}. Read back altitude.";
        if (!departure && plan.CruiseAltitudeFeet is null) return "Continue on your flight planned route.";
        int initial = RoundUpAltitude((airports?.Find(plan.Departure)?.ElevationFeet ?? 0) + 4000);
        int target = departure ? Math.Min(initial, plan.CruiseAltitudeFeet ?? initial) : plan.CruiseAltitudeFeet!.Value;
        double actual = position?.AltitudeFeet ?? target;
        string verb = actual + 250 < target ? "climb and maintain" : actual - 250 > target ? "descend and maintain" : "maintain";
        return AltitudeInstruction(station, target, verb);
    }

    private static int RoundUpAltitude(double feet) => (int)Math.Ceiling(feet / 1000) * 1000;
    private const double ApproachContactRadiusNm = 65;
    private const double ApproachContactCeilingFeet = 18_000;
    private int DescentTarget => RoundUpAltitude(destinationElevation + 4000);
    private FlightRules flightRules;
    public void SetRules(FlightRules rules) => flightRules = rules;
    private bool airborneNearDestination, departureObserved, arrivalObserved;
    private bool checkedIn, descentAcknowledged, sentCenterNotice, sentDescentNotice, sentApproachNotice;
    private bool pushback, taxiInstructions, holdingShort, takeoff, approach, landing, runwayVacated;
    private bool sentDeliveryNotice, sentGroundNotice, sentHoldingNotice, sentFinalNotice, sentVacatedNotice;
    private RunwayEnd? departureRunway, arrivalRunway;
    private readonly HashSet<string> initiated = [];
    private readonly Dictionary<string, DateTimeOffset> dueSince = [];
    private DateTimeOffset? airborneSince, lastInitiativeAt;

    public FlightOperations(AirportDirectory? airports) => this.airports = airports;
    public FlightSituation Situation { get; private set; } = new(FlightStage.Unavailable, null, null, null, null);

    public void Reset()
    {
        airborneNearDestination = departureObserved = arrivalObserved = pushback = holdingShort = takeoff = approach = landing = false;
        checkedIn = descentAcknowledged = sentCenterNotice = sentDescentNotice = sentApproachNotice = false;
        taxiInstructions = runwayVacated = centerContact = false;
        PendingAltitude = null;
        sentDeliveryNotice = sentGroundNotice = sentHoldingNotice = sentFinalNotice = sentVacatedNotice = false;
        departureRunway = arrivalRunway = null;
        initiated.Clear();
        dueSince.Clear();
        airborneSince = lastInitiativeAt = null;
        Situation = new(FlightStage.Unavailable, null, null, null, null);
    }

    public FlightSituation Update(FlightPlan? plan, AircraftPosition? sample)
    {
        position = sample;
        hasCruiseAltitude = plan?.CruiseAltitudeFeet is not null;
        if (plan is null || sample?.Motion is not { } motion)
            return Situation = new(FlightStage.Unavailable, null, null, null, null);
        double? departureDistance = Distance(plan.Departure);
        double? arrivalDistance = Distance(plan.Arrival);
        destinationElevation = airports?.Find(plan.Arrival)?.ElevationFeet ?? 0;
        if (!motion.OnGround && !takeoff && departureDistance is <= 5 &&
            (motion.GroundSpeedKt < 35 ||
             sample.AltitudeFeet - (airports?.Find(plan.Departure)?.ElevationFeet ?? 0) < 75))
            return Situation = new(FlightStage.Unavailable, departureDistance, arrivalDistance, null, null);
        if (motion.OnGround && departureDistance is <= 5 && !arrivalObserved) departureObserved = true;
        if (!motion.OnGround && arrivalDistance is <= 12 && (!departureObserved || departureDistance is > 5 || plan.Departure == plan.Arrival && takeoff))
            airborneNearDestination = true;
        if (motion.OnGround && arrivalDistance is <= 5 && airborneNearDestination) arrivalObserved = true;
        if (!motion.OnGround && arrivalObserved)
        {
            arrivalObserved = false;
            approach = landing = runwayVacated = sentFinalNotice = sentVacatedNotice = false;
            initiated.Remove("approach"); initiated.Remove("approach-runway"); initiated.Remove("landing"); initiated.Remove("vacated");
            arrivalRunway = null;
        }
        if (!motion.OnGround || motion.GroundSpeedKt > 18) holdingShort = false;
        var stage = motion.OnGround
            ? arrivalObserved ? FlightStage.Arrived : motion.GroundSpeedKt > 2 ? FlightStage.GroundRoll : FlightStage.Parked
            : arrivalDistance is <= ApproachContactRadiusNm && sample.AltitudeFeet - destinationElevation <= ApproachContactCeilingFeet && (arrivalDistance < departureDistance || airborneNearDestination || !departureObserved)
                ? FlightStage.Arrival : FlightStage.EnRoute;
        string? airport = stage switch
        {
            FlightStage.Parked or FlightStage.GroundRoll when departureDistance is <= 5 => plan.Departure,
            FlightStage.Arrival => plan.Arrival,
            FlightStage.Arrived => plan.Arrival,
            _ => null
        };
        bool atDestination = stage is FlightStage.Arrival or FlightStage.Arrived;
        string? planned = airport is null ? null : atDestination ? plan.ArrivalRunway : plan.DepartureRunway;
        RunwayEnd? assigned = atDestination ? arrivalRunway : departureRunway;
        RunwayEnd? suggested = airport is null ? null : FindRunway(airport, planned, assigned, motion, !atDestination || arrivalDistance is <= 12);
        Situation = new(stage, departureDistance, arrivalDistance, airport, suggested, planned);
        if (!NearRunway()) holdingShort = false;
        return Situation;
    }

    private RunwayEnd? FindRunway(string airport, string? planned, RunwayEnd? assigned, AircraftMotion motion, bool allowWindRecommendation)
    {
        if (planned is not null)
            return airports?.ResolveMappedRunway(airport, planned);
        return assigned ?? (allowWindRecommendation ? airports?.Recommend(airport, motion.WindFrom, motion.WindKt) : null);
    }

    public IEnumerable<CopilotAction> Available(bool departureAuthorized)
    {
        if (Situation.Stage is FlightStage.Parked or FlightStage.GroundRoll && Situation.DepartureDistance is <= 5 && departureAuthorized)
        {
            if (!pushback && !taxiInstructions && Situation.Stage == FlightStage.Parked) yield return CopilotAction.Pushback;
            if (Situation.SuggestedRunway is not null && !takeoff)
            {
                if (!taxiInstructions) yield return CopilotAction.Taxi;
                if (taxiInstructions && !holdingShort && NearRunway()) yield return CopilotAction.HoldingShort;
                if (holdingShort && NearRunway() && position!.Motion!.GroundSpeedKt < 2) yield return CopilotAction.Takeoff;
            }
        }
        if (Situation.Stage == FlightStage.EnRoute)
        {
            if (Situation.DepartureDistance is <= 25 && !checkedIn) yield return CopilotAction.DepartureContact;
            if (!centerContact) yield return CopilotAction.CenterContact;
            if (checkedIn)
            {
                yield return CopilotAction.PositionReport;
                if (!descentAcknowledged && position?.AltitudeFeet > 4500) yield return CopilotAction.Descent;
            }
        }
        if (Situation.Stage == FlightStage.Arrival)
        {
            yield return CopilotAction.Approach;
            if (approach) yield return CopilotAction.PositionReport;
            if (approach && !landing && InLandingWindow())
                yield return CopilotAction.Landing;
            if (approach || landing) yield return CopilotAction.GoAround;
        }
        if (Situation.Stage == FlightStage.Arrived) yield return CopilotAction.RunwayVacated;
    }

    public RadioReply Handle(CopilotAction action, FlightPlan plan, bool departureAuthorized)
    {
        bool arrival = action is CopilotAction.Approach or CopilotAction.Landing or CopilotAction.GoAround or CopilotAction.RunwayVacated;
        string airport = arrival ? plan.Arrival : plan.Departure;
        string role = action switch {
            CopilotAction.Pushback or CopilotAction.Taxi or CopilotAction.RunwayVacated => "Ground",
            CopilotAction.DepartureContact => "Departure",
            CopilotAction.Approach => "Approach",
            _ => "Tower"
        };
        string station = action is CopilotAction.CenterContact or CopilotAction.PositionReport or CopilotAction.Descent
            ? CurrentStation(plan) : $"{airport} {role}";
        RadioReply Reply(string text) => new(station, $"{plan.Callsign}, {text}");
        if (!Available(departureAuthorized).Contains(action) && !(action == CopilotAction.DepartureContact && Situation.Stage == FlightStage.EnRoute))
            return Reply("stand by. The aircraft position, runway data or previous clearance does not support this call yet.");
        string runway = Situation.SuggestedRunway?.Designator ?? "";
        switch (action)
        {
            case CopilotAction.Pushback:
                pushback = true;
                return Reply("pushback approved. Advise ready to taxi.");
            case CopilotAction.Taxi:
                taxiInstructions = true;
                departureRunway ??= Situation.SuggestedRunway;
                return Reply($"expect runway {runway}. Use the airport chart for taxi routing. Hold short and report ready.");
            case CopilotAction.HoldingShort:
                departureRunway ??= Situation.SuggestedRunway;
                holdingShort = true;
                return Reply($"hold short runway {runway}. Advise ready for departure when the runway is clear.");
            case CopilotAction.Takeoff:
                takeoff = true;
                return Reply($"runway {runway}, cleared for takeoff. Contact departure when airborne.");
            case CopilotAction.CenterContact:
                return Reply($"radar contact, {Level()}. {ContactInstruction(plan, station, departure: false)}");
            case CopilotAction.PositionReport:
                return Reply(Situation.ArrivalDistance is { } distance
                    ? $"position received, {Level()}, {distance:0} miles from destination. Continue as planned."
                    : $"position received, {Level()}.");
            case CopilotAction.Descent:
                if (!NearDescentWindow())
                    return Reply("stand by for descent. Continue at your present flight level.");
                descentAcknowledged = true;
                sentDescentNotice = true;
                return Reply(flightRules == FlightRules.Ifr && position!.AltitudeFeet > DescentTarget + 250
                    ? AltitudeInstruction(station, DescentTarget, "descend and maintain")
                    : "descend at pilot's discretion on your planned arrival. Advise when ready to contact approach.");
            case CopilotAction.DepartureContact:
                return Reply($"radar contact, altitude {Math.Round(position!.AltitudeFeet / 100) * 100:0} feet. {ContactInstruction(plan, station, departure: true)}");
            case CopilotAction.Approach:
                arrivalRunway ??= Situation.SuggestedRunway;
                approach = sentApproachNotice = true;
                if (arrivalRunway is not null) initiated.Add("approach-runway");
                return Reply(ApproachContact(plan));
            case CopilotAction.Landing:
                landing = true;
                return Reply($"runway {runway}, cleared to land.");
            case CopilotAction.GoAround:
                approach = landing = runwayVacated = sentFinalNotice = sentVacatedNotice = false;
            initiated.Remove("approach"); initiated.Remove("approach-runway"); initiated.Remove("landing"); initiated.Remove("vacated");
            arrivalRunway = null;
                return Reply("go around. Fly the published missed approach and advise intentions.");
            case CopilotAction.RunwayVacated:
                runwayVacated = true;
                return Reply("roger, runway vacated. Use the airport chart and advise parking intentions.");
            default:
                return Reply("stand by.");
        }
    }

    private string ApproachContact(FlightPlan plan)
    {
        string runway = arrivalRunway?.Designator ?? plan.ArrivalRunway ?? "";
        if (runway.Length == 0)
            return "radar contact. Continue inbound. Runway information will follow.";
        return $"radar contact. Expect runway {runway}. Continue on the planned arrival and report established on final.";
    }

    public string CurrentStation(FlightPlan plan) => Situation.Stage == FlightStage.Arrival
        ? $"{plan.Arrival} Approach" : "Center";

    public CopilotAction? NextAirborneCall => Situation.Stage switch
    {
        FlightStage.Arrival when !approach => CopilotAction.Approach,
        FlightStage.Arrival when !landing && InLandingWindow() => CopilotAction.Landing,
        FlightStage.Arrival => CopilotAction.PositionReport,
        FlightStage.EnRoute when !checkedIn && Situation.DepartureDistance is <= 25 => CopilotAction.DepartureContact,
        FlightStage.EnRoute when !checkedIn => CopilotAction.CenterContact,
        FlightStage.EnRoute when !descentAcknowledged && NearDescentWindow() => CopilotAction.Descent,
        FlightStage.EnRoute when !centerContact && PendingAltitude is null && hasCruiseAltitude && Situation.DepartureDistance is > 25 => CopilotAction.CenterContact,
        FlightStage.EnRoute => CopilotAction.PositionReport,
        _ => null
    };

    /// <summary>Sekunden, die der ATC dem Piloten (und Copilot) Zeit lässt, selbst zu rufen, bevor er von sich aus handelt.</summary>
    public double InitiativeDelaySeconds { get; set; } = 14;

    public bool TakeoffCleared => takeoff;

    /// <summary>Grobe Abflugrichtung (north, east, south, west) zum Ziel, für VFR-Abflugmeldungen.</summary>
    public string DepartureDirection(FlightPlan plan)
    {
        if (airports?.Find(plan.Departure) is not { } from || airports.Find(plan.Arrival) is not { } to) return "north";
        double lat1 = from.Latitude * Math.PI / 180, lat2 = to.Latitude * Math.PI / 180, dLon = (to.Longitude - from.Longitude) * Math.PI / 180;
        double bearing = (Math.Atan2(Math.Sin(dLon) * Math.Cos(lat2), Math.Cos(lat1) * Math.Sin(lat2) - Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(dLon)) * 180 / Math.PI + 360) % 360;
        return bearing is >= 315 or < 45 ? "north" : bearing < 135 ? "east" : bearing < 225 ? "south" : "west";
    }

    /// <summary>
    /// Der ATC meldet sich von sich aus: Wind- und Pisteninfo, Pushback, Rollanweisung, Rollhalt, Startfreigabe,
    /// Radarkontakt, Sinkflug, Anflug, Landefreigabe und Pistenverlassen. Jede Meldung erst, wenn Pilot oder Copilot
    /// nach <see cref="InitiativeDelaySeconds"/> nicht selbst gerufen haben. Es werden nur Daten genannt, die der Simulator liefert.
    /// </summary>
    public RadioReply? TakeInitiative(FlightPlan plan, FlightRules rules, RadioPhase phase, bool departureAuthorized, DateTimeOffset now, bool readyForPushback)
    {
        TrackMotion(now);
        if (position?.Motion is not { } motion || Situation.Stage == FlightStage.Unavailable) return null;
        double delay = InitiativeDelaySeconds;
        string dep = plan.Departure, arr = plan.Arrival;
        string runway = Situation.SuggestedRunway?.Designator ?? "";
        string wind = motion.WindKt >= 1 ? $"wind {Math.Round(motion.WindFrom):000} at {Math.Round(motion.WindKt):0} knots" : "wind calm";
        bool settled = lastInitiativeAt is not { } last || (now - last).TotalSeconds >= 6;
        bool atDeparture = Situation.DepartureDistance is <= 5 && Situation.Stage is FlightStage.Parked or FlightStage.GroundRoll;

        bool Ready(string key, bool condition, double seconds)
        {
            if (initiated.Contains(key)) return false;
            if (!condition) { dueSince.Remove(key); return false; }
            if (!dueSince.TryGetValue(key, out var since)) dueSince[key] = since = now;
            return settled && (now - since).TotalSeconds >= seconds;
        }
        RadioReply Say(string key, string station, string text)
        {
            initiated.Add(key);
            dueSince.Remove(key);
            lastInitiativeAt = now;
            return new(station, $"{plan.Callsign}, {text}");
        }

        if (Ready("info", Situation.Stage == FlightStage.Parked && atDeparture && !departureAuthorized && phase == RadioPhase.Ready && !takeoff &&
                (rules == FlightRules.Vfr || !string.IsNullOrWhiteSpace(plan.Route)), 3))
        {
            sentDeliveryNotice = true;
            string inUse = runway.Length > 0 ? $", runway {runway} in use" : "";
            return rules == FlightRules.Ifr
                ? Say("info", $"{dep} Delivery", $"{wind}{inUse}. Request IFR clearance when ready.")
                : Say("info", $"{dep} Tower", $"{wind}{inUse}. Request VFR departure when ready.");
        }
        if (Ready("pushback", readyForPushback && Situation.Stage == FlightStage.Parked && atDeparture && departureAuthorized && !pushback && !taxiInstructions && !takeoff, delay))
        {
            pushback = sentGroundNotice = true;
            string expect = runway.Length > 0 ? $" Expect runway {runway}." : "";
            return Say("pushback", $"{dep} Ground", $"pushback and start-up approved at your discretion.{expect} Advise ready to taxi.");
        }
        if (Ready("taxi", Situation.Stage == FlightStage.GroundRoll && atDeparture && departureAuthorized && !taxiInstructions && !takeoff && runway.Length > 0, 4))
        {
            taxiInstructions = pushback = sentGroundNotice = true;
            departureRunway ??= Situation.SuggestedRunway;
            return Say("taxi", $"{dep} Ground", $"taxi to runway {runway}, {wind}. Use the airport chart for routing and hold short of the runway.");
        }
        if (Ready("holdshort", departureAuthorized && taxiInstructions && !sentHoldingNotice && !holdingShort && !takeoff && NearRunway(), 2))
        {
            departureRunway ??= Situation.SuggestedRunway;
            sentHoldingNotice = true;
            return Say("holdshort", $"{dep} Ground", $"hold short runway {runway}.");
        }
        bool departing = Situation.DepartureDistance is <= 25;
        if (Ready("radar", Situation.Stage == FlightStage.EnRoute && !checkedIn && AirborneFor(now) >= 20, departing ? 2 : delay))
        {
            checkedIn = sentCenterNotice = true;
            string station = departing ? $"{dep} Departure" : CurrentStation(plan);
            return Say("radar", station, $"radar contact, {Level()}. {ContactInstruction(plan, station, departing)}");
        }
        if (Ready("center-handoff", checkedIn && !centerContact && PendingAltitude is null && hasCruiseAltitude &&
            Situation.Stage == FlightStage.EnRoute && !departing && !NearDescentWindow(), 4))
            return Say("center-handoff", $"{dep} Departure", "contact Center.");
        if (Ready("descent", Situation.Stage == FlightStage.EnRoute && checkedIn && !descentAcknowledged && NearDescentWindow(), delay))
        {
            descentAcknowledged = sentDescentNotice = true;
            string distance = Situation.ArrivalDistance is { } miles ? $", {miles:0} miles from destination" : "";
            string station = CurrentStation(plan);
            return Say("descent", station, flightRules == FlightRules.Ifr && position!.AltitudeFeet > DescentTarget + 250
                ? AltitudeInstruction(station, DescentTarget, "descend and maintain")
                : $"descend at pilot's discretion on your planned arrival{distance}.");
        }
        if (Ready("approach", Situation.Stage == FlightStage.Arrival && !approach, delay))
        {
            approach = sentApproachNotice = true;

            arrivalRunway ??= Situation.SuggestedRunway;
            if (arrivalRunway is not null) initiated.Add("approach-runway");
            return Say("approach", $"{arr} Approach", ApproachContact(plan));
        }
        if (Ready("approach-runway", Situation.Stage == FlightStage.Arrival && approach && runway.Length > 0, 2))
        {
            arrivalRunway ??= Situation.SuggestedRunway;
            return Say("approach-runway", $"{arr} Approach", $"expect runway {runway}, {wind}. Report final with runway in sight.");
        }
        if (Ready("landing", Situation.Stage == FlightStage.Arrival && approach && !landing && runway.Length > 0 && InLandingWindow(), 3))
        {
            landing = sentFinalNotice = true;
            return Say("landing", $"{arr} Tower", $"{wind}, runway {runway}, cleared to land.");
        }
        if (Ready("vacated", Situation.Stage == FlightStage.Arrived && !runwayVacated && motion.GroundSpeedKt <= 25, 3))
        {
            runwayVacated = sentVacatedNotice = true;
            return Say("vacated", $"{arr} Ground", $"welcome to {arr}. Vacate the runway when able and taxi to parking. Use the airport chart.");
        }
        return null;
    }

    private void TrackMotion(DateTimeOffset now)
    {
        if (position?.Motion is not { } motion) { airborneSince = null; return; }
        if (Situation.Stage is FlightStage.EnRoute or FlightStage.Arrival) airborneSince ??= now; else airborneSince = null;
    }

    private double AirborneFor(DateTimeOffset now) => airborneSince is { } since ? (now - since).TotalSeconds : 0;

    public RadioReply? TakeSurfaceNotice(FlightPlan plan, FlightRules rules, RadioPhase phase, bool departureAuthorized)
    {
        RadioReply Notice(string airport, string role, string text) => new($"{airport} {role}", $"{plan.Callsign}, {text}");
        if (Situation.Stage == FlightStage.Parked && Situation.DepartureDistance is <= 5 && !takeoff)
        {
            if (!departureAuthorized && phase == RadioPhase.Ready && !sentDeliveryNotice &&
                (rules == FlightRules.Vfr || !string.IsNullOrWhiteSpace(plan.Route)))
            {
                sentDeliveryNotice = true;
                return rules == FlightRules.Ifr
                    ? Notice(plan.Departure, "Delivery", "advise when ready to copy your IFR clearance.")
                    : Notice(plan.Departure, "Tower", "advise when ready for VFR departure.");
            }
            if (departureAuthorized && !pushback && !taxiInstructions && !sentGroundNotice)
            {
                sentGroundNotice = true;
                return Notice(plan.Departure, "Ground", "advise when ready for pushback or taxi.");
            }
        }
        if (departureAuthorized && taxiInstructions && !takeoff && !holdingShort && !sentHoldingNotice && NearRunway())
        {
            sentHoldingNotice = true;
            return Notice(plan.Departure, "Ground", $"hold short runway {Situation.SuggestedRunway!.Designator}. Report when holding short.");
        }
        if (Situation.Stage == FlightStage.Arrived && !runwayVacated && !sentVacatedNotice)
        {
            sentVacatedNotice = true;
            return Notice(plan.Arrival, "Tower", "vacate the runway when able. Report runway vacated.");
        }
        return null;
    }

    public RadioReply? TakeNotice(FlightPlan plan)
    {
        RadioReply Notice(string text) => new(CurrentStation(plan), $"{plan.Callsign}, {text}");
        if (Situation.Stage == FlightStage.Arrival && approach && !landing && !sentFinalNotice && InLandingWindow())
        {
            sentFinalNotice = true;
            return new RadioReply($"{plan.Arrival} Tower",
                $"{plan.Callsign}, report final when runway {Situation.SuggestedRunway!.Designator} is in sight.");
        }
        if (Situation.Stage == FlightStage.Arrival && !approach && !sentApproachNotice)
        {
            sentApproachNotice = true;
            return Notice("report ready for approach.");
        }
        if (Situation.Stage != FlightStage.EnRoute) return null;
        if (!checkedIn && !sentCenterNotice)
        {
            sentCenterNotice = true;
            return Notice(Situation.DepartureDistance is <= 25 ? "report airborne and advise your altitude."
                : "report your current flight level to establish contact.");
        }
        if (checkedIn && !sentDescentNotice && !descentAcknowledged && NearDescentWindow())
        {
            sentDescentNotice = true;
            return Notice("advise when ready for descent.");
        }
        return null;
    }

    private bool NearDescentWindow() => position is { AltitudeFeet: > 4500 } aircraft &&
        Situation.ArrivalDistance is { } distance &&
        distance <= Math.Max(35, (aircraft.AltitudeFeet - destinationElevation - 4000) / 1000 * 3 + 15);

    private bool InLandingWindow() => position is { } sample &&
        sample.AltitudeFeet - destinationElevation is >= 0 and <= 3500 &&
        Situation.SuggestedRunway is { } runway &&
        AirportDirectory.DistanceNm(sample.Latitude, sample.Longitude, runway.Latitude, runway.Longitude) <= 8;

    private string Level() => position?.RadioLevel ?? "altitude unavailable";

    private bool NearRunway() => position is { Motion.OnGround: true, Motion.GroundSpeedKt: <= 18 } &&
        Situation.SuggestedRunway is { } end &&
        AirportDirectory.DistanceNm(position.Latitude, position.Longitude, end.Latitude, end.Longitude) <= 0.25;

    private double? Distance(string code) => position is { } sample && airports?.Find(code) is { } airport
        ? AirportDirectory.DistanceNm(sample.Latitude, sample.Longitude, airport.Latitude, airport.Longitude) : null;
}


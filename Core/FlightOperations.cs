namespace SkyControl;

public enum FlightStage { Unavailable, Parked, GroundRoll, EnRoute, Arrival, Arrived }

public sealed record FlightSituation(FlightStage Stage, double? DepartureDistance, double? ArrivalDistance,
    string? AirportCode, RunwayEnd? SuggestedRunway, string? PlannedRunway = null);

internal sealed class FlightOperations
{
    private readonly AirportDirectory? airports;
    private AircraftPosition? position;
    private double destinationElevation;
    private bool airborneNearDestination, departureObserved, arrivalObserved;
    private bool checkedIn, descentAcknowledged, sentCenterNotice, sentDescentNotice, sentApproachNotice;
    private bool pushback, taxiInstructions, holdingShort, takeoff, approach, landing, runwayVacated;
    private bool sentDeliveryNotice, sentGroundNotice, sentHoldingNotice, sentFinalNotice, sentVacatedNotice;
    private RunwayEnd? departureRunway, arrivalRunway;

    public FlightOperations(AirportDirectory? airports) => this.airports = airports;
    public FlightSituation Situation { get; private set; } = new(FlightStage.Unavailable, null, null, null, null);

    public void Reset()
    {
        airborneNearDestination = departureObserved = arrivalObserved = pushback = holdingShort = takeoff = approach = landing = false;
        checkedIn = descentAcknowledged = sentCenterNotice = sentDescentNotice = sentApproachNotice = false;
        taxiInstructions = runwayVacated = false;
        sentDeliveryNotice = sentGroundNotice = sentHoldingNotice = sentFinalNotice = sentVacatedNotice = false;
        departureRunway = arrivalRunway = null;
        Situation = new(FlightStage.Unavailable, null, null, null, null);
    }

    public FlightSituation Update(FlightPlan? plan, AircraftPosition? sample)
    {
        position = sample;
        if (plan is null || sample?.Motion is not { } motion)
            return Situation = new(FlightStage.Unavailable, null, null, null, null);
        double? departureDistance = Distance(plan.Departure);
        double? arrivalDistance = Distance(plan.Arrival);
        destinationElevation = airports?.Find(plan.Arrival)?.ElevationFeet ?? 0;
        if (motion.OnGround && departureDistance is <= 5 && !arrivalObserved) departureObserved = true;
        if (!motion.OnGround && arrivalDistance is <= 12 && (!departureObserved || departureDistance is > 5 || plan.Departure == plan.Arrival && takeoff))
            airborneNearDestination = true;
        if (motion.OnGround && arrivalDistance is <= 5 && airborneNearDestination) arrivalObserved = true;
        if (!motion.OnGround && arrivalObserved)
        {
            arrivalObserved = false;
            approach = landing = runwayVacated = sentFinalNotice = sentVacatedNotice = false;
            arrivalRunway = null;
        }
        var stage = motion.OnGround
            ? arrivalObserved ? FlightStage.Arrived : motion.GroundSpeedKt > 2 ? FlightStage.GroundRoll : FlightStage.Parked
            : arrivalDistance is <= 30 && sample.AltitudeFeet - destinationElevation <= 12000 && (arrivalDistance < departureDistance || airborneNearDestination || !departureObserved)
                ? FlightStage.Arrival : FlightStage.EnRoute;
        string? airport = stage switch
        {
            FlightStage.Parked or FlightStage.GroundRoll when departureDistance is <= 5 => plan.Departure,
            FlightStage.Arrival when arrivalDistance is <= 12 => plan.Arrival,
            FlightStage.Arrived => plan.Arrival,
            _ => null
        };
        bool atDestination = stage is FlightStage.Arrival or FlightStage.Arrived;
        string? planned = airport is null ? null : atDestination ? plan.ArrivalRunway : plan.DepartureRunway;
        RunwayEnd? assigned = atDestination ? arrivalRunway : departureRunway;
        RunwayEnd? suggested = airport is null ? null : FindRunway(airport, planned, assigned, motion);
        return Situation = new(stage, departureDistance, arrivalDistance, airport, suggested, planned);
    }

    private RunwayEnd? FindRunway(string airport, string? planned, RunwayEnd? assigned, AircraftMotion motion)
    {
        if (planned is not null)
            return airports?.Runways(airport).FirstOrDefault(end => end.Designator == planned);
        return assigned ?? airports?.Recommend(airport, motion.WindFrom, motion.WindKt);
    }

    public IEnumerable<CopilotAction> Available(bool departureAuthorized)
    {
        if (Situation.Stage is FlightStage.Parked or FlightStage.GroundRoll && Situation.DepartureDistance is <= 5 && departureAuthorized)
        {
            if (!pushback && Situation.Stage == FlightStage.Parked) yield return CopilotAction.Pushback;
            if (Situation.SuggestedRunway is not null && !takeoff)
            {
                if (!holdingShort) yield return CopilotAction.Taxi;
                if (NearRunway()) yield return CopilotAction.HoldingShort;
                if (holdingShort && NearRunway()) yield return CopilotAction.Takeoff;
            }
        }
        if (Situation.Stage == FlightStage.EnRoute)
        {
            if (Situation.DepartureDistance is <= 25 && !checkedIn) yield return CopilotAction.DepartureContact;
            yield return CopilotAction.CenterContact;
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
                checkedIn = true;
                return Reply($"radar contact, {Level()}. Continue on your flight planned route.");
            case CopilotAction.PositionReport:
                return Reply(Situation.ArrivalDistance is { } distance
                    ? $"position received, {Level()}, {distance:0} miles from destination. Continue as planned."
                    : $"position received, {Level()}.");
            case CopilotAction.Descent:
                if (!NearDescentWindow())
                    return Reply("stand by for descent. Continue at your present flight level.");
                descentAcknowledged = true;
                sentDescentNotice = true;
                return Reply("descend at pilot's discretion on your planned arrival. Advise when ready to contact approach.");
            case CopilotAction.DepartureContact:
                checkedIn = true;
                return Reply($"radar contact, altitude {Math.Round(position!.AltitudeFeet / 100) * 100:0} feet. Continue on your flight planned route.");
            case CopilotAction.Approach:
                arrivalRunway ??= Situation.SuggestedRunway;
                approach = true;
                return Reply(string.IsNullOrEmpty(runway) ? "approach contact. Report closer to the airport for runway information."
                    : $"expect runway {runway}. Continue your published approach and report final with runway in sight.");
            case CopilotAction.Landing:
                landing = true;
                return Reply($"runway {runway}, cleared to land.");
            case CopilotAction.GoAround:
                approach = landing = runwayVacated = sentFinalNotice = sentVacatedNotice = false;
            arrivalRunway = null;
                return Reply("go around. Fly the published missed approach and advise intentions.");
            case CopilotAction.RunwayVacated:
                runwayVacated = true;
                return Reply("roger, runway vacated. Use the airport chart and advise parking intentions.");
            default:
                return Reply("stand by.");
        }
    }

    public string CurrentStation(FlightPlan plan) => Situation.Stage == FlightStage.Arrival
        ? $"{plan.Arrival} Approach" : "Streckenflugstelle";

    public CopilotAction? NextAirborneCall => Situation.Stage switch
    {
        FlightStage.Arrival when !approach => CopilotAction.Approach,
        FlightStage.Arrival when !landing && InLandingWindow() => CopilotAction.Landing,
        FlightStage.Arrival => CopilotAction.PositionReport,
        FlightStage.EnRoute when !checkedIn && Situation.DepartureDistance is <= 25 => CopilotAction.DepartureContact,
        FlightStage.EnRoute when !checkedIn => CopilotAction.CenterContact,
        FlightStage.EnRoute when !descentAcknowledged && NearDescentWindow() => CopilotAction.Descent,
        FlightStage.EnRoute => CopilotAction.PositionReport,
        _ => null
    };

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
        AirportDirectory.DistanceNm(position.Latitude, position.Longitude, end.Latitude, end.Longitude) <= 0.8;

    private double? Distance(string code) => position is { } sample && airports?.Find(code) is { } airport
        ? AirportDirectory.DistanceNm(sample.Latitude, sample.Longitude, airport.Latitude, airport.Longitude) : null;
}


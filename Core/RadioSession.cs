using System.Text.RegularExpressions;

namespace SkyControl;

public enum FlightRules { Ifr, Vfr }
public enum CopilotAction { RadioCheck, IfrClearance, VfrDeparture, DepartureWeather, ArrivalWeather, IfrReadback, Pushback, Taxi, HoldingShort, Takeoff, DepartureContact, Approach, Landing, GoAround, RunwayVacated, CenterContact, PositionReport, Descent, VfrIntentions, AltitudeReadback }
public enum RadioPhase { WaitingForPlan, Ready, Readback, ClearanceAcknowledged }
public sealed record RadioReply(string Controller, string Message, string? WeatherAirport = null);

public sealed class RadioSession
{
    private readonly FlightOperations operations;
    private AircraftPosition? latest;
    private bool vfrDepartureAcknowledged;
    public bool Airborne => latest?.Motion is { OnGround: false };
    public string? AltitudeReadback => operations.PendingAltitude is { } pending ? pending.Instruction : null;
    public CopilotAction? NextAirborneCall => operations.NextAirborneCall;
    public RadioReply? TakeAirborneNotice() => plan is null ? null : operations.TakeNotice(plan);
    public RadioReply? TakeSurfaceNotice() =>
        plan is null ? null : operations.TakeSurfaceNotice(plan, rules, Phase, DepartureAuthorized);
    /// <summary>Der ATC gibt von sich aus Infos und Anweisungen (statt nur zu antworten).</summary>
    public RadioReply? TakeInitiative(DateTimeOffset now, bool readyForPushback = true) =>
        plan is null ? null : operations.TakeInitiative(plan, rules, Phase, DepartureAuthorized, now, readyForPushback);
    public double InitiativeDelaySeconds { get => operations.InitiativeDelaySeconds; set => operations.InitiativeDelaySeconds = Math.Max(0, value); }
    public bool DepartureCleared => DepartureAuthorized;
    public bool TakeoffCleared => operations.TakeoffCleared;
    public FlightRules Rules => rules;
    public RadioSession(AirportDirectory? airports = null) => operations = new FlightOperations(airports);
    public FlightSituation Situation => operations.Situation;
    public IEnumerable<CopilotAction> OperationalActions => operations.Available(DepartureAuthorized);
    private bool DepartureAuthorized => rules == FlightRules.Ifr ? Phase == RadioPhase.ClearanceAcknowledged : vfrDepartureAcknowledged;
    public void UpdateAircraft(AircraftPosition? position)
    {
        latest = position;
        operations.Update(plan, position);
    }

    private FlightPlan? plan;
    private FlightRules rules;
    public RadioPhase Phase { get; private set; }
    public string Pilot => plan?.Callsign ?? "Pilot";

    public bool SetPlan(FlightPlan flightPlan, FlightRules flightRules)
    {
        if (plan is not null && plan.Departure == flightPlan.Departure && plan.Arrival == flightPlan.Arrival &&
            plan.Callsign == flightPlan.Callsign && rules == flightRules)
        {
            // An amendment on the same flight may require a new route readback,
            // but weather, pushback and the radio session do not restart.
            bool routeChanged = !string.Equals(NormalizeRoute(plan.Route), NormalizeRoute(flightPlan.Route),
                StringComparison.OrdinalIgnoreCase);
            if (rules == FlightRules.Ifr && !Airborne && routeChanged) Phase = RadioPhase.Ready;
            plan = flightPlan;
            operations.Update(plan, latest);
            return false;
        }
        plan = flightPlan;
        rules = flightRules;
        Phase = RadioPhase.Ready;
        vfrDepartureAcknowledged = false;
        operations.Reset();
        operations.SetRules(flightRules);
        operations.Update(plan, latest);
        return true;
    }

    private static string NormalizeRoute(string route) => Regex.Replace(route, @"\s+", " ");

    public string? CopilotTransmission(CopilotAction action)
    {
        if (action == CopilotAction.RadioCheck)
            return plan is null ? "Radio check." : $"Radio check, {plan.Callsign}.";
        if (plan is null) return null;

        return action switch
        {
            CopilotAction.AltitudeReadback when AltitudeReadback is { } instruction => $"{instruction}, {plan.Callsign}.",
            CopilotAction.IfrClearance when rules == FlightRules.Ifr && !Airborne =>
                $"Request IFR clearance to {plan.Arrival}, {plan.Callsign}.",
            CopilotAction.IfrReadback when rules == FlightRules.Ifr && !Airborne && Phase == RadioPhase.Readback =>
                $"Cleared to {plan.Arrival} as filed, {plan.Callsign}.",
            CopilotAction.VfrDeparture when rules == FlightRules.Vfr && !Airborne =>
                $"Request VFR departure, {plan.Callsign}.",
            CopilotAction.VfrIntentions when rules == FlightRules.Vfr && !Airborne =>
                $"VFR departing {operations.DepartureDirection(plan)}, 3500 feet, {plan.Callsign}.",
            CopilotAction.DepartureWeather => $"Request departure weather for {plan.Departure}, {plan.Callsign}.",
            CopilotAction.ArrivalWeather => $"Request arrival weather for {plan.Arrival}, {plan.Callsign}.",
            CopilotAction.Pushback => $"Request pushback, {plan.Callsign}.",
            CopilotAction.Taxi => $"Request taxi, {plan.Callsign}.",
            CopilotAction.HoldingShort => $"Holding short runway {Situation.SuggestedRunway?.Designator}, {plan.Callsign}.",
            CopilotAction.Takeoff => $"Ready for departure, runway clear, {plan.Callsign}.",
            CopilotAction.DepartureContact => $"Airborne, departure contact, {plan.Callsign}.",
            CopilotAction.CenterContact when Airborne => $"Center, {plan.Callsign}, checking in, {AirborneLevel()}.",
            CopilotAction.PositionReport when Airborne => $"Position report, {plan.Callsign}, {AirborneLevel()}.",
            CopilotAction.Descent when Airborne => $"Request descent, {plan.Callsign}.",
            CopilotAction.Approach => $"Request approach, {plan.Callsign}.",
            CopilotAction.Landing => $"Final, runway in sight, {plan.Callsign}.",
            CopilotAction.GoAround => $"Going around, {plan.Callsign}.",
            CopilotAction.RunwayVacated => $"Runway vacated, {plan.Callsign}.",
            _ => null
        };
    }

    private string AirborneLevel() => latest?.RadioLevel ?? "altitude unavailable";

    public RadioReply Receive(string transmission)
    {
        string words = Regex.Replace(transmission.ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();
        bool Says(string phrase) => (" " + words + " ").Contains(" " + phrase + " ", StringComparison.Ordinal);
        string controller = plan is null ? "Funkstelle" : Airborne ? operations.CurrentStation(plan) : $"{plan.Departure} Delivery";
        RadioReply Reply(string message) => new(controller, $"{Pilot}, {message}");
        if (Says("radio check") || Says("funkprobe")) return Reply("read you five.");
        if (plan is null) return Reply("lade zuerst einen Flugplan für die Funkstelle.");
        if (Says("weather") || Says("metar") || Says("wetter") || Says("atis"))
        {
            string airport = Says("arrival") || Says("destination") || Says("ankunft") || Says(plan.Arrival.ToLowerInvariant())
                ? plan.Arrival : plan.Departure;
            return new RadioReply(airport + " Wetter", "", airport);
        }
        if (operations.PendingAltitude is { } pending &&
            (Says("maintain") || Says("readback") || Says("read back") ||
             (Says("feet") || Says("flight level") || Regex.IsMatch(words, @"\bfl\s*\d{2,3}\b")) &&
             !Says("checking in") && !Says("position report") && !Says("departure contact")))
        {
            var altitude = Regex.Match(words, @"\b(?:(?:flight level|fl)\s*(?<level>[0-9]{2,3})|(?<feet>[0-9]{3,5})\s*feet)\b");
            bool isLevel = altitude.Groups["level"].Success;
            int stated = int.TryParse(altitude.Groups[isLevel ? "level" : "feet"].Value, out var amount)
                ? amount * (isLevel ? 100 : 1) : 0;
            bool correct = stated == pending.Feet && isLevel == (pending.Feet >= 18000);
            if (correct) operations.ConfirmAltitude();
            return new RadioReply(pending.Station, correct ? $"{Pilot}, readback correct."
                : $"{Pilot}, negative. {pending.Instruction}. Read back altitude.");
        }
        CopilotAction? operational = Says("go around") || Says("going around") ? CopilotAction.GoAround
            : Says("runway vacated") ? CopilotAction.RunwayVacated
            : Says("pushback") ? CopilotAction.Pushback
            : Says("holding short") ? CopilotAction.HoldingShort
            : Says("taxi") || Says("rollen") ? CopilotAction.Taxi
            : Says("checking in") || Says("center contact") || Says("bei center melden") ? CopilotAction.CenterContact
            : Says("position report") || Says("positionsmeldung") ? CopilotAction.PositionReport
            : Says("request descent") || Says("sinkflug anfragen") ? CopilotAction.Descent
            : Says("departure contact") ? CopilotAction.DepartureContact
            : Says("request approach") ? CopilotAction.Approach
            : Says("runway in sight") ? CopilotAction.Landing
            : Says("runway clear") && (Says("ready for departure") || Says("takeoff") || Says("take off")) ? CopilotAction.Takeoff
            : null;
        if (operational is { } action) return operations.Handle(action, plan, DepartureAuthorized);
        bool requests = Says("request") || Says("requesting") || Says("erbitte") || Says("bitte");
        bool clearance = Says("clearance") || Says("freigabe");
        if (Airborne)
            return Reply(requests && (clearance || Says("ifr") || Says("departure"))
                ? "you are already airborne. Check in with the current controller."
                : "say again. You can check in, report position, request descent, or request destination weather.");
        if (rules == FlightRules.Vfr)
        {
            if (requests && (clearance || Says("departure") || Says("abflug")))
                return Reply("VFR departure request received. Say direction of departure and requested altitude.");
            if (Says("vfr") && Says("departing") &&
                new[] { "north", "east", "south", "west" }.Any(Says) && Says("feet") &&
                Regex.IsMatch(words, @"\b\d{3,5}\s+feet\b"))
            {
                vfrDepartureAcknowledged = true;
                return Reply("VFR departure intentions received. Remain visual and request ground instructions when ready.");
            }
            return Reply("say again. Für einen VFR-Abflug: request VFR departure.");
        }

        if (requests && (clearance || Says("ifr")))
        {
            if (string.IsNullOrWhiteSpace(plan.Route))
                return Reply("stand by. Hinterlege eine IFR-Route im Flugplan.");
            Phase = RadioPhase.Readback;
            return Reply($"cleared to {plan.Arrival} via flight planned route. Read back destination and route clearance.");
        }

        if (Phase == RadioPhase.Readback)
        {
            if (Says("cleared") && (Says(plan.Arrival.ToLowerInvariant()) || Says(Phonetic(plan.Arrival))) &&
                (Says("as filed") || Says("planned route") || Says("flight plan route")))
            {
                Phase = RadioPhase.ClearanceAcknowledged;
                return Reply("readback correct. Stand by for ground.");
            }
            return Reply($"read back cleared to {plan.Arrival}, via flight planned route.");
        }
        return Reply("say again. Verfügbar sind radio check, request IFR clearance und request weather.");
    }

    private static string Phonetic(string code)
    {
        string[] alphabet = ["alpha", "bravo", "charlie", "delta", "echo", "foxtrot", "golf", "hotel", "india",
            "juliet", "kilo", "lima", "mike", "november", "oscar", "papa", "quebec", "romeo", "sierra",
            "tango", "uniform", "victor", "whiskey", "x ray", "yankee", "zulu"];
        return string.Join(" ", code.Select(letter => letter is >= 'A' and <= 'Z'
            ? alphabet[letter - 'A'] : letter.ToString()));
    }
}


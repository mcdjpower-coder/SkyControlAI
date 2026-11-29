namespace SkyControl;

/// <summary>Wer spricht: die Purserette (Kabine) oder der Erste Offizier (Cockpit / Durchsage).</summary>
public enum CrewVoice { Purser, FirstOfficer }

public enum CrewLanguage { English, German }

public enum BoardingState { NotStarted, Boarding, Complete }

/// <param name="CabinAddress">true = Durchsage an die Passagiere, false = Cockpit-Callout.</param>
public sealed record CrewAnnouncement(CrewVoice Speaker, string Text, bool CabinAddress = true);

/// <summary>
/// Boarding-Ablauf, Kabinenansagen und Callouts des Ersten Offiziers.
/// Reine Logik ohne Windows-Abhängigkeit: Der Aufrufer übergibt Zeit, Flugsituation und Position
/// und erhält die jeweils neu fälligen Ansagen (jede Ansage kommt pro Flug genau einmal).
/// Es werden nur Daten ausgewertet, die SkyControl heute schon aus dem Simulator liest
/// (Position, Höhe, Bodengeschwindigkeit, Flugphase). Callouts, die Fahrwerk, IAS oder
/// Steig-/Sinkrate brauchen (V1, Rotate, Positive Rate), sind bewusst noch nicht enthalten.
/// </summary>
public sealed class CrewSession
{
    private readonly AirportDirectory? airports;
    private readonly HashSet<string> sent = [];
    private readonly List<CrewAnnouncement> pending = [];
    private FlightPlan? plan;
    private DateTimeOffset boardingStart;
    private TimeSpan boardingDuration = TimeSpan.FromMinutes(10);
    private double? lastAltitude, lastAboveDestination;

    public CrewSession(AirportDirectory? airports = null) => this.airports = airports;

    public BoardingState Boarding { get; private set; }
    public CrewLanguage Language { get; set; }

    /// <summary>Optional: Passagierzahl für die Ansage nach dem Boarding.</summary>
    public int? Passengers { get; set; }

    public TimeSpan BoardingDuration
    {
        get => boardingDuration;
        set => boardingDuration = value < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : value;
    }

    /// <summary>Fortschritt des Boardings von 0 bis 1.</summary>
    public double BoardingProgress(DateTimeOffset now) => Boarding switch
    {
        BoardingState.Complete => 1,
        BoardingState.Boarding => Math.Clamp((now - boardingStart) / boardingDuration, 0, 1),
        _ => 0
    };

    public void Reset()
    {
        sent.Clear();
        pending.Clear();
        Boarding = BoardingState.NotStarted;
        lastAltitude = lastAboveDestination = null;
    }

    /// <summary>Setzt den Flugplan. Ein anderer Flug startet die Crew-Abläufe neu.</summary>
    public void SetPlan(FlightPlan flightPlan)
    {
        bool same = plan is not null && plan.Departure == flightPlan.Departure &&
            plan.Arrival == flightPlan.Arrival && plan.Callsign == flightPlan.Callsign;
        plan = flightPlan;
        if (!same) Reset();
    }

    /// <summary>Startet das Boarding. Nur am Abflughafen im Stand möglich. Die Ansage kommt mit dem nächsten Update.</summary>
    public bool StartBoarding(DateTimeOffset now, FlightSituation situation)
    {
        if (plan is null || Boarding != BoardingState.NotStarted ||
            situation.Stage != FlightStage.Parked || situation.DepartureDistance is not <= 5) return false;
        Boarding = BoardingState.Boarding;
        boardingStart = now;
        sent.Add("boarding-start");
        pending.Add(new(CrewVoice.Purser, T(
            $"Good day. Boarding for flight {plan.Callsign} to {Name(plan.Arrival)} has begun. Cabin crew, please welcome our passengers aboard.",
            $"Guten Tag. Das Boarding für Flug {plan.Callsign} nach {Name(plan.Arrival)} hat begonnen. Kabinenpersonal, bitte begrüßen Sie unsere Fluggäste an Bord.")));
        return true;
    }

    public IReadOnlyList<CrewAnnouncement> Update(DateTimeOffset now, FlightSituation situation, AircraftPosition? position)
    {
        var due = new List<CrewAnnouncement>(pending);
        pending.Clear();
        if (plan is null || position?.Motion is not { } motion) return due;

        void Say(string key, CrewVoice who, string text, bool cabin = true)
        {
            if (sent.Add(key)) due.Add(new CrewAnnouncement(who, text, cabin));
        }

        string from = Name(plan.Departure), to = Name(plan.Arrival);
        double destinationElevation = airports?.Find(plan.Arrival)?.ElevationFeet ?? 0;
        double altitude = position.AltitudeFeet;
        double above = altitude - destinationElevation;

        if (Boarding == BoardingState.Boarding && now - boardingStart >= BoardingDuration)
        {
            Boarding = BoardingState.Complete;
            string count = Passengers is > 0 ? T($" with {Passengers} passengers on board", $", {Passengers} Fluggäste an Bord") : "";
            Say("boarding-complete", CrewVoice.Purser, T(
                $"Boarding is complete{count}. Cabin crew, close the doors.",
                $"Das Boarding ist abgeschlossen{count}. Kabinenpersonal, bitte die Türen schließen."));
        }

        bool atDeparture = situation.DepartureDistance is <= 5;
        if (motion.OnGround && atDeparture && situation.Stage == FlightStage.GroundRoll && !sent.Contains("lifted-off"))
        {
            // Wer ohne Boarding losrollt, hat das Boarding übersprungen: es wird nicht mehr nachgeholt.
            if (Boarding == BoardingState.Boarding) { Boarding = BoardingState.Complete; sent.Add("boarding-complete"); }
            Say("doors", CrewVoice.Purser, T("Cabin crew, doors to automatic and cross-check.",
                "Kabinenpersonal, Türen auf Automatik und Gegenkontrolle."));
            Say("welcome", CrewVoice.Purser, T(
                $"Ladies and gentlemen, welcome aboard flight {plan.Callsign} from {from} to {to}. Please take your seats, fasten your seat belts and switch your mobile devices to flight mode.",
                $"Meine Damen und Herren, herzlich willkommen an Bord von Flug {plan.Callsign} von {from} nach {to}. Bitte nehmen Sie Ihre Plätze ein, schnallen Sie sich an und schalten Sie Ihre Mobilgeräte in den Flugmodus."));
            Say("safety", CrewVoice.Purser, T(
                "For your safety, please follow the safety demonstration of our cabin crew and read the safety card in your seat pocket. The nearest exit may be behind you.",
                "Zu Ihrer Sicherheit beachten Sie bitte die Sicherheitsvorführung unserer Kabinenbesatzung und lesen Sie die Sicherheitskarte in der Sitztasche vor Ihnen. Der nächste Notausgang kann hinter Ihnen liegen."));
            if (motion.GroundSpeedKt <= 18 && situation.SuggestedRunway is { } runway &&
                AirportDirectory.DistanceNm(position.Latitude, position.Longitude, runway.Latitude, runway.Longitude) <= 0.8)
                Say("takeoff-prep", CrewVoice.Purser, T("Cabin crew, prepare for takeoff.",
                    "Kabinenpersonal, bitte machen Sie sich bereit für den Start."));
        }

        if (!motion.OnGround)
        {
            sent.Add("lifted-off");
            if (lastAltitude is { } before)
            {
                if (before < 10000 && altitude >= 10000)
                {
                    Say("fo-10k-up", CrewVoice.FirstOfficer, T("Ten thousand.", "Zehntausend."), cabin: false);
                    if (situation.ArrivalDistance is > 80)
                        Say("service", CrewVoice.Purser, T("Cabin crew, you may begin the service.",
                            "Kabinenpersonal, Sie können mit dem Service beginnen."));
                }
                if (before >= 10000 && altitude < 10000)
                    Say("fo-10k-down", CrewVoice.FirstOfficer, T("Ten thousand.", "Zehntausend."), cabin: false);
            }

            if (situation.Stage == FlightStage.EnRoute && altitude >= 18000)
                Say("cruise-pa", CrewVoice.FirstOfficer, CruiseAnnouncement(to, situation.ArrivalDistance, motion.GroundSpeedKt));

            if (situation.Stage == FlightStage.Arrival)
            {
                Say("descent-pa", CrewVoice.FirstOfficer, T(
                    $"Ladies and gentlemen, we have begun our approach into {to}. Please return to your seats, fasten your seat belts, stow your tray tables and bring your seat backs upright.",
                    $"Meine Damen und Herren, wir haben den Anflug auf {to} begonnen. Bitte begeben Sie sich auf Ihre Plätze, schnallen Sie sich an, klappen Sie die Tische hoch und stellen Sie die Rückenlehnen aufrecht."));
                Say("cabin-landing", CrewVoice.Purser, T("Cabin crew, prepare the cabin for landing.",
                    "Kabinenpersonal, bitte bereiten Sie die Kabine auf die Landung vor."));
                if (lastAboveDestination is { } previous)
                {
                    if (previous > 1000 && above <= 1000)
                        Say("fo-1000", CrewVoice.FirstOfficer, T("One thousand.", "Eintausend."), cabin: false);
                    if (previous > 500 && above <= 500)
                        Say("fo-500", CrewVoice.FirstOfficer, T("Five hundred.", "Fünfhundert."), cabin: false);
                }
                if (above > 2500)
                {
                    // Durchstarten: Callouts für den nächsten Anflug wieder scharf schalten.
                    sent.Remove("fo-1000");
                    sent.Remove("fo-500");
                }
            }
        }

        if (motion.OnGround && situation.Stage == FlightStage.Arrived)
        {
            Say("arrival-pa", CrewVoice.Purser, T(
                $"Ladies and gentlemen, welcome to {to}. Please remain seated with your seat belts fastened until the aircraft has come to a complete stop at the stand and the seat belt sign has been switched off.",
                $"Meine Damen und Herren, willkommen in {to}. Bitte bleiben Sie angeschnallt auf Ihren Plätzen, bis das Flugzeug am Stand vollständig zum Stehen gekommen und das Anschnallzeichen erloschen ist."));
            if (motion.GroundSpeedKt < 1)
            {
                Say("doors-disarm", CrewVoice.Purser, T("Cabin crew, disarm doors and cross-check.",
                    "Kabinenpersonal, Türen entsichern und Gegenkontrolle."));
                Say("disembark", CrewVoice.Purser, T(
                    "Ladies and gentlemen, thank you for flying with us. You may now disembark. Please take all your belongings with you. We hope to see you again soon.",
                    "Meine Damen und Herren, vielen Dank, dass Sie mit uns geflogen sind. Sie können jetzt aussteigen. Bitte nehmen Sie alle Ihre Gepäckstücke mit. Wir würden uns freuen, Sie bald wieder an Bord zu begrüßen."));
            }
        }

        lastAltitude = motion.OnGround ? null : altitude;
        lastAboveDestination = motion.OnGround ? null : above;
        return due;
    }

    private string CruiseAnnouncement(string destination, double? distanceNm, double groundSpeedKt)
    {
        string distance = "", time = "";
        if (distanceNm is > 0)
        {
            double miles = distanceNm.Value >= 100 ? Math.Round(distanceNm.Value / 10) * 10 : Math.Round(distanceNm.Value);
            if (groundSpeedKt >= 100)
            {
                double minutes = Math.Max(5, Math.Round(distanceNm.Value / groundSpeedKt * 60 / 5) * 5);
                time = T($", with a remaining flight time of about {minutes:0} minutes",
                    $", die verbleibende Flugzeit beträgt etwa {minutes:0} Minuten");
            }
            distance = T($" We are about {miles:0} nautical miles from {destination}{time}.",
                $" Bis {destination} sind es noch etwa {miles:0} Seemeilen{time}.");
        }
        return T(
            $"Ladies and gentlemen, this is your first officer speaking. We have reached our cruising altitude.{distance} Please enjoy the flight.",
            $"Meine Damen und Herren, hier spricht Ihr Erster Offizier. Wir haben unsere Reiseflughöhe erreicht.{distance} Wir wünschen Ihnen einen angenehmen Flug.");
    }

    private string Name(string code) =>
        airports?.Find(code)?.Name is { Length: > 0 } name ? name : code;

    private string T(string english, string german) => Language == CrewLanguage.German ? german : english;
}

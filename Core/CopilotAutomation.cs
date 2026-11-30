namespace SkyControl;

/// <summary>
/// Der Copilot erledigt den Funkverkehr von selbst: Wetter, Freigabe, Pushback, Rollen, Rollhalt, Startbereitschaft,
/// Erstkontakt, Sinkflug, Anflug, Final und Piste verlassen. Er ruft zur passenden Zeit, mit Reaktionsverzögerung
/// und Abstand zwischen zwei Rufen, und jeden Ruf nur einmal.
/// </summary>
public sealed class CopilotAutomation
{
    private readonly Dictionary<CopilotAction, DateTimeOffset> dueSince = [];
    private readonly HashSet<CopilotAction> done = [];
    private DateTimeOffset? lastCallAt, stationarySince, airborneSince;
    private bool moved;

    /// <summary>Reaktionszeit, bevor der Copilot einen fälligen Ruf absetzt.</summary>
    public TimeSpan Delay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Mindestabstand zwischen zwei Rufen, damit der ATC antworten kann.</summary>
    public TimeSpan MinimumGap { get; set; } = TimeSpan.FromSeconds(8);

    public void Reset()
    {
        dueSince.Clear();
        done.Clear();
        lastCallAt = stationarySince = airborneSince = null;
        moved = false;
    }

    /// <param name="readyToDepart">false, solange das Boarding läuft: dann ruft der Copilot den Pushback noch nicht.</param>
    public CopilotAction? Next(RadioSession session, AircraftPosition? position, DateTimeOffset now, bool readyToDepart = true)
    {
        if (session.Phase == RadioPhase.WaitingForPlan || position?.Motion is not { } motion)
        {
            stationarySince = airborneSince = null;
            return null;
        }
        if (motion.OnGround && motion.GroundSpeedKt < 1) stationarySince ??= now; else stationarySince = null;
        if (!motion.OnGround) airborneSince ??= now; else airborneSince = null;
        if (motion.OnGround && motion.GroundSpeedKt > 2) moved = true;
        double stationary = stationarySince is { } still ? (now - still).TotalSeconds : 0;
        double airborne = airborneSince is { } up ? (now - up).TotalSeconds : 0;

        var state = session.Situation;
        var available = session.OperationalActions.ToHashSet();
        var candidates = new List<CopilotAction>();
        if (!motion.OnGround)
        {
            if (session.NextAirborneCall is { } next)
            {
                bool contact = next is CopilotAction.DepartureContact or CopilotAction.CenterContact;
                if (contact ? airborne >= 25 : next is CopilotAction.Descent or CopilotAction.Approach or CopilotAction.Landing)
                    candidates.Add(next);
            }
            if (state.Stage == FlightStage.EnRoute && state.ArrivalDistance is <= 120) candidates.Add(CopilotAction.ArrivalWeather);
        }
        else if (state.Stage is FlightStage.Parked or FlightStage.GroundRoll && state.DepartureDistance is <= 5)
        {
            if (state.Stage == FlightStage.Parked && !session.DepartureCleared && !moved) candidates.Add(CopilotAction.DepartureWeather);
            if (!session.DepartureCleared)
            {
                if (session.Rules == FlightRules.Ifr)
                    candidates.Add(session.Phase == RadioPhase.Readback ? CopilotAction.IfrReadback : CopilotAction.IfrClearance);
                else
                    candidates.Add(done.Contains(CopilotAction.VfrDeparture) ? CopilotAction.VfrIntentions : CopilotAction.VfrDeparture);
            }
            else
            {
                if (available.Contains(CopilotAction.Pushback) && readyToDepart && state.Stage == FlightStage.Parked && !moved) candidates.Add(CopilotAction.Pushback);
                if (available.Contains(CopilotAction.Taxi) && state.Stage == FlightStage.GroundRoll) candidates.Add(CopilotAction.Taxi);
                if (moved && available.Contains(CopilotAction.HoldingShort)) candidates.Add(CopilotAction.HoldingShort);
                if (moved && available.Contains(CopilotAction.Takeoff) && stationary >= 8) candidates.Add(CopilotAction.Takeoff);
            }
        }
        else if (state.Stage == FlightStage.Arrived && available.Contains(CopilotAction.RunwayVacated) && motion.GroundSpeedKt <= 25)
            candidates.Add(CopilotAction.RunwayVacated);

        foreach (var stale in dueSince.Keys.Where(action => !candidates.Contains(action)).ToList()) dueSince.Remove(stale);
        done.RemoveWhere(action => !candidates.Contains(action) && action != CopilotAction.VfrDeparture);
        if (state.Stage != FlightStage.Parked || session.DepartureCleared) done.Remove(CopilotAction.VfrDeparture);

        bool gapElapsed = lastCallAt is not { } last || now - last >= MinimumGap;
        CopilotAction? chosen = null;
        foreach (var action in candidates)
        {
            if (done.Contains(action)) continue;
            if (!dueSince.TryGetValue(action, out var since)) dueSince[action] = since = now;
            if (chosen is null && gapElapsed && now - since >= Delay) chosen = action;
        }
        if (chosen is not { } call) return null;
        done.Add(call);
        dueSince.Remove(call);
        lastCallAt = now;
        return call;
    }
}

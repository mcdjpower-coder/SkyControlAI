using SkyControl;

internal static class AtcInitiativeTests
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    private static readonly DateTimeOffset Start = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset At(double seconds) => Start.AddSeconds(seconds);

    private static AircraftPosition Pos(double lat, double lon, double altitude, bool ground, double speed)
        => new(lat, lon, altitude, new AircraftMotion(ground, speed, 250, 250, 10));

    private static RadioReply Send(RadioSession session, CopilotAction action) => session.Receive(session.CopilotTransmission(action)!);

    public static void Run(AirportDirectory directory)
    {
        var eddb = directory.Find("EDDB")!;
        var eddf = directory.Find("EDDF")!;
        var ifr = new FlightPlan("EDDB", "EDDF", "DLH300", "DCT");
        AircraftPosition Stand() => Pos(eddb.Latitude, eddb.Longitude, eddb.ElevationFeet, true, 0);

        var gate = new RadioSession(directory);
        gate.SetPlan(ifr, FlightRules.Ifr);
        var falseAirborne = Stand() with { AltitudeFeet = eddb.ElevationFeet + 20,
            Motion = new AircraftMotion(false, 0, 250, 250, 10) };
        gate.UpdateAircraft(falseAirborne);
        Check(gate.NextAirborneCall is null && gate.TakeInitiative(At(0)) is null &&
            gate.TakeInitiative(At(35)) is null, "Low and stationary telemetry at the gate cannot start center contact");

        // ---- ATC meldet sich von selbst, ohne dass der Pilot anfragt ----
        var session = new RadioSession(directory);
        session.SetPlan(ifr, FlightRules.Ifr);
        session.UpdateAircraft(Stand());
        Check(session.TakeInitiative(At(0)) is null, "ATC waits a moment before the first information");
        var info = session.TakeInitiative(At(3));
        Check(info is { Controller: "EDDB Delivery" } && info.Message.Contains("wind 250 at 10 knots") &&
            info.Message.Contains("in use") && info.Message.Contains("Request IFR clearance"), "ATC volunteers wind and runway at the stand");
        Check(!session.SetPlan(new FlightPlan("EDDB", "EDDF", "DLH300", "DCT", cruiseAltitudeFeet: 23000), FlightRules.Ifr) &&
            session.TakeInitiative(At(30)) is null, "Refreshing the same flight does not repeat the Delivery broadcast");

        session.Receive("request IFR clearance");
        session.Receive("cleared to EDDF as filed, DLH300");
        Check(session.Phase == RadioPhase.ClearanceAcknowledged, "IFR clearance acknowledged by the pilot");
        Check(session.TakeInitiative(At(39), readyForPushback: false) is null, "ATC waits for boarding and ground services");
        Check(session.TakeInitiative(At(40)) is null, "ATC gives the crew time to ask for pushback first");
        var push = session.TakeInitiative(At(54));
        Check(push is { Controller: "EDDB Ground" } && push.Message.Contains("pushback and start-up approved") &&
            !session.OperationalActions.Contains(CopilotAction.Pushback), "ATC approves pushback on its own");

        session.UpdateAircraft(Pos(eddb.Latitude + 0.003, eddb.Longitude, eddb.ElevationFeet, true, 8));
        Check(session.TakeInitiative(At(60)) is null, "Taxi instruction needs the aircraft to move");
        var runway = session.Situation.SuggestedRunway!;
        var taxi = session.TakeInitiative(At(65));
        Check(taxi is { Controller: "EDDB Ground" } && taxi.Message.Contains($"taxi to runway {runway.Designator}") && taxi.Message.Contains("hold short"),
            "ATC gives taxi instructions once the aircraft rolls");

        session.UpdateAircraft(Pos(runway.Latitude + 0.008, runway.Longitude, eddb.ElevationFeet, true, 0));
        Check(!session.OperationalActions.Contains(CopilotAction.HoldingShort) &&
            !session.OperationalActions.Contains(CopilotAction.Takeoff) &&
            !session.OperationalActions.Contains(CopilotAction.Taxi),
            "A stand near the runway cannot trigger hold short or takeoff, and taxi is issued once");

        session.UpdateAircraft(Pos(runway.Latitude, runway.Longitude, eddb.ElevationFeet, true, 5));
        session.TakeInitiative(At(70));
        var hold = session.TakeInitiative(At(72));
        Check(hold is not null && hold.Message.Contains($"hold short runway {runway.Designator}"), "ATC tells the aircraft to hold short at the runway");

        session.UpdateAircraft(Pos(runway.Latitude, runway.Longitude, eddb.ElevationFeet, true, 0));
        Check(session.TakeInitiative(At(75)) is null && session.TakeInitiative(At(80)) is null, "No takeoff clearance before the aircraft has waited");
        Check(session.TakeInitiative(At(88)) is null && !session.OperationalActions.Contains(CopilotAction.Takeoff),
            "ATC hold-short instruction alone cannot authorize takeoff");
        Send(session, CopilotAction.HoldingShort);
        Check(session.TakeInitiative(At(90)) is null, "Confirmed hold short still waits for a ready report");
        var takeoff = Send(session, CopilotAction.Takeoff);
        Check(takeoff is { Controller: "EDDB Tower" } && takeoff.Message.Contains("cleared for takeoff") && session.TakeoffCleared,
            "ATC clears takeoff after the pilot reports ready");

        session.UpdateAircraft(Pos(eddb.Latitude, eddb.Longitude, 1500, false, 160));
        Check(session.TakeInitiative(At(95)) is null && session.TakeInitiative(At(110)) is null, "Radar contact waits until the aircraft is airborne for a while");
        session.TakeInitiative(At(116));
        var radar = session.TakeInitiative(At(118));
        Check(radar is { Controller: "EDDB Departure" } && radar.Message.Contains("radar contact, altitude 1500 feet"), "ATC establishes radar contact after takeoff");

        Check(radar!.Message.Contains("climb and maintain 5000 feet") &&
            session.Receive("climb and maintain 6000 feet").Message.Contains("negative") &&
            session.AltitudeReadback is not null &&
            Send(session, CopilotAction.AltitudeReadback).Message.Contains("readback correct") &&
            session.AltitudeReadback is null, "Departure gives a concrete climb clearance and corrects a wrong readback");

        session.UpdateAircraft(Pos(eddf.Latitude + 90 / 60.0, eddf.Longitude, 35000, false, 450));
        session.TakeInitiative(At(130));
        var descent = session.TakeInitiative(At(144));
        Check(descent is not null && descent.Message.Contains("descend and maintain 5000 feet"),
            "ATC gives the descent clearance near the destination");

        session.UpdateAircraft(Pos(eddf.Latitude + 20 / 60.0, eddf.Longitude, 7000, false, 250));
        session.TakeInitiative(At(150));
        var approach = session.TakeInitiative(At(164));
        Check(approach is { Controller: "EDDF Approach" } && approach.Message.Contains("radar contact") && !approach.Message.Contains("Expect runway"),
            "Approach makes radar contact before the runway is known");

        session.UpdateAircraft(Pos(eddf.Latitude + 0.05, eddf.Longitude, eddf.ElevationFeet + 3000, false, 200));
        var assigned = session.Situation.SuggestedRunway;
        Check(assigned is not null, "Runway becomes known close to the airport");
        session.TakeInitiative(At(170));
        var runwayInfo = session.TakeInitiative(At(172));
        Check(runwayInfo is not null && runwayInfo.Message.Contains($"expect runway {assigned!.Designator}"), "Approach announces the expected runway once it is known");

        session.UpdateAircraft(Pos(assigned!.Latitude, assigned.Longitude, eddf.ElevationFeet + 1500, false, 140));
        var landing = session.TakeInitiative(At(180));
        Check(landing is { Controller: "EDDF Tower" } && landing.Message.Contains("cleared to land"), "ATC gives the landing clearance on final");

        session.Receive("going around DLH300");
        session.TakeInitiative(At(190));
        var second = session.TakeInitiative(At(204));
        Check(second is { Controller: "EDDF Approach" }, "After a go-around the ATC starts a new approach by itself");
        session.TakeInitiative(At(210));
        var again = session.TakeInitiative(At(213));
        Check(again is not null && again.Message.Contains("cleared to land"), "After a go-around the landing clearance is given again");

        session.UpdateAircraft(Pos(eddf.Latitude, eddf.Longitude, eddf.ElevationFeet, true, 20));
        session.TakeInitiative(At(220));
        var vacated = session.TakeInitiative(At(223));
        Check(vacated is { Controller: "EDDF Ground" } && vacated.Message.Contains("Vacate the runway"), "ATC releases the runway after the landing roll");
        Check(session.TakeInitiative(At(300)) is null, "ATC has nothing more to add after landing");

        // ---- Copilot erledigt den Funk von selbst ----
        var auto = new CopilotAutomation();
        var crewSession = new RadioSession(directory);
        crewSession.SetPlan(ifr, FlightRules.Ifr);
        crewSession.UpdateAircraft(Stand());
        Check(auto.Next(crewSession, Stand(), At(0)) is null, "Copilot reacts after a short delay");
        Check(auto.Next(crewSession, Stand(), At(5)) == CopilotAction.DepartureWeather, "Copilot asks for the departure weather first");
        Check(auto.Next(crewSession, Stand(), At(6)) is null, "Copilot keeps a gap between two calls");
        var amended = new FlightPlan("EDDB", "EDDF", "DLH300", "DCT", "24L", "25L", cruiseAltitudeFeet: 24000);
        Check(!crewSession.SetPlan(amended, FlightRules.Ifr) &&
            auto.Next(crewSession, Stand(), At(7)) is null, "Late runway and altitude data do not restart the automatic weather call");
        auto.Next(crewSession, Stand(), At(12));
        Check(auto.Next(crewSession, Stand(), At(13)) == CopilotAction.IfrClearance, "Copilot requests the IFR clearance");
        Send(crewSession, CopilotAction.IfrClearance);
        auto.Next(crewSession, Stand(), At(14));
        Check(auto.Next(crewSession, Stand(), At(21)) == CopilotAction.IfrReadback, "Copilot reads the clearance back");
        Send(crewSession, CopilotAction.IfrReadback);
        Check(auto.Next(crewSession, Stand(), At(30), readyToDepart: false) is null, "Copilot waits with pushback while boarding runs");
        auto.Next(crewSession, Stand(), At(31));
        Check(auto.Next(crewSession, Stand(), At(36)) == CopilotAction.Pushback, "Copilot requests pushback once boarding is done");
        Send(crewSession, CopilotAction.Pushback);
        Check(!crewSession.SetPlan(new FlightPlan("EDDB", "EDDF", "DLH300", "dct", "24L"), FlightRules.Ifr) &&
            crewSession.DepartureCleared && !crewSession.OperationalActions.Contains(CopilotAction.Pushback) &&
            auto.Next(crewSession, Stand(), At(38)) is null,
            "Reapplying the same flight keeps clearance, completed pushback and automatic call history");

        var rolling = Pos(eddb.Latitude + 0.003, eddb.Longitude, eddb.ElevationFeet, true, 8);
        crewSession.UpdateAircraft(rolling);
        auto.Next(crewSession, rolling, At(40));
        Check(auto.Next(crewSession, rolling, At(45)) == CopilotAction.Taxi, "Copilot requests taxi when the aircraft rolls");
        Send(crewSession, CopilotAction.Taxi);

        var crewRunway = crewSession.Situation.SuggestedRunway!;
        var atHold = Pos(crewRunway.Latitude, crewRunway.Longitude, eddb.ElevationFeet, true, 5);
        crewSession.UpdateAircraft(atHold);
        auto.Next(crewSession, atHold, At(50));
        Check(auto.Next(crewSession, atHold, At(55)) is null, "Copilot waits for the pilot to confirm the hold-short point");

        var waiting = Pos(crewRunway.Latitude, crewRunway.Longitude, eddb.ElevationFeet, true, 0);
        crewSession.UpdateAircraft(waiting);
        auto.Next(crewSession, waiting, At(60));
        Check(auto.Next(crewSession, waiting, At(64)) is null, "Copilot is not ready for departure right away");
        auto.Next(crewSession, waiting, At(68));
        Send(crewSession, CopilotAction.HoldingShort);
        Check(auto.Next(crewSession, waiting, At(73)) is null, "Copilot does not report ready without the pilot");
        Send(crewSession, CopilotAction.Takeoff);

        var climbing = Pos(eddb.Latitude, eddb.Longitude, 1500, false, 160);
        crewSession.UpdateAircraft(climbing);
        auto.Next(crewSession, climbing, At(80));
        Check(auto.Next(crewSession, climbing, At(100)) is null, "Copilot waits before checking in with departure");
        auto.Next(crewSession, climbing, At(105));
        Check(auto.Next(crewSession, climbing, At(110)) == CopilotAction.DepartureContact, "Copilot checks in with departure");
        Send(crewSession, CopilotAction.DepartureContact);

        var farOut = Pos(eddf.Latitude + 110 / 60.0, eddf.Longitude, 35000, false, 450);
        crewSession.UpdateAircraft(farOut);
        auto.Next(crewSession, farOut, At(120));
        Check(auto.Next(crewSession, farOut, At(126)) == CopilotAction.ArrivalWeather, "Copilot asks for the destination weather on the way");
        var nearDescent = Pos(eddf.Latitude + 90 / 60.0, eddf.Longitude, 35000, false, 450);
        crewSession.UpdateAircraft(nearDescent);
        auto.Next(crewSession, nearDescent, At(130));
        Check(auto.Next(crewSession, nearDescent, At(136)) == CopilotAction.Descent, "Copilot requests the descent");
        Send(crewSession, CopilotAction.Descent);
        var inbound = Pos(eddf.Latitude + 20 / 60.0, eddf.Longitude, 7000, false, 250);
        crewSession.UpdateAircraft(inbound);
        auto.Next(crewSession, inbound, At(140));
        Check(auto.Next(crewSession, inbound, At(146)) == CopilotAction.Approach, "Copilot contacts approach");
        Send(crewSession, CopilotAction.Approach);
        var nearField = Pos(eddf.Latitude + 0.05, eddf.Longitude, eddf.ElevationFeet + 3000, false, 200);
        crewSession.UpdateAircraft(nearField);
        var arrivalRunway = crewSession.Situation.SuggestedRunway!;
        var final = Pos(arrivalRunway.Latitude, arrivalRunway.Longitude, eddf.ElevationFeet + 1500, false, 140);
        crewSession.UpdateAircraft(final);
        auto.Next(crewSession, final, At(150));
        Check(auto.Next(crewSession, final, At(156)) == CopilotAction.Landing, "Copilot calls final with the runway in sight");
        Send(crewSession, CopilotAction.Landing);
        var rollout = Pos(eddf.Latitude, eddf.Longitude, eddf.ElevationFeet, true, 20);
        crewSession.UpdateAircraft(rollout);
        auto.Next(crewSession, rollout, At(160));
        Check(auto.Next(crewSession, rollout, At(166)) == CopilotAction.RunwayVacated, "Copilot reports the runway vacated");

        var visual = new RadioSession(directory);
        visual.SetPlan(ifr, FlightRules.Vfr);
        visual.UpdateAircraft(Stand());
        var visualAuto = new CopilotAutomation();
        visualAuto.Next(visual, Stand(), At(0));
        visualAuto.Next(visual, Stand(), At(5));
        visualAuto.Next(visual, Stand(), At(12));
        Check(visualAuto.Next(visual, Stand(), At(13)) == CopilotAction.VfrDeparture, "Copilot requests the VFR departure");
        Send(visual, CopilotAction.VfrDeparture);
        visualAuto.Next(visual, Stand(), At(14));
        Check(visualAuto.Next(visual, Stand(), At(21)) == CopilotAction.VfrIntentions &&
            visual.CopilotTransmission(CopilotAction.VfrIntentions)!.Contains("departing west"), "Copilot states the VFR departure direction towards the destination");
        Send(visual, CopilotAction.VfrIntentions);
        Check(visual.DepartureCleared, "VFR departure is acknowledged after the intentions");

        // ---- Copilot schaltet die Lichter ----
        var lights = new CopilotLights();
        FlightSituation Situation(FlightStage stage, double? dep, double? arr) => new(stage, dep, arr, null, null);
        Check(lights.Update(Situation(FlightStage.Parked, 0.1, 230), Stand(), false, false, At(0)) is null, "Lights: first sample only sets the baseline");
        Check(lights.Update(Situation(FlightStage.Parked, 0.1, 230), Stand(), true, false, At(1)) is { Beacon: true, Taxi: true, Landing: false },
            "Lights: beacon and taxi light once cleared to leave the stand");
        Check(lights.Update(Situation(FlightStage.GroundRoll, 0.5, 230), Pos(eddb.Latitude, eddb.Longitude, 150, true, 10), true, true, At(2)) is { Strobe: true, Landing: true, Taxi: false },
            "Lights: strobes and landing light for takeoff, taxi light off");
        Check(lights.Update(Situation(FlightStage.EnRoute, 5, 220), Pos(51, 12, 5000, false, 250), true, true, At(3)) is null, "Lights: no change while the setting stays the same");
        Check(lights.Update(Situation(FlightStage.EnRoute, 60, 170), Pos(51, 11, 12000, false, 300), true, true, At(4)) is { Landing: false, Strobe: true },
            "Lights: landing light off above 10 000 ft");
        Check(lights.Update(Situation(FlightStage.Arrival, 200, 20), Pos(50.2, 8.6, 9000, false, 250), true, true, At(5)) is { Landing: true },
            "Lights: landing light on again below 10 000 ft");
        Check(lights.Update(Situation(FlightStage.Arrived, 230, 0.2), Pos(50.03, 8.57, 364, true, 15), true, true, At(6)) is { Taxi: true, Strobe: false, Landing: false },
            "Lights: after the landing roll, taxi light instead of landing light");
        lights.Update(Situation(FlightStage.Arrived, 230, 0.1), Pos(50.03, 8.57, 364, true, 0), true, true, At(10));
        Check(lights.Update(Situation(FlightStage.Arrived, 230, 0.1), Pos(50.03, 8.57, 364, true, 0), true, true, At(60)) is { Beacon: false, Taxi: false },
            "Lights: beacon off after standing at the gate for a while");
    }
}

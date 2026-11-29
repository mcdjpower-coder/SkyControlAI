using SkyControl;

internal static class CrewTests
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    private static FlightSituation Sit(FlightStage stage, double? departure = null, double? arrival = null, RunwayEnd? runway = null)
        => new(stage, departure, arrival, null, runway);

    private static AircraftPosition Pos(double altitude, bool onGround, double speed)
        => new(52, 13, altitude, new AircraftMotion(onGround, speed, 70, 0, 0));

    private static bool Has(IReadOnlyList<CrewAnnouncement> list, string text)
        => list.Any(item => item.Text.Contains(text, StringComparison.Ordinal));

    public static void Run()
    {
        var plan = new FlightPlan("EDDB", "EDDF", "DLH300", "DCT");
        var t0 = new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

        var crew = new CrewSession { Passengers = 120 };
        Check(crew.Update(t0, Sit(FlightStage.Parked, 0.1), Pos(150, true, 0)).Count == 0, "Crew stays silent without a plan");
        crew.SetPlan(plan);
        Check(!crew.StartBoarding(t0, Sit(FlightStage.EnRoute, 200, 300)), "Boarding cannot start away from the departure airport");
        Check(crew.StartBoarding(t0, Sit(FlightStage.Parked, 0.1)) && !crew.StartBoarding(t0, Sit(FlightStage.Parked, 0.1)),
            "Boarding starts once at the departure stand");
        var started = crew.Update(t0, Sit(FlightStage.Parked, 0.1), Pos(150, true, 0));
        Check(started.Count == 1 && started[0].Speaker == CrewVoice.Purser && Has(started, "DLH300") && Has(started, "has begun"),
            "Boarding start is announced by the purser");
        Check(crew.Update(t0.AddMinutes(5), Sit(FlightStage.Parked, 0.1), Pos(150, true, 0)).Count == 0, "Boarding runs silently until it completes");
        Check(Math.Abs(crew.BoardingProgress(t0.AddMinutes(5)) - 0.5) < 1e-9, "Boarding progress follows the elapsed time");
        var complete = crew.Update(t0.AddMinutes(10), Sit(FlightStage.Parked, 0.1), Pos(150, true, 0));
        Check(crew.Boarding == BoardingState.Complete && Has(complete, "120 passengers"), "Boarding completes with the passenger count");

        var rollOne = crew.Update(t0.AddMinutes(12), Sit(FlightStage.GroundRoll, 0.2), Pos(150, true, 6));
        Check(Has(rollOne, "doors to automatic") && Has(rollOne, "welcome aboard flight DLH300 from EDDB to EDDF") && Has(rollOne, "safety demonstration"),
            "Taxi start brings door check, welcome and safety announcement");
        Check(crew.Update(t0.AddMinutes(13), Sit(FlightStage.GroundRoll, 0.3), Pos(150, true, 12)).Count == 0, "Ground announcements are not repeated");
        var runway = new RunwayEnd("25R", 52, 13, 250, 10000);
        Check(Has(crew.Update(t0.AddMinutes(14), Sit(FlightStage.GroundRoll, 0.4, null, runway), Pos(150, true, 5)), "prepare for takeoff"),
            "Crew prepares for takeoff at the runway");

        Check(crew.Update(t0.AddMinutes(15), Sit(FlightStage.EnRoute, 3, 300), Pos(9500, false, 250)).Count == 0, "No callout below ten thousand");
        var climb = crew.Update(t0.AddMinutes(16), Sit(FlightStage.EnRoute, 8, 295), Pos(10200, false, 280));
        Check(climb.Any(a => a.Speaker == CrewVoice.FirstOfficer && !a.CabinAddress && a.Text == "Ten thousand.") && Has(climb, "begin the service"),
            "Climbing through ten thousand: callout and service on a long flight");
        var cruise = crew.Update(t0.AddMinutes(30), Sit(FlightStage.EnRoute, 100, 303), Pos(35000, false, 450));
        Check(Has(cruise, "this is your first officer") && Has(cruise, "300 nautical miles") && Has(cruise, "about 40 minutes"),
            "Cruise announcement gives distance and remaining time");

        var approach = crew.Update(t0.AddMinutes(60), Sit(FlightStage.Arrival, 250, 20), Pos(8000, false, 250));
        Check(Has(approach, "begun our approach into EDDF") && Has(approach, "prepare the cabin for landing"), "Approach brings descent announcement and cabin preparation");
        crew.Update(t0.AddMinutes(61), Sit(FlightStage.Arrival, 250, 8), Pos(1500, false, 150));
        Check(crew.Update(t0.AddMinutes(62), Sit(FlightStage.Arrival, 250, 5), Pos(950, false, 140)).Any(a => a.Text == "One thousand."), "One thousand feet is called when crossed");
        Check(crew.Update(t0.AddMinutes(63), Sit(FlightStage.Arrival, 250, 3), Pos(480, false, 135)).Any(a => a.Text == "Five hundred."), "Five hundred feet is called when crossed");
        crew.Update(t0.AddMinutes(64), Sit(FlightStage.Arrival, 250, 3), Pos(3000, false, 180));
        crew.Update(t0.AddMinutes(65), Sit(FlightStage.Arrival, 250, 6), Pos(1100, false, 150));
        Check(crew.Update(t0.AddMinutes(66), Sit(FlightStage.Arrival, 250, 4), Pos(900, false, 140)).Any(a => a.Text == "One thousand."),
            "After a go-around the callouts are armed again");

        var arrived = crew.Update(t0.AddMinutes(70), Sit(FlightStage.Arrived, 250, 0.5), Pos(300, true, 15));
        Check(Has(arrived, "welcome to EDDF") && !Has(arrived, "disembark"), "Touchdown brings the arrival announcement only");
        var stand = crew.Update(t0.AddMinutes(75), Sit(FlightStage.Arrived, 250, 0.1), Pos(300, true, 0));
        Check(Has(stand, "disarm doors") && Has(stand, "disembark"), "At the stand: doors disarmed, passengers released");
        Check(crew.Update(t0.AddMinutes(76), Sit(FlightStage.Arrived, 250, 0.1), Pos(300, true, 0)).Count == 0, "Arrival announcements are not repeated");

        var german = new CrewSession { Language = CrewLanguage.German };
        german.SetPlan(plan);
        german.StartBoarding(t0, Sit(FlightStage.Parked, 0.1));
        Check(Has(german.Update(t0, Sit(FlightStage.Parked, 0.1), Pos(150, true, 0)), "Boarding für Flug DLH300"), "German announcements are available");

        crew.SetPlan(new FlightPlan("EDDB", "EDDF", "DLH300", "DCT"));
        Check(Has(crew.Update(t0, Sit(FlightStage.Arrived, 0, 0.1), Pos(300, true, 0)), "disarm") == false, "Same flight keeps its crew state");
        crew.SetPlan(new FlightPlan("EDDF", "EDDB", "DLH301", "DCT"));
        Check(crew.Boarding == BoardingState.NotStarted && crew.StartBoarding(t0, Sit(FlightStage.Parked, 0.1)), "A new flight resets the crew");
    }
}

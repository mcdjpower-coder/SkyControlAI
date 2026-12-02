using System.Buffers.Binary;
using System.Text;
using System.Xml;
using SkyControl;

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

static FlightPlan Parse(string xml) => SimBrief.Parse(new MemoryStream(Encoding.UTF8.GetBytes(xml)));

var manual = new FlightPlan(" eddb ", "eddf", "dlh300", " DCT ");
var taxiA = new GroundPoint(50.04, 8.585);
var taxiB = new GroundPoint(50.041, 8.585);
var taxiC = new GroundPoint(50.042, 8.585);
var taxiLong = new GroundPoint(50.041, 8.59);
var taxiFar = new GroundPoint(50.08, 8.65);
var taxiNetwork = new TaxiNetwork([[taxiA, taxiB, taxiC], [taxiA, taxiLong, taxiC], [taxiFar, new(50.081, 8.65)]]);
Check(taxiNetwork.FindPath(taxiA, taxiC).SequenceEqual([taxiA, taxiB, taxiC]), "Taxi planner follows the shortest connected rollways");
Check(taxiNetwork.FindPath(taxiA, taxiFar).Count == 0, "Taxi planner refuses disconnected ground routes");
using (var pilotsDocument = System.Text.Json.JsonDocument.Parse("""
    [{"callsign":"DLH901","latitude":50.1,"longitude":8.5,"altitude":3100,"name":"ignored"},
     {"callsign":"BAD1","latitude":91,"longitude":8.5,"altitude":3100}, null]
    """))
    Check(VatsimTraffic.ReadPilots(pilotsDocument.RootElement).SequenceEqual([new NetworkPilot("DLH901", 50.1, 8.5, 3100)]),
        "VATSIM layer keeps operational pilot fields and drops invalid targets");

var ownTraffic = new AircraftPosition(0, 0, 5000, new AircraftMotion(false, 180, 0, 0, 0));
Check(TrafficAdvisory.Find(ownTraffic, [new(1, 0, 0.05, 5500), new(2, 0.01, 0, 9000)]) is
    { Clock: 3, RelativeAltitude: 500, Target.Id: 1 }, "Traffic filters altitude and announces the relative clock position");
Check(TrafficAdvisory.Find(ownTraffic with { Motion = ownTraffic.Motion! with { OnGround = true } },
    [new(1, 0, 0.05, 5500)]) is null, "Traffic stays quiet on the ground");

var trafficPacket = new byte[72];
System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(trafficPacket, 72);
System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(trafficPacket.AsSpan(8), 9);
System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(trafficPacket.AsSpan(12), 4);
System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(trafficPacket.AsSpan(16), 23);
System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(trafficPacket.AsSpan(20), 4);
System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(trafficPacket.AsSpan(36), 4);
System.Buffers.Binary.BinaryPrimitives.WriteDoubleLittleEndian(trafficPacket.AsSpan(40), 50);
System.Buffers.Binary.BinaryPrimitives.WriteDoubleLittleEndian(trafficPacket.AsSpan(48), 8);
System.Buffers.Binary.BinaryPrimitives.WriteDoubleLittleEndian(trafficPacket.AsSpan(56), 5000);
System.Buffers.Binary.BinaryPrimitives.WriteDoubleLittleEndian(trafficPacket.AsSpan(64), 1);
Check(TrafficAircraft.Decode(trafficPacket) is { Id: 23, OnGround: true },
    "Traffic decoder keeps ground aircraft for the map");
Check(TrafficAdvisory.Find(ownTraffic, [new(1, 0, 0.05, 5000, OnGround: true)]) is null,
    "Ground targets are excluded from airborne voice advisories");

var labelledPacket = new byte[360];
trafficPacket.CopyTo(labelledPacket, 0);
System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(labelledPacket, 360);
System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(labelledPacket.AsSpan(36), 6);
System.Text.Encoding.ASCII.GetBytes("DLH300").CopyTo(labelledPacket, 72);
System.Text.Encoding.ASCII.GetBytes("Airbus A320").CopyTo(labelledPacket, 104);
Check(TrafficAircraft.Decode(labelledPacket) is { Callsign: "DLH300", Model: "Airbus A320", OnGround: true },
    "Traffic decodes the optional simulator callsign and model");
Array.Clear(labelledPacket, 72, 288);
Check(TrafficAircraft.Decode(labelledPacket)?.Label == "Ziel #23", "Missing simulator callsign uses the object ID");

var atis = AtisReport.Compose("EDDF", "METAR EDDF 300650Z AUTO VRB02KT 3600 BR OVC004 01/01 Q1030 TEMPO 6000");
Check(atis is not null && atis.Contains("information Golf") && atis.Contains("Wind variable at 2 knots") &&
    atis.Contains("Visibility 3600 meters") && atis.Contains("Overcast at 400 feet") &&
    atis.Contains("Q N H 1 0 3 0") && !atis.Contains("6000 meters"), "ATIS reads observed weather and skips temporary forecast");
Check(AtisReport.Compose("EDDF", "METAR EDDB 300650Z 00000KT CAVOK") is null, "ATIS rejects the wrong station");
Check(AtisReport.Compose("EDDB", "EDDB 300650Z 00000KT CAVOK M02/M04 Q1029") is { } calm &&
    calm.Contains("Wind calm") && calm.Contains("Temperature minus 2"), "ATIS handles calm winds and negative temperature");
string stationFixture = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".csv");
try
{
    File.WriteAllText(stationFixture, "airport_ident,type,description,frequency_mhz\nEDDB,GND,Berlin Ground,129.505\nEDDB,TWR,North,120.030\nEDDB,TWR,South,118.805\nEDDB,ATIS,Bad,999\n");
    var stationDirectory = new StationDirectory(stationFixture);
    Check(stationDirectory.UniqueChannel("EDDB", "GND") == 129505000 &&
        stationDirectory.UniqueChannel("EDDB", "TWR") is null && stationDirectory.Find("EDDB").Count() == 3,
        "Station lookup keeps 8.33 kHz channels and avoids ambiguous handoffs");
}
finally { File.Delete(stationFixture); }

Check(manual.Departure == "EDDB" && manual.Callsign == "DLH300", "Manual plan normalization");
const string xml = """
<OFP><origin><icao_code>EDDB</icao_code></origin><destination><icao_code>EDDF</icao_code></destination>
<general><icao_airline>DLH</icao_airline><flight_number>300</flight_number><route>DCT</route></general>
<atc><callsign>DLH301</callsign></atc></OFP>
""";
Check(Parse(xml).Callsign == "DLH301", "SimBrief explicit ATC callsign");
Check(Parse(xml.Replace("DLH301", "")).Callsign == "DLH300", "SimBrief fallback callsign");

try { Parse(xml.Replace("EDDF", "???")); throw new Exception("Invalid airport accepted"); }
catch (FormatException) { Check(true, "Invalid SimBrief airport rejected"); }
try { Parse("<!DOCTYPE OFP [<!ENTITY a 'test'>]><OFP>&a;</OFP>"); throw new Exception("DTD accepted"); }
catch (XmlException) { Check(true, "XML DTD rejected"); }

var data = new byte[AircraftPosition.PacketSize];
BinaryPrimitives.WriteInt32LittleEndian(data, data.Length);
BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), 8);
BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(12), 1);
BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(20), 1);
BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(36), 3);
BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(40), 52.5);
BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(48), 13.4);
BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(56), 1200);
Check(AircraftPosition.FromSimConnect(data) == new AircraftPosition(52.5,13.4,1200), "Position decoded");
Check(AircraftPosition.FromSimConnect(data.AsSpan(0, 52)) is null, "Truncated packet rejected");
BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(48), double.NaN);
Check(AircraftPosition.FromSimConnect(data) is null, "Non-finite position rejected");


var radio = new RadioSession();
Check(radio.Receive("Radio check").Message.Contains("read you five"), "Radio check without a plan");
Check(radio.Receive("Request IFR clearance").Message.Contains("Flugplan"), "Clearance requires a plan");
radio.SetPlan(new FlightPlan("EDDB", "EDDF", "DLH300", ""), FlightRules.Ifr);
Check(radio.Receive("Request IFR clearance").Message.Contains("IFR-Route") && radio.Phase == RadioPhase.Ready,
    "IFR clearance requires a route");
radio.SetPlan(manual, FlightRules.Ifr);
Check(radio.Receive("Request arrival weather").WeatherAirport == "EDDF" &&
    radio.Receive("request departure weather").WeatherAirport == "EDDB", "Weather station follows flight plan");
Check(radio.Receive("Request IFR clearance").Message.Contains("cleared to EDDF") && radio.Phase == RadioPhase.Readback,
    "IFR clearance waits for readback");
Check(radio.Receive("Cleared to EDDM as filed").Message.Contains("read back") && radio.Phase == RadioPhase.Readback,
    "Incorrect readback remains pending");
Check(radio.Receive("Cleared to Echo Delta Delta Foxtrot as filed").Message.Contains("readback correct") &&
    radio.Phase == RadioPhase.ClearanceAcknowledged, "Phonetic readback accepted");
radio.SetPlan(manual, FlightRules.Vfr);
Check(radio.Phase == RadioPhase.Ready && radio.Receive("Request VFR departure").Message.Contains("direction"),
    "VFR departure request uses separate flow");
if (args.Contains("--live-weather"))
{
    var metar = await new WeatherClient().GetMetarAsync("EDDB", CancellationToken.None);
    Check(metar.Contains("EDDB"), "Live EDDB METAR");
    Console.WriteLine(metar);
}

var copilot = new RadioSession();
Check(copilot.CopilotTransmission(CopilotAction.IfrClearance) is null &&
    copilot.CopilotTransmission(CopilotAction.RadioCheck) == "Radio check.", "Copilot respects required flight plan");
copilot.SetPlan(manual, FlightRules.Ifr);
Check(copilot.CopilotTransmission(CopilotAction.IfrReadback) is null &&
    copilot.CopilotTransmission(CopilotAction.VfrDeparture) is null, "Copilot only offers applicable calls");
string request = copilot.CopilotTransmission(CopilotAction.IfrClearance)!;
Check(request.Contains("EDDF") && request.Contains("DLH300") &&
    copilot.Receive(request).Message.Contains("cleared to EDDF"), "Copilot requests clearance with the correct flight plan");
string readback = copilot.CopilotTransmission(CopilotAction.IfrReadback)!;
Check(copilot.Receive(readback).Message.Contains("readback correct") &&
    copilot.CopilotTransmission(CopilotAction.IfrReadback) is null, "Copilot reads back the pending clearance exactly once");
Check(copilot.Receive(copilot.CopilotTransmission(CopilotAction.ArrivalWeather)!).WeatherAirport == "EDDF",
    "Copilot selects arrival weather");
copilot.SetPlan(manual, FlightRules.Vfr);
Check(copilot.CopilotTransmission(CopilotAction.IfrClearance) is null &&
    copilot.Receive(copilot.CopilotTransmission(CopilotAction.VfrDeparture)!).Message.Contains("direction"),
    "Copilot uses the VFR departure flow");

CrewTests.Run();
ExtrasTests.Run();
var directory = new AirportDirectory(Path.Combine(Directory.GetCurrentDirectory(), "Data"));
var berlin = directory.Find("EDDB")!;
var frankfurt = directory.Find("EDDF")!;
Check(berlin is not null && frankfurt is not null && directory.Runways("EDDB").Count >= 2, "Airport data loaded");
var east = directory.Recommend("EDDB", 70, 18)!;
var west = directory.Recommend("EDDB", 250, 18)!;
Check(Math.Abs(east.Heading - 70) < 15 && Math.Abs(west.Heading - 250) < 15 && east.Designator != west.Designator, "Simulated wind changes recommended runway");
AircraftPosition Sample(double lat, double lon, bool grounded, double speed, double wind = 70, double altitude = 155)
    => new(lat, lon, altitude, new AircraftMotion(grounded, speed, 70, wind, 18));

var flight = new RadioSession(directory);
flight.SetPlan(manual, FlightRules.Ifr);
flight.UpdateAircraft(Sample(berlin!.Latitude, berlin.Longitude, true, 0));
Check(flight.TakeSurfaceNotice()?.Controller == "EDDB Delivery" && flight.TakeSurfaceNotice() is null, "Delivery initiates contact once");
Check(!flight.OperationalActions.Contains(CopilotAction.Pushback), "Ground operations wait for IFR readback");
flight.Receive("request IFR clearance");
flight.Receive("cleared to EDDF as filed");
Check(flight.TakeSurfaceNotice()?.Controller == "EDDB Ground" && flight.TakeSurfaceNotice() is null, "Ground prompts after readback once");
Check(flight.OperationalActions.Contains(CopilotAction.Pushback) && flight.Receive("request pushback").Message.Contains("approved"),
    "Parked aircraft can request pushback after readback");
Check(!flight.OperationalActions.Contains(CopilotAction.Takeoff), "Takeoff unavailable before holding short");
flight.Receive("request taxi");
flight.UpdateAircraft(Sample(east.Latitude, east.Longitude, true, 3, wind: 250));
Check(flight.Situation.SuggestedRunway?.Designator == east.Designator, "Taxi runway remains assigned after wind shift");
Check(flight.TakeSurfaceNotice()?.Message.Contains("hold short runway") == true && flight.TakeSurfaceNotice() is null, "Ground calls hold short once after taxi instructions");
flight.UpdateAircraft(Sample(east.Latitude, east.Longitude, true, 0, wind: 250));
flight.Receive("holding short");
Check(flight.Receive("ready for departure, runway clear").Message.Contains("cleared for takeoff"), "Hold-short and clear-runway report unlock takeoff");
flight.UpdateAircraft(Sample(berlin.Latitude - 0.12, berlin.Longitude, false, 240, altitude: 12000));
Check(flight.OperationalActions.Contains(CopilotAction.DepartureContact) &&
    flight.Receive("departure contact").Message.Contains("12000 feet"), "Departure uses live altitude");
flight.UpdateAircraft(Sample(frankfurt!.Latitude + 0.03, frankfurt.Longitude, false, 135, altitude: 2100));
Check(flight.Situation.Stage == FlightStage.Arrival && flight.OperationalActions.Contains(CopilotAction.Approach), "Arrival phase uses position and air state");
flight.Receive("request approach");
Check(flight.TakeAirborneNotice() is { Controller: "EDDF Tower" } notice && notice.Message.Contains("report final") && flight.TakeAirborneNotice() is null, "Tower prompts for final without granting landing clearance");
Check(flight.Receive("final, runway in sight").Message.Contains("cleared to land"), "Landing requires an approach and runway-in-sight report");
flight.UpdateAircraft(Sample(frankfurt.Latitude, frankfurt.Longitude, true, 15));
Check(flight.Situation.Stage == FlightStage.Arrived &&
    flight.OperationalActions.Contains(CopilotAction.RunwayVacated), "Arrival ground contact makes runway-vacated call available");
Check(flight.TakeSurfaceNotice()?.Message.Contains("Report runway vacated") == true && flight.TakeSurfaceNotice() is null, "Tower prompts to vacate after touchdown once");
flight.UpdateAircraft(null);
Check(!flight.OperationalActions.Any(), "Simulator disconnect hides operational calls");

var withRunways = Parse(xml.Replace("<origin><icao_code>EDDB</icao_code></origin>",
    "<origin><icao_code>EDDB</icao_code><plan_rwy>24L</plan_rwy></origin>")
    .Replace("<destination><icao_code>EDDF</icao_code></destination>",
        "<destination><icao_code>LEPA</icao_code><plan_rwy>06L</plan_rwy></destination>"));
Check(withRunways.DepartureRunway == "24L" && withRunways.ArrivalRunway == "06L", "SimBrief runway fields retained");
var withRouteTokens = Parse(xml.Replace("<icao_code>EDDF", "<icao_code>LEPA")
    .Replace("<route>DCT</route>", "<route>EDDB/24L N0454F340 LUR3N DCT LUNI3M LEPA/06L</route>"));
Check(withRouteTokens.DepartureRunway == "24L" && withRouteTokens.ArrivalRunway == "06L", "Runways parsed from briefing route");
var usingIfps = Parse(xml.Replace("<route>DCT</route>", "<route>DCT</route><route_ifps>EDDB/24L DCT EDDF/25C</route_ifps>"));
Check(usingIfps.DepartureRunway == "24L" && usingIfps.ArrivalRunway == "25C", "IFPS runway fallback");
Check(directory.ResolveMappedRunway("UEEE", "23")?.Designator == "23L", "Yakutsk arrival maps to the only open runway 23 threshold");
Check(directory.ResolveMappedRunway("EDDF", "25") is null &&
    directory.ResolveMappedRunway("UEEE", "23R") is null &&
    directory.ResolveMappedRunway("EDDF", "25L")?.Designator == "25L", "Map runway resolution preserves explicit sides and rejects ambiguous runway numbers");
var priority = new RadioSession(directory);
priority.SetPlan(withRouteTokens, FlightRules.Ifr);
priority.UpdateAircraft(Sample(berlin.Latitude, berlin.Longitude, true, 0, wind: 70));
Check(priority.Situation.SuggestedRunway?.Designator == "24L", "Planned runway wins over easterly wind recommendation");
priority.Receive("request IFR clearance");
priority.Receive("cleared to LEPA as filed");
Check(priority.Receive("request taxi").Message.Contains("runway 24L"), "EDDB taxi reply uses planned 24L");
priority.SetPlan(new FlightPlan("EDDB", "LEPA", "DLH301", "DCT", "36R"), FlightRules.Ifr);
priority.UpdateAircraft(Sample(berlin.Latitude, berlin.Longitude, true, 0));
Check(priority.Situation.SuggestedRunway is null && priority.Situation.PlannedRunway == "36R",
    "Missing planned runway geometry does not trigger silent fallback");

var recorder = new FlightRecorder();
recorder.SetPlan(manual, FlightRules.Ifr);
var started = DateTimeOffset.Parse("2026-11-29T12:00:00Z");
Check(recorder.Observe(Sample(52.3, 13.5, true, 0), started) is null && !recorder.Active,
    "Logbook ignores ground-only sessions");
recorder.Observe(Sample(52.3, 13.5, false, 130), started.AddSeconds(1));
var beforeLanding = Sample(52.301, 13.5, false, 130);
recorder.Observe(beforeLanding with { Motion = beforeLanding.Motion! with { VerticalSpeedFpm = -234 } }, started.AddSeconds(3));
Check(recorder.Observe(Sample(52.302, 13.5, true, 35), started.AddSeconds(4)) is null, "Logbook tolerates brief ground contact");
var pilotCallouts = new PilotCallouts();
var rollingCallout = new AircraftPosition(52.3, 13.5, 160,
    new AircraftMotion(true, 135, 240, 0, 0, IndicatedAirspeedKt: 130));
Check(pilotCallouts.Observe(rollingCallout, FlightStage.GroundRoll, 125, 135).SequenceEqual(["V one"]) &&
    !pilotCallouts.Observe(rollingCallout, FlightStage.GroundRoll, 125, 135).Any(), "V1 uses indicated speed and calls once");
rollingCallout = rollingCallout with { Motion = rollingCallout.Motion! with { IndicatedAirspeedKt = 135 } };
Check(pilotCallouts.Observe(rollingCallout, FlightStage.GroundRoll, 125, 135).SequenceEqual(["Rotate"]),
    "Rotate uses the entered VR");
var climbingCallout = rollingCallout with { Motion = rollingCallout.Motion! with {
    OnGround = false, HeightAboveGroundFeet = 50, VerticalSpeedFpm = 450 } };
Check(pilotCallouts.Observe(climbingCallout, FlightStage.EnRoute, 125, 135).SequenceEqual(["Positive rate"]),
    "Positive rate follows an observed takeoff roll");
var completed = recorder.Observe(Sample(52.302, 13.5, true, 20), started.AddSeconds(12));
Check(completed is { Landed: true, Callsign: "DLH300", DistanceNm: > 0 } &&
    completed.AirTime == TimeSpan.FromSeconds(2) && completed.LandingRateFpm == -234, "Logbook closes with observed flight metrics after landing");
recorder.Observe(Sample(52.3, 13.5, false, 140), started.AddSeconds(20));
Check(recorder.Finish(started.AddSeconds(22)) is { Landed: false } &&
    recorder.Observe(Sample(52.31, 13.5, false, 140), started.AddSeconds(23)) is null && !recorder.Active,
    "Manual completion suppresses a duplicate airborne entry");

var logPath = Path.Combine(Path.GetTempPath(), $"skycontrol-logbook-test-{Guid.NewGuid():N}.jsonl");
try
{
    var writer = new FlightLogbook(logPath);
    writer.Append(completed!);
    var reloaded = new FlightLogbook(logPath).Read();
    Check(reloaded.Count == 1 && reloaded[0] == completed, "Completed flight persists across logbook instances");
}
finally { File.Delete(logPath); }

var tour = new FlightTour("Test", "EDDB", [
    new TourStop("First", 52.3, 13.5, 0.5, "First narration."),
    new TourStop("Second", 52.5, 13.5, 0.5, "Second narration.")
]);
var tourSession = new TourSession();
tourSession.Start(tour);
Check(tourSession.Observe(Sample(52.3, 13.5, true, 0)) is null, "Tour waits until airborne");
Check(tourSession.Observe(Sample(52.5, 13.5, false, 120)) is null, "Tour keeps waypoint order");
Check(tourSession.Observe(Sample(52.3, 13.5, false, 120))?.Name == "First" &&
    tourSession.Observe(Sample(52.3, 13.5, false, 120)) is null, "Tour plays each reached stop once");
Check(tourSession.Observe(Sample(52.5, 13.5, false, 120))?.Name == "Second" && !tourSession.Active,
    "Tour finishes on final waypoint");
tourSession.Start(tour);
tourSession.Skip();
Check(tourSession.NextIndex == 1 && tourSession.Active, "Tour can skip a waypoint");
Check(Math.Abs(TourSession.Bearing(52, 13, 53, 13)) < 0.01, "Tour bearing uses true north");

Check(AircraftRadios.TryParseChannel("121,805", out uint channel) && channel == 121805000,
    "Radio accepts a valid 8.33 kHz channel");
Check(AircraftRadios.TryParseChannel("118.025", out channel) && channel == 118025000 &&
    !AircraftRadios.TryParseChannel("118.020", out _) && !AircraftRadios.TryParseChannel("117.950", out _),
    "Radio rejects invalid channels and out-of-band frequencies");
var radioPacket = new byte[80];
BinaryPrimitives.WriteInt32LittleEndian(radioPacket, 80);
BinaryPrimitives.WriteInt32LittleEndian(radioPacket.AsSpan(8), 8);
BinaryPrimitives.WriteInt32LittleEndian(radioPacket.AsSpan(12), 2);
BinaryPrimitives.WriteInt32LittleEndian(radioPacket.AsSpan(20), 2);
BinaryPrimitives.WriteInt32LittleEndian(radioPacket.AsSpan(36), 5);
BinaryPrimitives.WriteDoubleLittleEndian(radioPacket.AsSpan(40), 118025000);
BinaryPrimitives.WriteDoubleLittleEndian(radioPacket.AsSpan(48), 121805000);
BinaryPrimitives.WriteDoubleLittleEndian(radioPacket.AsSpan(56), 122800000);
BinaryPrimitives.WriteDoubleLittleEndian(radioPacket.AsSpan(64), 124000000);
BinaryPrimitives.WriteDoubleLittleEndian(radioPacket.AsSpan(72), 1);
Check(AircraftRadios.Decode(radioPacket) is { Com1.StandbyHz: 121805000, Com2.ActiveHz: 122800000, LandingLights: true },
    "COM1, COM2 and landing light state decoded independently");
Check(AircraftRadios.Decode(radioPacket.AsSpan(0, 74)) is null, "Truncated radio telemetry rejected");
var navlogPlan = Parse(xml.Replace("</OFP>", """
<navlog><fix><ident>LURON</ident><pos_lat>52.12</pos_lat><pos_long>13.25</pos_long></fix>
<fix><ident>BAD</ident><pos_lat>91</pos_lat><pos_long>10</pos_long></fix>
<fix><ident>VADAT</ident><pos_lat>50.4</pos_lat><pos_long>10.8</pos_long></fix></navlog></OFP>
"""));
Check(navlogPlan.Fixes.SequenceEqual([new RouteFix("LURON", 52.12, 13.25), new RouteFix("VADAT", 50.4, 10.8)]),
    "SimBrief navlog keeps ordered valid coordinates");

AtcInitiativeTests.Run(directory);
var airborne = new RadioSession(directory);
airborne.UpdateAircraft(Sample(51, 11, false, 450, altitude: 34200));
airborne.SetPlan(new FlightPlan("EDDB", "LEPA", "DLH300", "DCT"), FlightRules.Ifr);
Check(airborne.CopilotTransmission(CopilotAction.IfrClearance) is null &&
    airborne.Receive("request IFR clearance").Controller != "EDDB Delivery", "Midair join does not grant a ground clearance");
Check(airborne.NextAirborneCall == CopilotAction.CenterContact &&
    airborne.TakeAirborneNotice()?.Message.Contains("flight level") == true &&
    airborne.TakeAirborneNotice() is null, "Midair join issues one relevant call");
var centerCall = airborne.CopilotTransmission(CopilotAction.CenterContact)!;
Check(centerCall.Contains("342") && airborne.Receive(centerCall).Message.Contains("radar contact") &&
    airborne.OperationalActions.Contains(CopilotAction.PositionReport), "Center contact uses live altitude and opens cruise actions");
Check(airborne.Receive("request descent").Message.Contains("stand by for descent"), "Early descent request does not issue a descent");
var palma = directory.Find("LEPA")!;
airborne.UpdateAircraft(Sample(palma.Latitude + 0.9, palma.Longitude, false, 370, altitude: 34200));
Check(airborne.NextAirborneCall == CopilotAction.Descent && airborne.TakeAirborneNotice()?.Message.Contains("ready for descent") == true &&
    airborne.TakeAirborneNotice() is null, "Approaching estimated descent window prompts once");
Check(airborne.Receive("request descent").Message.Contains("descend and maintain"), "Descent assigns a concrete altitude near destination");
airborne.UpdateAircraft(Sample(palma.Latitude + 0.05, palma.Longitude, false, 350, altitude: 30000));
Check(airborne.Situation.Stage == FlightStage.EnRoute, "High over destination does not count as approach");
airborne.UpdateAircraft(Sample(palma.Latitude + 0.05, palma.Longitude, false, 185, altitude: 7000));
Check(airborne.NextAirborneCall == CopilotAction.Approach &&
    airborne.TakeAirborneNotice()?.Controller == "LEPA Approach" && !airborne.OperationalActions.Contains(CopilotAction.Landing),
    "Arrival uses the destination controller and requires the landing envelope");

var yakutsk = directory.Find("UEEE")!;
var yakutskApproach = new RadioSession(directory);
yakutskApproach.SetPlan(new FlightPlan("UHMM", "UEEE", "DLH300", "DCT", arrivalRunway: "23"), FlightRules.Ifr);
yakutskApproach.UpdateAircraft(Sample(yakutsk.Latitude + 58 / 60.0, yakutsk.Longitude, false, 290, altitude: 13500));
var yakutskContact = yakutskApproach.Receive("request approach");
Check(yakutskContact.Controller == "UEEE Approach" && yakutskContact.Message.Contains("Expect runway 23L") &&
    yakutskContact.Message.Contains("report established") && !yakutskApproach.OperationalActions.Contains(CopilotAction.Landing),
    "Yakutsk initial approach gives the planned runway and keeps landing clearance gated at 58 NM");

var plannedCruise = Parse(xml.Replace("<route>DCT</route>", "<route>DCT</route><initial_altitude>34000</initial_altitude>"));
Check(plannedCruise.CruiseAltitudeFeet == 34000, "SimBrief import retains planned cruise altitude");
var centerCruise = new RadioSession(directory);
centerCruise.SetPlan(plannedCruise, FlightRules.Ifr);
centerCruise.UpdateAircraft(Sample(51, 11, false, 320, altitude: 6200));
Check(centerCruise.Receive("center contact").Message.Contains("climb and maintain flight level 340") &&
    centerCruise.Receive("maintain 34000 feet").Message.Contains("negative") &&
    centerCruise.Receive("maintain FL340").Message.Contains("readback correct") &&
    !centerCruise.OperationalActions.Contains(CopilotAction.CenterContact),
    "Center assigns planned flight level once and requires a flight-level readback");

Check(new AircraftPosition(49, 9, 34316, new AircraftMotion(false, 460, 200, 310, 23, 34000)).RadioLevel
    == "flight level 340", "A flight level report uses pressure altitude, not geometric height");

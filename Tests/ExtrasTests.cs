using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using SkyControl;

internal static class ExtrasTests
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    private static AircraftPosition Approach(double height, double sink)
        => new(50, 8.5, 400 + height, new AircraftMotion(false, 140, 250, 0, 0, VerticalSpeedFpm: sink, HeightAboveGroundFeet: height));

    private static string[] Calls(ApproachMonitor monitor, double height, double sink, FlightStage stage = FlightStage.Arrival)
        => monitor.Observe(Approach(height, sink), stage).ToArray();

    private static string Raw(int port, string request)
    {
        using var client = new TcpClient();
        client.Connect(IPAddress.Loopback, port);
        client.ReceiveTimeout = 5000;
        var stream = client.GetStream();
        stream.Write(Encoding.ASCII.GetBytes(request));
        using var reader = new StreamReader(stream, Encoding.ASCII);
        return reader.ReadToEnd();
    }

    public static void Run()
    {
        // ---- Anflug-Überwachung ----
        var stable = new ApproachMonitor();
        Check(Calls(stable, 2000, -700).Length == 0 && Calls(stable, 1200, -700).Length == 0 && Calls(stable, 950, -700).Length == 0,
            "Approach monitor stays quiet on a normal descent");
        Check(Calls(stable, 440, -700) is [] && Calls(stable, 300, -700).Length == 0, "Normal sink rate is not reported as a stable approach");

        var missing = new ApproachMonitor();
        Calls(missing, 1200, -1500);
        var unknown = Approach(440, -1500);
        unknown = unknown with { Motion = unknown.Motion! with { VerticalSpeedFpm = null } };
        Check(!missing.Observe(unknown, FlightStage.Arrival).Any(), "Missing vertical-speed telemetry is never interpreted as stable");

        var unstable = new ApproachMonitor();
        Calls(unstable, 1200, -1300);
        Check(Calls(unstable, 950, -1300) is ["Sink rate."], "High sink rate at 1000 ft is called");
        Check(Calls(unstable, 440, -1300) is ["High sink rate. Check approach."] && Calls(unstable, 300, -1300).Length == 0,
            "High sink rate is reported once at the lower gate");
        Calls(unstable, 1800, 800);
        Calls(unstable, 1200, -600);
        Check(Calls(unstable, 440, -1300) is ["High sink rate. Check approach."], "After a go-around the monitor is armed again");
        Check(Calls(unstable, 440, -600, FlightStage.EnRoute).Length == 0, "No approach calls outside the approach phase");
        Check(new ApproachMonitor().Observe(new AircraftPosition(50, 8.5, 400, new AircraftMotion(true, 20, 250, 0, 0, HeightAboveGroundFeet: 0)),
            FlightStage.Arrival).Count() == 0, "No approach calls on the ground");

        // ---- Landenote ----
        Check(LandingGrade.Describe(-85) == "butterweich" && LandingGrade.Describe(-200) == "sanft" && LandingGrade.Describe(-300) == "fest" &&
            LandingGrade.Describe(-500) == "hart" && LandingGrade.Describe(-800) == "sehr hart" && LandingGrade.Describe(null) == "unbekannt",
            "Landing grades follow the touchdown rate");

        // ---- Zweiter Bildschirm ----
        Check(Throws<ArgumentException>(() => new CompanionServer(0, "abc")) && Throws<ArgumentException>(() => new CompanionServer(0, "abc def!!")),
            "Companion rejects weak tokens");
        using (var generated = new CompanionServer(0))
            Check(generated.Token.Length == 48 && generated.Token.All(char.IsAsciiLetterOrDigit), "Companion generates a random 192-bit token");

        var server = new CompanionServer(0, "TESTTOKEN0123456789ABCDEF");
        server.Start();
        Check(server.Port > 0, "Companion listens on a free local port by default");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5), BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };
        (int Status, string Type, string Body) Get(string path)
        {
            using var response = http.GetAsync(path).GetAwaiter().GetResult();
            return ((int)response.StatusCode, response.Content.Headers.ContentType?.MediaType ?? "", response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        }

        server.Publish(new CompanionSnapshot("DLH300", "EDDB", "EDDF", "Anflug", 7000, 250, 233, -700, "Boarding abgeschlossen",
            [new("12:00:01", "EDDF Tower", "DLH300, cleared to land.")]));
        var status = Get("/api/status?t=TESTTOKEN0123456789ABCDEF");
        using var json = JsonDocument.Parse(status.Body);
        Check(status.Status == 200 && status.Type == "application/json" && json.RootElement.GetProperty("callsign").GetString() == "DLH300" &&
            json.RootElement.GetProperty("altitudeFeet").GetDouble() == 7000 &&
            json.RootElement.GetProperty("messages")[0].GetProperty("text").GetString() == "DLH300, cleared to land.", "Companion serves the published flight status as JSON");
        var page = Get("/?t=TESTTOKEN0123456789ABCDEF");
        Check(page.Status == 200 && page.Type == "text/html" && page.Body.Contains("SKY") && page.Body.Contains("textContent") && !page.Body.Contains("innerHTML"),
            "Companion serves the status page and never injects radio text as HTML");
        Check(Get("/api/status").Status == 403 && Get("/api/status?t=WRONG").Status == 403 && Get("/?t=TESTTOKEN0123456789ABCDEFX").Status == 403 && Get("/geheim").Status == 403,
            "Companion refuses requests without the correct token");
        Check(Get("/geheim?t=TESTTOKEN0123456789ABCDEF").Status == 404 && Get("/api/status/x?t=TESTTOKEN0123456789ABCDEF").Status == 404, "Companion knows only its two routes");
        using (var post = http.PostAsync("/api/status?t=TESTTOKEN0123456789ABCDEF", new StringContent("x")).GetAwaiter().GetResult())
            Check((int)post.StatusCode == 405, "Companion is read-only");
        Check(Raw(server.Port, "hello\r\n\r\n").Contains("400"), "Companion rejects malformed requests");
        bool refused;
        try { refused = Raw(server.Port, "GET /?t=TESTTOKEN0123456789ABCDEF HTTP/1.1\r\nX: " + new string('a', 9000) + "\r\n\r\n").Contains("431"); }
        catch (IOException) { refused = true; }
        Check(refused, "Companion refuses oversized request headers");

        server.Publish(CompanionSnapshot.Empty with
        {
            Messages = Enumerable.Range(0, 50).Select(i => new CompanionMessage("12:00", "ATC", i == 49 ? new string('x', 900) : $"Nachricht {i}")).ToList()
        });
        using var many = JsonDocument.Parse(Get("/api/status?t=TESTTOKEN0123456789ABCDEF").Body);
        var messages = many.RootElement.GetProperty("messages");
        Check(messages.GetArrayLength() == 30 && messages[29].GetProperty("text").GetString()!.Length == 500 &&
            messages[0].GetProperty("text").GetString() == "Nachricht 20", "Companion keeps only the latest messages and shortens long ones");

        int port = server.Port;
        server.Dispose();
        Check(Throws<SocketException>(() => { using var client = new TcpClient(); client.Connect(IPAddress.Loopback, port); }), "Companion stops listening when disposed");
        Check(CompanionSnapshot.StageName(FlightStage.Arrival) == "Anflug" && CompanionSnapshot.StageName(FlightStage.Unavailable) == "Keine Daten",
            "Companion shows flight phases in German");
    }

    private static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); return false; }
        catch (T) { return true; }
    }
}

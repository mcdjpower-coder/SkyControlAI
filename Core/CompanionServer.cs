using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SkyControl;

public sealed record CompanionMessage(string Time, string Sender, string Text);

public sealed record CompanionSnapshot(
    string Callsign, string Departure, string Arrival, string Stage,
    double? AltitudeFeet, double? GroundSpeedKt, double? HeadingDegrees, double? VerticalSpeedFpm,
    string Boarding, IReadOnlyList<CompanionMessage> Messages)
{
    public static CompanionSnapshot Empty { get; } = new("", "", "", "Keine Daten", null, null, null, null, "", []);

    public static string StageName(FlightStage stage) => stage switch
    {
        FlightStage.Parked => "Am Stand",
        FlightStage.GroundRoll => "Rollen",
        FlightStage.EnRoute => "Streckenflug",
        FlightStage.Arrival => "Anflug",
        FlightStage.Arrived => "Gelandet",
        _ => "Keine Daten"
    };
}

/// <summary>
/// Zweiter Bildschirm für Tablet oder Handy: ein kleiner, schreibgeschützter Webserver (nur GET) mit Statusseite und JSON.
/// Jeder Aufruf braucht das Zugriffs-Token. Nur auf diesem PC erreichbar.
/// </summary>
public sealed class CompanionServer : IDisposable
{
    private const int MaxHeadBytes = 8192, MaxConnections = 8, MaxMessages = 30, MaxTextLength = 500;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly TcpListener listener;
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim slots = new(MaxConnections);
    private CompanionSnapshot snapshot = CompanionSnapshot.Empty;
    private Task? acceptLoop;
    private bool disposed;

    public CompanionServer(int port = 8765, string? token = null)
    {
        if (token is not null && (token.Length < 24 || !token.All(char.IsAsciiLetterOrDigit)))
            throw new ArgumentException("Das Token braucht mindestens 24 Buchstaben oder Ziffern.", nameof(token));
        Token = token ?? NewToken();
        listener = new TcpListener(IPAddress.Loopback, port);
    }

    public string Token { get; }
    public int Port { get; private set; }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (acceptLoop is not null) return;
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        acceptLoop = Task.Run(AcceptAsync);
    }

    public void Publish(CompanionSnapshot next)
    {
        var recent = next.Messages.Skip(Math.Max(0, next.Messages.Count - MaxMessages))
            .Select(message => message with { Text = Limit(message.Text), Sender = Limit(message.Sender), Time = Limit(message.Time) }).ToList();
        Volatile.Write(ref snapshot, next with { Messages = recent });
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        stop.Cancel();
        try { listener.Stop(); } catch (SocketException) { }
        try { acceptLoop?.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        stop.Dispose();
        slots.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(stop.Token).ConfigureAwait(false); }
            catch (Exception error) when (error is OperationCanceledException or SocketException or ObjectDisposedException) { break; }
            if (!slots.Wait(0)) { client.Dispose(); continue; }
            _ = Task.Run(async () =>
            {
                try { await HandleAsync(client).ConfigureAwait(false); }
                catch (Exception error) when (error is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
                finally
                {
                    client.Dispose();
                    try { slots.Release(); } catch (ObjectDisposedException) { }
                }
            });
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var stream = client.GetStream();
        string? head = await ReadHeadAsync(stream, timeout.Token).ConfigureAwait(false);
        if (head is null) { await RespondAsync(stream, 431, "Request Header Fields Too Large", "text/plain", "Anfrage zu groß.", timeout.Token).ConfigureAwait(false); return; }
        string[] request = head.Split("\r\n", 2)[0].Split(' ');
        if (request.Length != 3 || !request[2].StartsWith("HTTP/", StringComparison.Ordinal) || !request[1].StartsWith('/'))
        {
            await RespondAsync(stream, 400, "Bad Request", "text/plain", "Ungültige Anfrage.", timeout.Token).ConfigureAwait(false);
            return;
        }
        if (request[0] != "GET")
        {
            await RespondAsync(stream, 405, "Method Not Allowed", "text/plain", "Nur GET erlaubt.", timeout.Token, "Allow: GET").ConfigureAwait(false);
            return;
        }
        string[] target = request[1].Split('?', 2);
        if (!TokenMatches(target.Length > 1 ? target[1] : ""))
        {
            await RespondAsync(stream, 403, "Forbidden", "text/plain", "Zugriff verweigert. Bitte den Link aus SkyControl verwenden.", timeout.Token).ConfigureAwait(false);
            return;
        }
        switch (target[0])
        {
            case "/":
                await RespondAsync(stream, 200, "OK", "text/html", Page, timeout.Token).ConfigureAwait(false);
                break;
            case "/api/status":
                await RespondAsync(stream, 200, "OK", "application/json", JsonSerializer.Serialize(Volatile.Read(ref snapshot), Json), timeout.Token).ConfigureAwait(false);
                break;
            default:
                await RespondAsync(stream, 404, "Not Found", "text/plain", "Nicht gefunden.", timeout.Token).ConfigureAwait(false);
                break;
        }
    }

    private bool TokenMatches(string query)
    {
        foreach (string pair in query.Split('&'))
        {
            string[] parts = pair.Split('=', 2);
            if (parts.Length != 2 || parts[0] != "t") continue;
            byte[] given = Encoding.UTF8.GetBytes(Uri.UnescapeDataString(parts[1]));
            byte[] expected = Encoding.UTF8.GetBytes(Token);
            return given.Length == expected.Length && CryptographicOperations.FixedTimeEquals(given, expected);
        }
        return false;
    }

    private static async Task<string?> ReadHeadAsync(NetworkStream stream, CancellationToken token)
    {
        var buffer = new byte[MaxHeadBytes];
        int length = 0;
        while (length < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(length), token).ConfigureAwait(false);
            if (read == 0) return Encoding.ASCII.GetString(buffer, 0, length);
            length += read;
            string text = Encoding.ASCII.GetString(buffer, 0, length);
            if (text.Contains("\r\n\r\n", StringComparison.Ordinal)) return text;
        }
        return null;
    }

    private static async Task RespondAsync(NetworkStream stream, int code, string reason, string type, string body, CancellationToken token, string? extra = null)
    {
        byte[] payload = Encoding.UTF8.GetBytes(body);
        var head = new StringBuilder()
            .Append("HTTP/1.1 ").Append(code).Append(' ').Append(reason).Append("\r\n")
            .Append("Content-Type: ").Append(type).Append("; charset=utf-8\r\n")
            .Append("Content-Length: ").Append(payload.Length).Append("\r\n")
            .Append("Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n")
            .Append("Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'\r\n")
            .Append("Connection: close\r\n");
        if (extra is not null) head.Append(extra).Append("\r\n");
        head.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), token).ConfigureAwait(false);
        await stream.WriteAsync(payload, token).ConfigureAwait(false);
    }

    private static string Limit(string text) => text.Length > MaxTextLength ? text[..MaxTextLength] : text;

    private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    private const string Page = """
<!doctype html>
<html lang="de"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>SkyControl AI</title>
<style>
:root{color-scheme:dark;--edge:#144e70;--text:#e0f4ff;--muted:#789cc0;--accent:#00e5ff;--signal:#d654ff}
*{box-sizing:border-box}
body{margin:0;padding:14px;color:var(--text);background:radial-gradient(circle at 20% 0,#0a1a38,#030610 60%);font:16px/1.4 Bahnschrift,"Segoe UI",system-ui,sans-serif}
h1{margin:0;font-size:18px;letter-spacing:.14em}h1 span{color:var(--accent)}
.bar{display:flex;justify-content:space-between;align-items:baseline;margin-bottom:10px}
#conn{font-size:12px;color:var(--muted)}
.card{border:1px solid var(--edge);background:rgba(8,14,30,.85);padding:12px;margin-bottom:10px;clip-path:polygon(12px 0,100% 0,100% calc(100% - 12px),calc(100% - 12px) 100%,0 100%,0 12px)}
.big{font-size:26px;color:var(--accent)}
.grid{display:grid;grid-template-columns:repeat(2,1fr);gap:8px}
.label{font-size:11px;letter-spacing:.12em;color:var(--muted);text-transform:uppercase}
.val{font-size:22px}
.msg{border-top:1px solid var(--edge);padding:8px 0}.msg:first-child{border-top:0}
.msg b{color:var(--signal);font-weight:600;font-size:13px}.msg p{margin:2px 0 0}
</style></head><body>
<div class="bar"><h1>SKY<span>CONTROL</span> AI</h1><div id="conn">Verbinde…</div></div>
<div class="card"><div class="big" id="call">–</div><div id="route">Kein Flugplan</div><div class="label" id="stage"></div></div>
<div class="card grid">
<div><div class="label">Höhe</div><div class="val" id="alt">–</div></div>
<div><div class="label">Geschwindigkeit</div><div class="val" id="gs">–</div></div>
<div><div class="label">Kurs</div><div class="val" id="hdg">–</div></div>
<div><div class="label">Steigrate</div><div class="val" id="vs">–</div></div>
</div>
<div class="card"><div class="label">Kabine</div><div id="boarding">–</div></div>
<div class="card"><div class="label">Funkverkehr</div><div id="log"></div></div>
<script>
const q=new URLSearchParams(location.search).get('t')||'';
const $=id=>document.getElementById(id);
const fmt=(v,u,d=0)=>v==null?'–':Number(v).toFixed(d)+u;
async function tick(){
  try{
    const r=await fetch('/api/status?t='+encodeURIComponent(q),{cache:'no-store'});
    if(!r.ok)throw new Error(r.status);
    const s=await r.json();
    $('call').textContent=s.callsign||'–';
    $('route').textContent=(s.departure&&s.arrival)?s.departure+' → '+s.arrival:'Kein Flugplan';
    $('stage').textContent=s.stage;
    $('alt').textContent=fmt(s.altitudeFeet,' ft');
    $('gs').textContent=fmt(s.groundSpeedKt,' kt');
    $('hdg').textContent=s.headingDegrees==null?'–':String(Math.round(s.headingDegrees)).padStart(3,'0')+'°';
    $('vs').textContent=fmt(s.verticalSpeedFpm,' ft/min');
    $('boarding').textContent=s.boarding||'–';
    const log=$('log');log.replaceChildren();
    for(const m of s.messages.slice().reverse()){
      const d=document.createElement('div');d.className='msg';
      const h=document.createElement('b');h.textContent=m.time+'  '+m.sender;
      const p=document.createElement('p');p.textContent=m.text;
      d.append(h,p);log.append(d);
    }
    $('conn').textContent='Verbunden';
  }catch(e){$('conn').textContent='Keine Verbindung';}
}
tick();setInterval(tick,1000);
</script></body></html>
""";
}

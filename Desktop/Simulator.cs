using System.Runtime.InteropServices;
using SkyControl;

internal sealed class Simulator : IDisposable
{
    private IntPtr connection;
    private DateTimeOffset retryAfter, lastData;
    private const uint TrafficRadiusMeters = 55_560;
    private const uint AircraftObjectType = 2;
    private bool confirmed, trafficAvailable;
    public string TrafficStatus => !confirmed ? "warte auf MSFS"
        : !trafficAvailable ? "SimConnect-Abfrage nicht verfügbar" : $"30 NM · {traffic.Count} Ziele";
    private DateTimeOffset nextTrafficRequest;
    private uint? ownObjectId;
    private readonly Dictionary<uint, (TrafficAircraft Target, DateTimeOffset Seen)> traffic = new();
    public IEnumerable<TrafficAircraft> NearbyTraffic => traffic.Values.Select(entry => entry.Target);

    public static readonly (string Label, string Variable, string On, string Off)[] AuxiliaryLights =
    [
        ("Navigation", "LIGHT NAV", "NAV_LIGHTS_ON", "NAV_LIGHTS_OFF"),
        ("Beacon", "LIGHT BEACON", "BEACON_LIGHTS_ON", "BEACON_LIGHTS_OFF"),
        ("Rolllicht", "LIGHT TAXI", "TAXI_LIGHTS_ON", "TAXI_LIGHTS_OFF"),
        ("Strobes", "LIGHT STROBE", "STROBES_ON", "STROBES_OFF")
    ];

    public bool?[] LightStates { get; } = new bool?[AuxiliaryLights.Length];

    public AircraftRadios? Radios { get; private set; }
    public AircraftPosition? Position { get; private set; }
    public string Status { get; private set; } = "SimConnect wird geprüft";

    public void Poll()
    {
        var now = DateTimeOffset.UtcNow;
        if (connection == IntPtr.Zero && now < retryAfter) return;

        try
        {
            if (connection == IntPtr.Zero)
            {
                retryAfter = now.AddSeconds(5);
                Verify(Open(out connection, "SkyControl AI", IntPtr.Zero, 0, IntPtr.Zero, 0));
                lastData = now;
                Status = "SimConnect wartet auf Antwort";
            }

            for (int i = 0; i < 32; i++)
            {
                int dispatchResult = Next(connection, out IntPtr data, out uint size);
                // The SDK can return E_FAIL while no message is ready to dispatch.
                if (dispatchResult == unchecked((int)0x80004005)) break;
                Verify(dispatchResult);
                if (data == IntPtr.Zero || size < 12) break;
                int id = Marshal.ReadInt32(data, 8);
                if (id == 0) break;
                if (id == 3) { Disconnect("Simulator wurde beendet"); return; }
                if (id == 1 && size >= 24)
                    throw new InvalidOperationException($"SimConnect-Ausnahme {Marshal.ReadInt32(data, 12)}");
                if (id == 2 && !confirmed)
                {
                    confirmed = true;
                    Add("PLANE LATITUDE", "degrees");
                    Add("PLANE LONGITUDE", "degrees");
                    Add("PLANE ALTITUDE", "feet");
                    Add("SIM ON GROUND", "bool");
                    Add("GROUND VELOCITY", "knots");
                    Add("PLANE HEADING DEGREES TRUE", "degrees");
                    Add("AMBIENT WIND DIRECTION", "degrees");
                    Add("AMBIENT WIND VELOCITY", "knots");
                    Add("PRESSURE ALTITUDE", "meters");
                    Add("VERTICAL SPEED", "feet per second");
                    Add("PLANE ALT ABOVE GROUND", "feet");
                    Add("AIRSPEED INDICATED", "knots");
                    Verify(Request(connection, 1, 1, 0, 4, 0, 0, 0, 0));
                    Add("COM ACTIVE FREQUENCY:1", "Hz", 2);
                    Add("COM STANDBY FREQUENCY:1", "Hz", 2);
                    Add("COM ACTIVE FREQUENCY:2", "Hz", 2);
                    Add("COM STANDBY FREQUENCY:2", "Hz", 2);
                    Add("LIGHT LANDING", "bool", 2);
                    Verify(Request(connection, 2, 2, 0, 4, 0, 0, 0, 0));
                    Verify(MapEvent(connection, 10, "COM_STBY_RADIO_SET_HZ"));
                    Verify(MapEvent(connection, 11, "COM_STBY_RADIO_SWAP"));
                    Verify(MapEvent(connection, 12, "COM2_STBY_RADIO_SET_HZ"));
                    Verify(MapEvent(connection, 13, "COM2_RADIO_SWAP"));
                    Verify(MapEvent(connection, 14, "LANDING_LIGHTS_SET"));
                    if (RegisterAuxiliaryLights())
                        Request(connection, 3, 3, 0, 4, 0, 0, 0, 0);
                    trafficAvailable = AddDefinition(connection, 4, "PLANE LATITUDE", "degrees", 4, 0, uint.MaxValue) >= 0 &&
                        AddDefinition(connection, 4, "PLANE LONGITUDE", "degrees", 4, 0, uint.MaxValue) >= 0 &&
                        AddDefinition(connection, 4, "PLANE ALTITUDE", "feet", 4, 0, uint.MaxValue) >= 0 &&
                        AddDefinition(connection, 4, "SIM ON GROUND", "bool", 4, 0, uint.MaxValue) >= 0;
                    if (trafficAvailable)
                    {
                        AddDefinition(connection, 4, "ATC ID", null, 6, 0, uint.MaxValue);
                        AddDefinition(connection, 4, "TITLE", null, 9, 0, uint.MaxValue);
                    }
                    Status = "SimConnect verbunden · warte auf Flugdaten";
                }
                if (id == 9 && size is 72 or 360)
                {
                    var packet = new byte[size];
                    Marshal.Copy(data, packet, 0, packet.Length);
                    if (TrafficAircraft.Decode(packet) is { } target && target.Id != ownObjectId)
                        traffic[target.Id] = (target, now);
                }
                if (id == 8 && size >= AircraftPosition.PacketSize && size <= 4096)
                {
                    var packet = new byte[size];
                    Marshal.Copy(data, packet, 0, packet.Length);
                    if (System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(12)) == 3 &&
                        System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(20)) == 3 &&
                        size == 40 + LightStates.Length * sizeof(double))
                    {
                        for (int light = 0; light < LightStates.Length; light++)
                        {
                            double value = System.Buffers.Binary.BinaryPrimitives.ReadDoubleLittleEndian(packet.AsSpan(40 + 8 * light));
                            LightStates[light] = value is 0 or 1 ? value == 1 : null;
                        }
                    }
                    if (AircraftRadios.Decode(packet) is { } radios) Radios = radios;
                    if (AircraftPosition.FromSimConnect(packet) is { } position)
                    {
                        ownObjectId = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(16));
                        Position = position;
                        lastData = now;
                        Status = "SimConnect verbunden · Live-Daten";
                    }
                }
            }

            if (trafficAvailable && Position is not null && now >= nextTrafficRequest)
            {
                nextTrafficRequest = now.AddSeconds(3);
                try { trafficAvailable = RequestTraffic(connection, 4, 4, TrafficRadiusMeters, AircraftObjectType) >= 0; }
                catch (EntryPointNotFoundException) { trafficAvailable = false; }
                foreach (var stale in traffic.Where(entry => now - entry.Value.Seen > TimeSpan.FromSeconds(8)).Select(entry => entry.Key).ToArray())
                    traffic.Remove(stale);
            }
            else if (Position is null || !trafficAvailable)
                traffic.Clear();

            if (now - lastData > TimeSpan.FromSeconds(15))
                Disconnect("Keine aktuellen Flugdaten · erneuter Verbindungsversuch");
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException
            or COMException or InvalidOperationException)
        {
            Disconnect(e is DllNotFoundException
                ? "SimConnect.dll fehlt · MSFS-2024-SDK-DLL neben die Anwendung legen"
                : e.Message);
        }
    }

    private static void Verify(int result)
    {
        if (result < 0) throw new COMException($"SimConnect HRESULT 0x{result:X8}", result);
    }

    private bool RegisterAuxiliaryLights()
    {
        for (int light = 0; light < AuxiliaryLights.Length; light++)
        {
            var item = AuxiliaryLights[light];
            uint id = (uint)(20 + 2 * light);
            if (AddDefinition(connection, 3, item.Variable, "bool", 4, 0, uint.MaxValue) < 0 ||
                MapEvent(connection, id, item.On) < 0 || MapEvent(connection, id + 1, item.Off) < 0)
                return false;
        }
        return true;
    }

    public void SetAuxiliaryLight(int index, bool enabled)
    {
        if (connection == IntPtr.Zero || LightStates[index] is null)
            throw new InvalidOperationException("Kein Lichtstatus aus MSFS verfügbar.");
        SendCockpitEvent((uint)(20 + 2 * index + (enabled ? 0 : 1)), 0);
    }

    public void SetStandby(int radio, uint hz) => SendRadio(radio, swap: false, hz);
    public void SwapRadio(int radio) => SendRadio(radio, swap: true, 0);
    public void SetLandingLights(bool enabled)
    {
        if (connection == IntPtr.Zero || Radios?.LandingLights is null)
            throw new InvalidOperationException("Kein Lichtstatus aus MSFS verfügbar.");
        SendCockpitEvent(14, enabled ? 1u : 0u);
    }

    private void SendRadio(int radio, bool swap, uint value)
    {
        if (radio is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(radio));
        if (connection == IntPtr.Zero || Radios is null)
            throw new InvalidOperationException("Keine Live-Funkdaten aus MSFS verfügbar.");
        uint eventId = (uint)(10 + 2 * (radio - 1) + (swap ? 1 : 0));
        SendCockpitEvent(eventId, value);
    }

    private void SendCockpitEvent(uint eventId, uint value)
    {
        const uint groupPriorityHighest = 1, groupIdIsPriority = 0x10;
        Verify(Transmit(connection, 0, eventId, value, groupPriorityHighest, groupIdIsPriority));
    }

    private void Add(string name, string unit, uint definition = 1)
    {
        const uint float64 = 4, unusedDatumId = uint.MaxValue;
        Verify(AddDefinition(connection, definition, name, unit, float64, 0, unusedDatumId));
    }

    private void Disconnect(string status)
    {
        if (connection != IntPtr.Zero)
        {
            try { Close(connection); }
            finally { connection = IntPtr.Zero; }
        }
        confirmed = trafficAvailable = false;
        ownObjectId = null;
        nextTrafficRequest = default;
        traffic.Clear();
        Position = null;
        Radios = null;
        Array.Clear(LightStates);
        retryAfter = DateTimeOffset.UtcNow.AddSeconds(5);
        Status = status;
    }

    public void Dispose() => Disconnect("SimConnect getrennt");

    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    [DllImport("SimConnect.dll", EntryPoint = "SimConnect_Open", ExactSpelling = true, CharSet = CharSet.Ansi)]
    private static extern int Open(out IntPtr handle, string name, IntPtr window, uint message, IntPtr signal, uint config);
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    [DllImport("SimConnect.dll", EntryPoint = "SimConnect_Close", ExactSpelling = true)]
    private static extern int Close(IntPtr handle);
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    [DllImport("SimConnect.dll", EntryPoint = "SimConnect_GetNextDispatch", ExactSpelling = true)]
    private static extern int Next(IntPtr handle, out IntPtr data, out uint size);
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    [DllImport("SimConnect.dll", EntryPoint = "SimConnect_AddToDataDefinition", ExactSpelling = true, CharSet = CharSet.Ansi)]
    private static extern int AddDefinition(IntPtr handle, uint definition, string name, string? unit, uint type, float epsilon, uint datum);
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    [DllImport("SimConnect.dll", EntryPoint = "SimConnect_RequestDataOnSimObject", ExactSpelling = true)]
    private static extern int Request(IntPtr handle, uint request, uint definition, uint obj, uint period, uint flags, uint origin, uint interval, uint limit);
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    [DllImport("SimConnect.dll", EntryPoint = "SimConnect_RequestDataOnSimObjectType", ExactSpelling = true)]
    private static extern int RequestTraffic(IntPtr handle, uint request, uint definition, uint radiusMeters, uint objectType);
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    [DllImport("SimConnect.dll", EntryPoint = "SimConnect_MapClientEventToSimEvent", ExactSpelling = true, CharSet = CharSet.Ansi)]
    private static extern int MapEvent(IntPtr handle, uint eventId, string name);

    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    [DllImport("SimConnect.dll", EntryPoint = "SimConnect_TransmitClientEvent", ExactSpelling = true)]
    private static extern int Transmit(IntPtr handle, uint objectId, uint eventId, uint data, uint group, uint flags);
}

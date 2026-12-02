using System.Drawing.Drawing2D;
using SkyControl;

internal sealed class FlightBoard : UserControl
{
    private readonly AirportDirectory? airports;
    private readonly Label route = DeskTheme.Label("Kein Flugplan aktiv", 18, true);
    private readonly Label details = DeskTheme.Label("Flugplan in der Flugplanung anlegen oder aus SimBrief importieren.", 10, false, DeskTheme.Muted);
    private readonly Label telemetry = DeskTheme.Label("Warte auf Simulatordaten", 11, true);
    private readonly TrackPlot plot;
    private Form? mapWindow;
    private readonly System.Windows.Forms.Timer vatsimRefresh = new() { Interval = 30000 };
    private CancellationTokenSource? vatsimRequest;
    private bool vatsimEnabled;
    private TaxiNetwork? taxiNetwork;
    private sealed record TaxiTarget(string Name, GroundPoint Position)
    {
        public override string ToString() => Name;
    }
    private Airport? selectedMapAirport;
    private CancellationTokenSource? surfaceRequest;
    private AirportFeature[]? loadedSurface;
    private (string Code, double Lat, double Lon)? loadedSurfaceCenter;
    private AircraftPosition? latest;
    private readonly WeatherClient weather = new();
    private readonly Label airportDetail = DeskTheme.Label("Flughafen auf der Karte anklicken, um das METAR zu sehen.", 10, false, DeskTheme.Muted);
    private string? selectedAirport;
    private Airport? destination;

    public FlightBoard(AirportDirectory? airports, Action showPlan, Action showRadio)
    {
        this.airports = airports;
        plot = new TrackPlot(airports) { Dock = DockStyle.Fill, AccessibleName = "Interaktive Flugkarte" };
        var taxiTarget = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 155,
            Visible = false, AccessibleName = "Rollziel" };
        var taxiRoute = new Button { Text = "Rollweg anzeigen", AutoSize = true, Visible = false };
        var clearRoute = new Button { Text = "Rollweg löschen", AutoSize = true, Visible = false };
        DeskTheme.Button(taxiRoute);
        DeskTheme.Button(clearRoute);
        clearRoute.Click += (_, _) => { plot.SetTaxiRoute([]); airportDetail.Text = "Rollweg ausgeblendet"; };
        taxiRoute.Click += (_, _) =>
        {
            if (latest?.Motion is not { OnGround: true } || taxiTarget.SelectedItem is not TaxiTarget target || taxiNetwork is null)
            {
                airportDetail.Text = "Rollziel auswählen und Live-Position am Boden abwarten.";
                return;
            }
            var path = taxiNetwork.FindPath(new(latest.Latitude, latest.Longitude), target.Position);
            plot.SetTaxiRoute(path);
            airportDetail.Text = path.Count > 1 ? $"Rollvorschlag zu {target.Name} · keine ATC-Freigabe"
                : "Kein durchgehender Rollweg in den geladenen Vorfelddaten.";
        };

        void SetTaxiTargets(Airport airport, AirportFeature[] features)
        {
            taxiNetwork = new TaxiNetwork(features.Where(feature => feature.Kind is "taxiway" or "taxilane")
                .Select(feature => feature.Points.Select(point => new GroundPoint(point.Latitude, point.Longitude))));
            var stands = features.Where(feature => feature.Kind == "parking_position" && !string.IsNullOrEmpty(feature.Label))
                .GroupBy(feature => feature.Label, StringComparer.OrdinalIgnoreCase).Select(group => group.First())
                .OrderBy(feature => feature.Label, StringComparer.OrdinalIgnoreCase)
                .Select(feature => new TaxiTarget($"Stand {feature.Label}", new(feature.Points[0].Latitude, feature.Points[0].Longitude)));
            var runways = (airports?.Runways(airport.Code) ?? [])
                .Select(end => new TaxiTarget($"Nahe Piste {end.Designator}", new(end.Latitude, end.Longitude)));
            taxiTarget.Items.Clear();
            taxiTarget.Items.AddRange(runways.Concat(stands).ToArray());
            taxiTarget.Visible = taxiRoute.Visible = clearRoute.Visible = taxiTarget.Items.Count > 0;
            if (taxiTarget.Items.Count > 0) taxiTarget.SelectedIndex = 0;
        }

        plot.StandSelected += stand =>
        {
            selectedAirport = null;
            var position = stand.Points[0];
            string label = $"Stand {stand.Label}";
            var existing = taxiTarget.Items.Cast<TaxiTarget>().FirstOrDefault(target => target.Name == label);
            if (existing is not null) taxiTarget.SelectedItem = existing;
            airportDetail.Text = $"Standplatz {stand.Label ?? "ohne Kennung"} · {position.Latitude:F5}°, {position.Longitude:F5}°";
        };
        plot.AirportSelected += async airport =>
        {
            selectedAirport = airport.Code;
            selectedMapAirport = airport;
            airportDetail.Text = $"{airport.Code} · {airport.Name} · METAR wird geladen";
            try
            {
                var report = await weather.GetMetarAsync(airport.Code, CancellationToken.None);
                if (!IsDisposed && selectedAirport == airport.Code) airportDetail.Text = report;
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
            {
                if (!IsDisposed && selectedAirport == airport.Code) airportDetail.Text = $"{airport.Code} · METAR derzeit nicht verfügbar";
            }
        };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(24, 20, 24, 22) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var title = DeskTheme.Label("Flugübersicht", 24, true);
        title.Location = new Point(0, 0);
        route.Location = new Point(1, 43);
        details.Location = new Point(2, 78);
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        var flight = new Button { Text = "Flug planen", AutoSize = true };
        var radio = new Button { Text = "Funk öffnen", AutoSize = true };
        flight.Click += (_, _) => showPlan();
        radio.Click += (_, _) => showRadio();
        DeskTheme.Button(flight);
        DeskTheme.Button(radio, primary: true);
        buttons.Controls.AddRange([radio, flight]);
        header.Controls.AddRange([title, route, details, buttons]);
        header.Resize += (_, _) => buttons.Location = new Point(header.Width - buttons.PreferredSize.Width, 0);
        grid.Controls.Add(header, 0, 0);
        var mapHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var mapPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            BackColor = DeskTheme.Canvas, ForeColor = DeskTheme.Text, Margin = Padding.Empty };
        mapPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        mapPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        mapPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        mapPanel.Controls.Add(plot, 0, 0);
        mapHost.Controls.Add(mapPanel);
        grid.Controls.Add(mapHost, 0, 1);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 4, 0, 4) };
        var zoomOut = new Button { Text = "−", Width = 34, AccessibleName = "Karte verkleinern" };
        var zoomIn = new Button { Text = "+", Width = 34, AccessibleName = "Karte vergrößern" };
        var fit = new Button { Text = "Einpassen", AutoSize = true };
        foreach (var button in new[] { zoomOut, zoomIn, fit }) DeskTheme.Button(button);
        zoomOut.Click += (_, _) => plot.Zoom(0.7);
        zoomIn.Click += (_, _) => plot.Zoom(1.4);

        CheckBox Layer(string name, Action<bool> set)
        {
            var item = new CheckBox { Text = name, Checked = true, AutoSize = true, Margin = new Padding(8, 8, 0, 0) };
            item.CheckedChanged += (_, _) => { set(item.Checked); plot.Invalidate(); };
            return item;
        }
        var center = new Button { Text = "Flugzeug", AutoSize = true, AccessibleName = "Karte auf Flugzeug zentrieren" };
        DeskTheme.Button(center);
        center.Click += (_, _) => plot.CenterAircraft();
        var follow = new CheckBox { Text = "Flugzeug folgen", AutoSize = true, Margin = new Padding(8, 8, 0, 0) };
        follow.CheckedChanged += (_, _) => { plot.FollowAircraft = follow.Checked; plot.Invalidate(); };
        plot.ManualPan += () => follow.Checked = false;
        fit.Click += (_, _) => { follow.Checked = false; plot.Zoom(0); };
        var airportFeatures = new Button { Text = "Vorfeldkarte", AutoSize = true };
        DeskTheme.Button(airportFeatures);
        airportFeatures.Click += async (_, _) =>
        {
            if (plot.SurfaceMode)
            {
                surfaceRequest?.Cancel();
                plot.ClearSurface();
                plot.SetTaxiRoute([]);
                taxiTarget.Visible = taxiRoute.Visible = clearRoute.Visible = false;
                taxiNetwork = null;
                airportFeatures.Text = "Vorfeldkarte";
                airportDetail.Text = "";
                return;
            }

            Airport? airport = FindMapAirport();
            if (airport is null)
            {
                airportDetail.Text = "Flughafen auf der Karte auswählen oder SimConnect verbinden.";
                return;
            }
            bool nearby = latest is { } current &&
                AirportDirectory.DistanceNm(current.Latitude, current.Longitude, airport.Latitude, airport.Longitude) < 4;
            var key = (airport.Code, nearby ? Math.Round(latest!.Latitude, 3) : airport.Latitude,
                nearby ? Math.Round(latest!.Longitude, 3) : airport.Longitude);
            plot.SetSurface(airport, key.Item2, key.Item3, []);
            airportFeatures.Text = "Streckenkarte";
            if (loadedSurfaceCenter == key && loadedSurface is { } previous)
            {
                plot.SetSurface(airport, key.Item2, key.Item3, previous, resetView: false);
                SetTaxiTargets(airport, previous);
                airportDetail.Text = $"{airport.Code} · Vorfeldkarte";
                return;
            }

            using var request = new CancellationTokenSource();
            surfaceRequest = request;
            selectedAirport = null;
            airportDetail.Text = $"{airport.Code} · Vorfelddaten werden geladen …";
            try
            {
                var surface = await AirportFeatures.LoadAsync(key.Item2, key.Item3, request.Token);
                if (IsDisposed || request.IsCancellationRequested) return;
                loadedSurfaceCenter = key;
                loadedSurface = surface;
                plot.SetSurface(airport, key.Item2, key.Item3, surface, resetView: false);
                if (surface.Length > 0) SetTaxiTargets(airport, surface);
                airportDetail.Text = surface.Length > 0 ? $"{airport.Code} · Standplatz anklicken" : $"{airport.Code} · Keine Vorfelddaten";
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException or System.Xml.XmlException or FormatException)
            {
                if (!IsDisposed && !request.IsCancellationRequested) airportDetail.Text = $"{airport.Code} · Vorfelddaten derzeit nicht verfügbar";
            }
            finally
            {
                if (ReferenceEquals(surfaceRequest, request)) surfaceRequest = null;
            }
        };
        var detach = new Button { Text = "Kartenfenster", AutoSize = true };
        var showWindow = new Button { Text = "Kartenfenster anzeigen", AutoSize = true, Visible = false, Location = new Point(18, 18) };
        var keepAbove = new CheckBox { Text = "Im Vordergrund", AutoSize = true, Visible = false, Margin = new Padding(8, 8, 0, 0) };
        DeskTheme.Button(detach);
        DeskTheme.Button(showWindow);
        mapHost.Controls.Add(showWindow);
        keepAbove.CheckedChanged += (_, _) =>
        {
            if (mapWindow is { } window) window.TopMost = keepAbove.Checked;
        };
        showWindow.Click += (_, _) => mapWindow?.Activate();
        detach.Click += (_, _) =>
        {
            if (mapWindow is { } open)
            {
                open.Close();
                return;
            }
            var owner = FindForm();
            if (owner is null) return;
            var window = new Form { Text = "SkyControl · Live-Karte", StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(690, 660), MinimumSize = new Size(470, 420), BackColor = DeskTheme.Canvas,
                ForeColor = DeskTheme.Text, Padding = new Padding(12), ShowInTaskbar = false };
            mapWindow = window;
            window.Controls.Add(mapPanel);
            showWindow.Visible = true;
            detach.Text = "Andocken";
            keepAbove.Visible = true;
            window.TopMost = keepAbove.Checked;
            window.FormClosing += (_, args) =>
            {
                mapWindow = null;
                if (IsDisposed || Disposing || args.CloseReason is CloseReason.FormOwnerClosing or CloseReason.ApplicationExitCall) return;
                mapHost.Controls.Add(mapPanel);
                showWindow.Visible = false;
                detach.Text = "Kartenfenster";
                keepAbove.Visible = false;
            };
            window.Show(owner);
        };
        var online = new CheckBox { Text = "VATSIM-Piloten", AutoSize = true, Margin = new Padding(8, 8, 0, 0) };
        vatsimRefresh.Tick += async (_, _) => await RefreshPilotsAsync();
        online.CheckedChanged += async (_, _) =>
        {
            vatsimEnabled = online.Checked;
            if (!vatsimEnabled)
            {
                vatsimRefresh.Stop();
                vatsimRequest?.Cancel();
                plot.SetNetworkPilots([], null);
                return;
            }
            vatsimRefresh.Start();
            await RefreshPilotsAsync();
        };
        footer.Controls.AddRange([zoomOut, zoomIn, fit, center, airportFeatures, detach, follow, keepAbove, online,
            taxiTarget, taxiRoute, clearRoute,
            Layer("Flughäfen / Pisten", value => plot.ShowAirports = value),
            Layer("Orte", value => plot.ShowCities = value)]);
        mapPanel.Controls.Add(footer, 0, 1);
        var info = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        info.Controls.Add(telemetry, 0, 0);
        airportDetail.AutoSize = false;
        airportDetail.Dock = DockStyle.Fill;
        airportDetail.AutoEllipsis = true;
        info.Controls.Add(airportDetail, 0, 1);
        mapPanel.Controls.Add(info, 0, 2);
        Controls.Add(grid);
    }

    private async Task RefreshPilotsAsync()
    {
        if (!vatsimEnabled || !plot.Visible || vatsimRequest is not null) return;
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        vatsimRequest = request;
        try
        {
            var pilots = await VatsimTraffic.FetchAsync(request.Token);
            if (!IsDisposed && vatsimEnabled && !request.IsCancellationRequested) plot.SetNetworkPilots(pilots, "VATSIM");
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or InvalidDataException)
        {
            if (!IsDisposed && vatsimEnabled) plot.SetNetworkPilots([], "VATSIM · Daten derzeit nicht verfügbar");
        }
        finally
        {
            if (ReferenceEquals(vatsimRequest, request)) vatsimRequest = null;
        }
    }

    private Airport? FindMapAirport()
    {
        if (selectedMapAirport is not null) return selectedMapAirport;
        if (latest is not { } position) return destination;
        return airports?.MapAirports.Where(airport => airport.Type is "large_airport" or "medium_airport")
            .MinBy(airport => AirportDirectory.DistanceNm(position.Latitude, position.Longitude, airport.Latitude, airport.Longitude))
            ?? destination;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            surfaceRequest?.Cancel();
            vatsimRefresh.Dispose();
            vatsimEnabled = false;
            vatsimRequest?.Cancel();
            mapWindow?.Close();
        }
        base.Dispose(disposing);
    }

    public void SetPlan(FlightPlan plan, FlightRules rules)
    {
        route.Text = $"{plan.Departure}  →  {plan.Arrival}";
        details.Text = $"{plan.Callsign}  ·  {rules.ToString().ToUpperInvariant()}  ·  Start {plan.DepartureRunway ?? "offen"}  /  Landung {plan.ArrivalRunway ?? "offen"}";
        destination = airports?.Find(plan.Arrival);
        plot.SetPlan(airports?.Find(plan.Departure), destination, plan.Fixes, plan.ArrivalRunway);
    }

    public void UpdateAircraft(AircraftPosition? aircraft)
    {
        latest = aircraft;
        plot.SetAircraft(aircraft);
        if (aircraft is null)
        {
            telemetry.Text = "Keine Live-Position";
            return;
        }
        var motion = aircraft.Motion;
        string surface = motion is { OnGround: true } ? "Am Boden" : motion is not null ? "In der Luft" : "";
        string target = destination is null ? "" : $"  ·  Ziel {AirportDirectory.DistanceNm(aircraft.Latitude, aircraft.Longitude, destination.Latitude, destination.Longitude):F0} NM";
        telemetry.Text = $"{surface}  ·  {aircraft.AltitudeFeet:F0} ft  ·  {motion?.GroundSpeedKt:F0} kt  ·  Wind {motion?.WindFrom:000}° / {motion?.WindKt:F0} kt{target}";
    }

    private sealed class TrackPlot : Control
    {
        private readonly List<(double Lat, double Lon)> trail = [];
        private Airport? departure, arrival;
        private string? plannedArrivalRunway;
        private RunwayEnd? arrivalThreshold, oppositeThreshold;
        private IReadOnlyList<RouteFix> fixes = [];
        private const double MaxPixelsPerDegree = 300_000;
        private double zoom = 1, baseScale;
        private readonly System.Windows.Forms.Timer zoomSettled = new() { Interval = 180 };
        private PointF pan;
        private Point? dragFrom;
        private AircraftPosition? aircraft;

        private readonly AirportDirectory? airports;
        private readonly Airport[] mapAirports;
        private readonly StreetMapTiles streetMap;
        private readonly List<(Airport Airport, PointF Point)> airportMarkers = [];
        private Point mouseDown;
        private bool moved;
        private PointF? lastAircraftPoint;
        public bool ShowAirports { get; set; } = true;
        public bool FollowAircraft { get; set; }
        public event Action? ManualPan;
        public bool ShowCities { get; set; } = true;
        public event Action<Airport>? AirportSelected;
        public event Action<AirportFeature>? StandSelected;
        private readonly List<(AirportFeature Stand, PointF Point)> standMarkers = [];
        private (Airport Airport, double Lat, double Lon)? surfaceCenter;
        private AirportFeature[] surface = [];
        private IReadOnlyList<GroundPoint> taxiPath = [];
        private IReadOnlyList<NetworkPilot> networkPilots = [];
        private string? networkStatus;
        public bool SurfaceMode => surfaceCenter.HasValue;

        public void SetTaxiRoute(IReadOnlyList<GroundPoint> path)
        {
            taxiPath = path;
            Invalidate();
        }

        public void SetNetworkPilots(IReadOnlyList<NetworkPilot> pilots, string? status)
        {
            networkPilots = pilots;
            networkStatus = status;
            Invalidate();
        }

        public void SetSurface(Airport airport, double latitude, double longitude, AirportFeature[] features, bool resetView = true)
        {
            surfaceCenter = (airport, latitude, longitude);
            surface = features;
            if (resetView) Zoom(0);
            else Invalidate();
        }

        public void ClearSurface()
        {
            surfaceCenter = null;
            surface = [];
            Zoom(0);
        }

        public TrackPlot(AirportDirectory? airports)
        {
            this.airports = airports;
            streetMap = new StreetMapTiles(this);
            streetMap.SetDarkColors();
            mapAirports = airports?.MapAirports.Where(airport => airport.Type is "large_airport" or "medium_airport" or "small_airport").
                OrderBy(airport => airport.Type == "large_airport" ? 0 : airport.Type == "medium_airport" ? 1 : 2).ToArray() ?? [];
            DoubleBuffered = true;
            SetStyle(ControlStyles.Selectable, true);
            BackColor = DeskTheme.Terminal;
            ResizeRedraw = true;
            zoomSettled.Tick += (_, _) => { zoomSettled.Stop(); Invalidate(); };
        }

        public void CenterAircraft()
        {
            if (lastAircraftPoint is not { } point) return;
            pan = new PointF(pan.X + Width / 2f - point.X, pan.Y + Height / 2f - point.Y);
            Invalidate();
        }

        public void Zoom(double factor)
        {
            if (factor == 0)
            {
                zoom = 1;
                pan = PointF.Empty;
            }
            else ZoomAt(factor, new PointF(Width / 2f, (Height + 28) / 2f));
            Invalidate();
        }

        private void ZoomAt(double factor, PointF anchor)
        {
            double maximum = baseScale > 0 ? Math.Max(1, MaxPixelsPerDegree / baseScale) : 1;
            double next = Math.Clamp(zoom * factor, 0.2, maximum);
            if (next == zoom) return;
            zoomSettled.Stop();
            zoomSettled.Start();
            float ratio = (float)(next / zoom);
            float centerX = Width / 2f, centerY = (Height + 28) / 2f;
            pan = new PointF(anchor.X - centerX + (centerX + pan.X - anchor.X) * ratio,
                anchor.Y - centerY + (centerY + pan.Y - anchor.Y) * ratio);
            zoom = next;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            Focus();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ZoomAt(Math.Pow(1.25, e.Delta / 120d), e.Location);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            mouseDown = e.Location;
            moved = false;
            dragFrom = e.Location;
            Capture = true;
            Cursor = Cursors.SizeAll;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragFrom is not { } last) return;
            if (!moved && Math.Abs(e.X - mouseDown.X) + Math.Abs(e.Y - mouseDown.Y) < 4) return;
            if (!moved && FollowAircraft) ManualPan?.Invoke();
            moved = true;
            pan = new PointF(pan.X + e.X - last.X, pan.Y + e.Y - last.Y);
            dragFrom = e.Location;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || dragFrom is null) return;
            Capture = false;
            if (moved) return;
            var stand = standMarkers.OrderBy(marker => DistanceSquared(marker.Point, e.Location)).FirstOrDefault();
            if (stand.Stand is not null && DistanceSquared(stand.Point, e.Location) <= 81)
            {
                StandSelected?.Invoke(stand.Stand);
                return;
            }
            var hit = airportMarkers.OrderBy(marker => DistanceSquared(marker.Point, e.Location)).FirstOrDefault();
            if (hit.Airport is not null && DistanceSquared(hit.Point, e.Location) <= 100)
                AirportSelected?.Invoke(hit.Airport);

            static float DistanceSquared(PointF a, Point b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            dragFrom = null;
            Cursor = Cursors.Default;
        }

        public void SetPlan(Airport? from, Airport? to, IReadOnlyList<RouteFix> navlog, string? runway)
        {
            if (departure != from || arrival != to) trail.Clear();
            departure = from;
            arrival = to;
            plannedArrivalRunway = runway;
            arrivalThreshold = to is not null && runway is not null ? airports?.ResolveMappedRunway(to.Code, runway) : null;
            oppositeThreshold = to is not null && arrivalThreshold is { } end
                ? airports?.Runways(to.Code).FirstOrDefault(candidate => candidate.Designator == Reciprocal(end.Designator))
                : null;
            fixes = navlog;
            Invalidate();
        }

        private static string Reciprocal(string designator)
        {
            int reverse = (int.Parse(designator[..2]) + 17) % 36 + 1;
            return reverse.ToString("00") + (designator.EndsWith('L') ? "R" :
                designator.EndsWith('R') ? "L" : designator.EndsWith('C') ? "C" : "");
        }

        public void SetAircraft(AircraftPosition? current)
        {
            if (aircraft == current) return;
            aircraft = current;
            if (current is not null &&
                (trail.Count == 0 || AirportDirectory.DistanceNm(current.Latitude, current.Longitude, trail[^1].Lat, trail[^1].Lon) >= 0.08))
            {
                if (trail.Count == 420) trail.RemoveAt(0);
                trail.Add((current.Latitude, current.Longitude));
            }
            if (Visible) Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                zoomSettled.Dispose();
                streetMap.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            airportMarkers.Clear();
            standMarkers.Clear();
            lastAircraftPoint = null;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Width < 120 || Height < 110) return;
            var area = new Rectangle(0, 0, Width, Height);
            using var wash = new LinearGradientBrush(area, Color.FromArgb(12, 28, 43), Color.FromArgb(8, 18, 33), 62);
            g.FillRectangle(wash, area);


            using var light = new SolidBrush(DeskTheme.Text);
            using var muted = new SolidBrush(DeskTheme.Muted);
            using var signal = new SolidBrush(DeskTheme.Signal);
            using var small = new Font("Consolas", 9);
            var reference = surfaceCenter?.Lon ?? departure?.Longitude ?? aircraft?.Longitude ?? arrival?.Longitude ?? 0d;
            var points = new List<(double Lat, double Lon)>();
            if (departure is { } a) points.Add((a.Latitude, a.Longitude));
            if (arrival is { } b) points.Add((b.Latitude, b.Longitude));
            if (aircraft is { } p) points.Add((p.Latitude, p.Longitude));
            points.AddRange(fixes.Select(fix => (fix.Latitude, fix.Longitude)));
            if (points.Count == 0)
            {
                points.Add((15, -42));
                points.Add((67, 42));
            }

            double Wrap(double value) => LandMap.Wrap(value - reference);
            double minLat = points.Min(p => p.Lat), maxLat = points.Max(p => p.Lat);
            double minLon = points.Min(p => Wrap(p.Lon)), maxLon = points.Max(p => Wrap(p.Lon));
            double longitudeScale = Math.Max(.1, Math.Cos((minLat + maxLat) * Math.PI / 360));
            if (surfaceCenter is { } local)
            {
                minLon = maxLon = Wrap(local.Lon);
                minLat = maxLat = local.Lat;
                longitudeScale = Math.Max(.1, Math.Cos(local.Lat * Math.PI / 180));
            }
            double minimumSpan = SurfaceMode ? .032 : 2.4;
            baseScale = Math.Min(Math.Max(Width - 145, 60) / Math.Max(minimumSpan, (maxLon - minLon) * longitudeScale),
                (Height - 90) / Math.Max(minimumSpan, maxLat - minLat));
            double scale = Math.Min(baseScale * zoom, MaxPixelsPerDegree);
            if (FollowAircraft && aircraft is { } followed)
                pan = new PointF((float)(((minLon + maxLon) / 2 - Wrap(followed.Longitude)) * longitudeScale * scale),
                    (float)((followed.Latitude - (minLat + maxLat) / 2) * scale - 14));
            PointF Project(double lat, double normalizedLongitude) => new((float)(Width / 2.0 + pan.X + (normalizedLongitude - (minLon + maxLon) / 2) * longitudeScale * scale),
                (float)((Height + 28) / 2.0 + pan.Y - (lat - (minLat + maxLat) / 2) * scale));
            PointF Point(double lat, double lon) => Project(lat, Wrap(lon));
            LandMap.Draw(g, Project, reference);
            double centerLon = reference + (minLon + maxLon) / 2;
            double centerLat = (minLat + maxLat) / 2;
            double pxPerLon = longitudeScale * scale;
            double originX = Width / 2d + pan.X, originY = (Height + 28) / 2d + pan.Y;
            bool streetMapVisible = streetMap.Draw(g, area, (lat, lon) => Project(lat, lon - reference),
                centerLon - originX / pxPerLon, centerLon + (Width - originX) / pxPerLon,
                centerLat - (Height - originY) / scale, centerLat + originY / scale, pxPerLon, requestTiles: !zoomSettled.Enabled);
            if (SurfaceMode && ShowAirports) PaintSurface();
            PaintReferenceFeatures();
            if (SurfaceMode && taxiPath.Count > 1)
            {
                var taxiPoints = taxiPath.Select(point => Point(point.Latitude, point.Longitude)).ToArray();
                using var edge = new Pen(Color.FromArgb(185, 12, 17, 28), 7) { LineJoin = LineJoin.Round };
                using var taxiRoute = new Pen(Color.FromArgb(248, 207, 119), 3.5f) { LineJoin = LineJoin.Round };
                g.DrawLines(edge, taxiPoints);
                g.DrawLines(taxiRoute, taxiPoints);
            }

            void PaintSurface()
            {
                using var pavement = new SolidBrush(Color.FromArgb(38, 58, 71));
                using var terminal = new SolidBrush(Color.FromArgb(68, 91, 107));
                using var taxi = new Pen(Color.FromArgb(103, 214, 208), 1.3f);
                using var standBrush = new SolidBrush(Color.FromArgb(139, 202, 252));
                var labelCells = new HashSet<(int X, int Y)>();
                foreach (var feature in surface.OrderBy(item => item.Kind == "apron" ? 0 : item.Kind == "parking_position" ? 2 : 1))
                {
                    var geometry = feature.Points.Select(p => Point(p.Latitude, p.Longitude)).ToArray();
                    PointF label = geometry[geometry.Length / 2];
                    switch (feature.Kind)
                    {
                        case "taxiway" or "taxilane":
                            g.DrawLines(taxi, geometry);
                            if (scale < 10000) continue;
                            break;
                        case "apron":
                            g.FillPolygon(pavement, geometry);
                            continue;
                        case "terminal" or "hangar":
                            g.FillPolygon(terminal, geometry);
                            label = new PointF(geometry.Average(p => p.X), geometry.Average(p => p.Y));
                            break;
                        case "parking_position":
                            if (!area.Contains((int)label.X, (int)label.Y) || scale < 9000) continue;
                            g.FillEllipse(standBrush, label.X - 3, label.Y - 3, 6, 6);
                            standMarkers.Add((feature, label));
                            label = new PointF(label.X + 4, label.Y + 3);
                            break;
                    }
                    if (feature.Label is { Length: > 0 } name && area.Contains((int)label.X, (int)label.Y) &&
                        labelCells.Add(((int)label.X / 37, (int)label.Y / 18)))
                        g.DrawString(name, small, feature.Kind == "parking_position" ? standBrush : light, label);
                }
            }

            void PaintReferenceFeatures()
            {
                bool VisiblePoint(PointF point) => point.X >= 12 && point.Y >= 65 && point.X < Width - 46 && point.Y < Height - 43;
                var labels = new HashSet<(int X, int Y)>();
                bool Reserve(PointF point) => labels.Add(((int)point.X / 68, (int)point.Y / 29));
                if (ShowAirports)
                {
                    using var markerBrush = new SolidBrush(Color.FromArgb(132, 203, 226));
                    using var runwayStroke = new Pen(Color.FromArgb(210, 230, 231), 3);
                    foreach (var airport in mapAirports)
                    {
                        if (airport == departure || airport == arrival ||
                            scale < (airport.Type == "large_airport" ? 5 : airport.Type == "medium_airport" ? 45 : 160)) continue;
                        var point = Point(airport.Latitude, airport.Longitude);
                        if (!VisiblePoint(point)) continue;
                        g.FillEllipse(markerBrush, point.X - 2, point.Y - 2, 4, 4);
                        airportMarkers.Add((airport, point));
                        if (Reserve(point)) g.DrawString(airport.Code, small, markerBrush, point.X + 4, point.Y - 12);
                        DrawRunways(airport);
                    }
                    if (departure is { } from) DrawRunways(from);
                    if (arrival is { } to && to != departure) DrawRunways(to);
                    if (surfaceCenter is { } localAirport && localAirport.Airport != departure && localAirport.Airport != arrival)
                        DrawRunways(localAirport.Airport, drawOffscreenEnds: true);

                    void DrawRunways(Airport airport, bool drawOffscreenEnds = false)
                    {
                        if (scale < 230 || airports is null) return;
                        var ends = airports.Runways(airport.Code);
                        foreach (var end in ends)
                        {
                            string opposite = Reciprocal(end.Designator);
                            if (string.CompareOrdinal(end.Designator, opposite) >= 0) continue;
                            var otherEnd = ends.FirstOrDefault(candidate => candidate.Designator == opposite);
                            if (otherEnd is null) continue;
                            PointF start = Point(end.Latitude, end.Longitude), finish = Point(otherEnd.Latitude, otherEnd.Longitude);
                            if (!drawOffscreenEnds && !VisiblePoint(start) && !VisiblePoint(finish)) continue;
                            g.DrawLine(runwayStroke, start, finish);
                            if (scale >= 550)
                            {
                                g.DrawString(end.Designator, small, light, start.X + 4, start.Y + 1);
                                g.DrawString(otherEnd.Designator, small, light, finish.X + 4, finish.Y + 1);
                            }
                        }
                    }
                }
                if (ShowCities)
                {
                    foreach (var city in LandMap.Cities)
                    {
                        var point = Point(city.Lat, city.Lon);
                        if (!VisiblePoint(point) || !Reserve(point)) continue;
                        g.FillEllipse(muted, point.X - 1, point.Y - 1, 2, 2);
                        g.DrawString(city.Name, small, muted, point.X + 4, point.Y + 3);
                    }
                }
            }
            using (var grid = new Pen(Color.FromArgb(SurfaceMode ? 7 : 22, 0, 229, 255)))
            {
                for (int x = 0; x < Width; x += 48) g.DrawLine(grid, x, 0, x, Height);
                for (int y = 0; y < Height; y += 48) g.DrawLine(grid, 0, y, Width, y);
            }
            DeskTheme.Brackets(g, new Rectangle(6, 6, Width - 13, Height - 13), DeskTheme.Accent);
            g.DrawString(surfaceCenter is { } selected ? $"{selected.Airport.Code} · VORFELDKARTE" : "LIVE-KARTE",
                small, light, 30, 21);
            g.DrawString(fixes.Count > 0 ? $"SimBrief-Route · {fixes.Count} Wegpunkte" : "GPS-Spur / Direktlinie", small, muted, 30, 41);
            if (aircraft is { } liveFix)
                g.DrawString($"{liveFix.Latitude:F3}°  {liveFix.Longitude:F3}°", small, muted, 30, Height - 38);

            var path = new List<PointF>();
            if (departure is { } origin) path.Add(Point(origin.Latitude, origin.Longitude));
            path.AddRange(fixes.Where(fix => fix.Ident != departure?.Code && fix.Ident != arrival?.Code)
                .Select(fix => Point(fix.Latitude, fix.Longitude)));
            if (fixes.Count == 0 && arrival is { } destination)
                path.Add(Point(destination.Latitude, destination.Longitude));
            if (!SurfaceMode && path.Count > 1)
            {
                using var planned = new Pen(DeskTheme.Signal, 2) { DashStyle = fixes.Count == 0 ? DashStyle.Dash : DashStyle.Solid };
                g.DrawLines(planned, path.ToArray());
            }
            if (!SurfaceMode && ShowAirports && plannedArrivalRunway is not null)
            {
                if (arrivalThreshold is { } threshold && oppositeThreshold is { } opposite)
                {
                    var touchdown = Point(threshold.Latitude, threshold.Longitude);
                    var farEnd = Point(opposite.Latitude, opposite.Longitude);
                    double runwayNm = AirportDirectory.DistanceNm(threshold.Latitude, threshold.Longitude,
                        opposite.Latitude, opposite.Longitude);
                    if (runwayNm > 0.05)
                    {
                        float extension = (float)(5 / runwayNm);
                        var final = new PointF(touchdown.X + (touchdown.X - farEnd.X) * extension,
                            touchdown.Y + (touchdown.Y - farEnd.Y) * extension);
                        using var finalPen = new Pen(Color.FromArgb(255, 205, 103), 2) { DashStyle = DashStyle.Dash };
                        g.DrawLine(finalPen, final, touchdown);
                        if (area.Contains((int)touchdown.X, (int)touchdown.Y) && runwayNm * scale / 60 >= 8)
                            g.DrawEllipse(finalPen, touchdown.X - 4, touchdown.Y - 4, 8, 8);
                    }
                    g.DrawString($"Piste {threshold.Designator} · verlängerte Mittellinie", small, muted, 30, 77);
                }
                else
                    g.DrawString($"Piste {plannedArrivalRunway} · keine eindeutige Bahngeometrie", small, muted, 30, 77);
            }
            PointF? previousLabel = null;
            foreach (var fix in SurfaceMode ? Array.Empty<RouteFix>() : fixes)
            {
                if (fix.Ident == departure?.Code || fix.Ident == arrival?.Code) continue;
                var point = Point(fix.Latitude, fix.Longitude);
                if (point.X < 10 || point.Y < 62 || point.X > Width - 55 || point.Y > Height - 25) continue;
                g.FillEllipse(signal, point.X - 2, point.Y - 2, 4, 4);
                if (previousLabel is { } prior && Math.Abs(prior.X - point.X) < 45 && Math.Abs(prior.Y - point.Y) < 19) continue;
                g.DrawString(fix.Ident, small, muted, point.X + 3, point.Y + 4);
                previousLabel = point;
            }
            if (trail.Count > 1)
            {
                using var trailGlow = new Pen(Color.FromArgb(60, DeskTheme.Accent), 8f) { LineJoin = LineJoin.Round };
                using var stroke = new Pen(DeskTheme.Accent, 2.2f) { LineJoin = LineJoin.Round };
                var displayedTrail = trail.Select(p => Point(p.Lat, p.Lon));
                if (aircraft is { } current && (current.Latitude, current.Longitude) != trail[^1])
                    displayedTrail = displayedTrail.Append(Point(current.Latitude, current.Longitude));
                var trailPoints = displayedTrail.ToArray();
                g.DrawLines(trailGlow, trailPoints);
                g.DrawLines(stroke, trailPoints);
            }
            if (networkStatus is not null)
            {
                using var pilotBrush = new SolidBrush(Color.FromArgb(129, 224, 164));
                var usedLabels = new HashSet<(int, int)>();
                int visiblePilots = 0;
                foreach (var pilot in networkPilots)
                {
                    var position = Point(pilot.Latitude, pilot.Longitude);
                    if (!area.Contains((int)position.X, (int)position.Y)) continue;
                    visiblePilots++;
                    g.FillEllipse(pilotBrush, position.X - 3, position.Y - 3, 6, 6);
                    if (usedLabels.Add(((int)position.X / 100, (int)position.Y / 22)))
                        g.DrawString($"{pilot.Callsign} · {pilot.AltitudeFeet:0} ft", small, pilotBrush, position.X + 6, position.Y - 10);
                }
                g.DrawString(networkStatus == "VATSIM" ? $"{visiblePilots} VATSIM-Piloten im Ausschnitt" : networkStatus,
                    small, pilotBrush, 30, 59);
            }
            string mapSource = streetMapVisible || SurfaceMode ? "© OpenStreetMap contributors" : "Natural Earth";
            using var sourceBackground = new SolidBrush(Color.FromArgb(218, 10, 21, 32));
            var sourceSize = g.MeasureString(mapSource, small);
            g.FillRectangle(sourceBackground, 24, Height - 25, sourceSize.Width + 12, 19);
            g.DrawString(mapSource, small, light, 30, Height - 22);
            double lengthNm = Math.Pow(10, Math.Floor(Math.Log10(7500 / scale)));
            float lengthPx = (float)(lengthNm * scale / 60);
            using (var scalePen = new Pen(DeskTheme.Muted))
                g.DrawLine(scalePen, Width - 27 - lengthPx, Height - 28, Width - 27, Height - 28);
            g.DrawString($"{lengthNm:0.##} NM", small, muted, Width - 75, Height - 46);
            Place(departure);
            Place(arrival);
            if (aircraft is { } live)
            {
                var position = Point(live.Latitude, live.Longitude);
                lastAircraftPoint = position;
                var saved = g.Save();
                g.TranslateTransform(position.X, position.Y);
                g.RotateTransform((float)(live.Motion?.HeadingTrue ?? 0));
                using var halo = new SolidBrush(Color.FromArgb(60, 0, 229, 255));
                g.FillEllipse(halo, -17, -17, 34, 34);
                g.FillPolygon(signal, [new PointF(0, -10), new PointF(7, 7), new PointF(0, 3), new PointF(-7, 7)]);
                g.Restore(saved);
            }

            void Place(Airport? airport)
            {
                if (airport is null) return;
                var point = Point(airport.Latitude, airport.Longitude);
                if (!area.Contains((int)point.X, (int)point.Y)) return;
                airportMarkers.Add((airport, point));
                g.FillEllipse(light, point.X - 4, point.Y - 4, 8, 8);
                g.DrawString(airport.Code, small, light, point.X + 7, point.Y - 18);
            }
        }
    }
}


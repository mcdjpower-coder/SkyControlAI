using System.Drawing.Drawing2D;
using SkyControl;

internal sealed class FlightBoard : UserControl
{
    private readonly AirportDirectory? airports;
    private readonly Label route = DeskTheme.Label("Kein Flugplan aktiv", 18, true);
    private readonly Label details = DeskTheme.Label("Flugplan in der Flugplanung anlegen oder aus SimBrief importieren.", 10, false, DeskTheme.Muted);
    private readonly Label telemetry = DeskTheme.Label("Warte auf Simulatordaten", 11, true);
    private readonly TrackPlot plot;
    private readonly TerrainMap terrain;
    private Airport? terrainAirport;
    private AircraftPosition? latest;
    private readonly WeatherClient weather = new();
    private readonly Label airportDetail = DeskTheme.Label("Flughafen auf der Karte anklicken, um das METAR zu sehen.", 10, false, DeskTheme.Muted);
    private string? selectedAirport;
    private Airport? destination;

    public FlightBoard(AirportDirectory? airports, Action showPlan, Action showRadio)
    {
        this.airports = airports;
        terrain = new TerrainMap(airports) { Dock = DockStyle.Fill, Visible = false };
        plot = new TrackPlot(airports) { Dock = DockStyle.Fill, AccessibleName = "Interaktive Flugkarte" };
        plot.TrafficSelected += target =>
        {
            selectedAirport = null;
            string altitude = target.OnGround ? "am Boden" : $"{target.AltitudeFeet:0} ft";
            airportDetail.Text = $"{target.Label} · {target.Model ?? "Flugzeugtyp nicht gemeldet"} · {altitude} · {target.Latitude:F4}°, {target.Longitude:F4}°";
        };
        plot.AirportSelected += async airport =>
        {
            selectedAirport = airport.Code;
            terrainAirport = airport;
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
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(24, 20, 24, 22) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 49));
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
        mapHost.Controls.AddRange([terrain, plot]);
        grid.Controls.Add(mapHost, 0, 1);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var zoomOut = new Button { Text = "−", Width = 34, AccessibleName = "Karte verkleinern" };
        var zoomIn = new Button { Text = "+", Width = 34, AccessibleName = "Karte vergrößern" };
        var fit = new Button { Text = "Einpassen", AutoSize = true };
        foreach (var button in new[] { zoomOut, zoomIn, fit }) DeskTheme.Button(button);
        zoomOut.Click += (_, _) => plot.Zoom(0.7);
        zoomIn.Click += (_, _) => plot.Zoom(1.4);
        fit.Click += (_, _) => plot.Zoom(0);
        CheckBox Layer(string name, Action<bool> set)
        {
            var item = new CheckBox { Text = name, Checked = true, AutoSize = true, Margin = new Padding(8, 8, 0, 0) };
            item.CheckedChanged += (_, _) => { set(item.Checked); plot.Invalidate(); };
            return item;
        }
        var center = new Button { Text = "Flugzeug", AutoSize = true, AccessibleName = "Karte auf Flugzeug zentrieren" };
        DeskTheme.Button(center);
        center.Click += (_, _) => plot.CenterAircraft();
        var switchMap = new Button { Text = "3D-Gelände", AutoSize = true };
        DeskTheme.Button(switchMap);
        switchMap.Click += async (_, _) =>
        {
            bool showTerrain = !terrain.Visible;
            terrain.Visible = showTerrain;
            plot.Visible = !showTerrain;
            switchMap.Text = showTerrain ? "2D-Flugkarte" : "3D-Gelände";
            zoomOut.Enabled = zoomIn.Enabled = fit.Enabled = center.Enabled = !showTerrain;
            if (!showTerrain) return;
            terrain.BringToFront();
            var nearest = latest is { } position
                ? airports?.MapAirports.Where(airport => airport.Type is "large_airport" or "medium_airport")
                    .MinBy(airport => AirportDirectory.DistanceNm(position.Latitude, position.Longitude, airport.Latitude, airport.Longitude))
                : null;
            if ((terrainAirport ?? nearest ?? destination) is { } selected) await terrain.ShowAirportAsync(selected);
        };
        footer.Controls.AddRange([zoomOut, zoomIn, fit, center, switchMap,
            Layer("Flughäfen / Pisten", value => plot.ShowAirports = value),
            Layer("Verkehr", value => plot.ShowTraffic = value),
            Layer("Orte", value => plot.ShowCities = value)]);
        grid.Controls.Add(footer, 0, 2);
        var info = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        info.Controls.Add(telemetry, 0, 0);
        airportDetail.AutoSize = false;
        airportDetail.Dock = DockStyle.Fill;
        airportDetail.AutoEllipsis = true;
        info.Controls.Add(airportDetail, 0, 1);
        grid.Controls.Add(info, 0, 3);
        Controls.Add(grid);
    }

    public void SetPlan(FlightPlan plan, FlightRules rules)
    {
        route.Text = $"{plan.Departure}  →  {plan.Arrival}";
        details.Text = $"{plan.Callsign}  ·  {rules.ToString().ToUpperInvariant()}  ·  Start {plan.DepartureRunway ?? "offen"}  /  Landung {plan.ArrivalRunway ?? "offen"}";
        destination = airports?.Find(plan.Arrival);
        plot.SetPlan(airports?.Find(plan.Departure), destination, plan.Fixes);
    }

    public void UpdateTraffic(IEnumerable<TrafficAircraft> traffic, string status) => plot.SetTraffic(traffic, status);
    public void UpdateAircraft(AircraftPosition? aircraft)
    {
        latest = aircraft;
        terrain.UpdateAircraft(aircraft);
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
        private IReadOnlyList<RouteFix> fixes = [];
        private double zoom = 1;
        private PointF pan;
        private Point? dragFrom;
        private AircraftPosition? aircraft;

        private readonly AirportDirectory? airports;
        private readonly Airport[] mapAirports;
        private readonly List<(Airport Airport, PointF Point)> airportMarkers = [];
        private readonly List<(TrafficAircraft Target, PointF Point)> trafficMarkers = [];
        private uint? selectedTraffic;
        public event Action<TrafficAircraft>? TrafficSelected;
        private TrafficAircraft[] traffic = [];
        private string trafficStatus = "warte auf MSFS";
        private Point mouseDown;
        private bool moved;
        private PointF? lastAircraftPoint;
        public bool ShowAirports { get; set; } = true;
        public bool ShowTraffic { get; set; } = true;
        public bool ShowCities { get; set; } = true;
        public event Action<Airport>? AirportSelected;

        public TrackPlot(AirportDirectory? airports)
        {
            this.airports = airports;
            mapAirports = airports?.MapAirports.Where(airport => airport.Type is "large_airport" or "medium_airport" or "small_airport").
                OrderBy(airport => airport.Type == "large_airport" ? 0 : airport.Type == "medium_airport" ? 1 : 2).ToArray() ?? [];
            DoubleBuffered = true;
            SetStyle(ControlStyles.Selectable, true);
            BackColor = DeskTheme.Terminal;
            ResizeRedraw = true;
        }

        public void SetTraffic(IEnumerable<TrafficAircraft> sample, string status)
        {
            var next = sample.ToArray();
            if (trafficStatus == status && traffic.SequenceEqual(next)) return;
            trafficStatus = status;
            traffic = next;
            if (Visible && ShowTraffic) Invalidate();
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
            double next = Math.Clamp(zoom * factor, 0.2, 100);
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
            var target = trafficMarkers.OrderBy(marker => DistanceSquared(marker.Point, e.Location)).FirstOrDefault();
            if (target.Target is not null && DistanceSquared(target.Point, e.Location) <= 81)
            {
                selectedTraffic = target.Target.Id;
                TrafficSelected?.Invoke(target.Target);
                Invalidate();
                return;
            }
            selectedTraffic = null;
            Invalidate();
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

        public void SetPlan(Airport? from, Airport? to, IReadOnlyList<RouteFix> navlog)
        {
            if (departure != from || arrival != to) trail.Clear();
            departure = from;
            arrival = to;
            fixes = navlog;
            Invalidate();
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

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            airportMarkers.Clear();
            trafficMarkers.Clear();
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
            var reference = departure?.Longitude ?? aircraft?.Longitude ?? arrival?.Longitude ?? 0d;
            var points = new List<(double Lat, double Lon)>(trail);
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
            double scale = Math.Min(Math.Max(Width - 145, 60) / Math.Max(2.4, (maxLon - minLon) * longitudeScale),
                (Height - 90) / Math.Max(2.4, maxLat - minLat)) * zoom;
            PointF Project(double lat, double normalizedLongitude) => new((float)(Width / 2.0 + pan.X + (normalizedLongitude - (minLon + maxLon) / 2) * longitudeScale * scale),
                (float)((Height + 28) / 2.0 + pan.Y - (lat - (minLat + maxLat) / 2) * scale));
            PointF Point(double lat, double lon) => Project(lat, Wrap(lon));
            LandMap.Draw(g, Project, reference);
            PaintReferenceFeatures();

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

                    void DrawRunways(Airport airport)
                    {
                        if (scale < 230 || airports is null) return;
                        var ends = airports.Runways(airport.Code);
                        foreach (var end in ends)
                        {
                            int reverse = (int.Parse(end.Designator[..2]) + 17) % 36 + 1;
                            string opposite = reverse.ToString("00") + (end.Designator.EndsWith('L') ? "R" :
                                end.Designator.EndsWith('R') ? "L" : end.Designator.EndsWith('C') ? "C" : "");
                            if (string.CompareOrdinal(end.Designator, opposite) >= 0) continue;
                            var otherEnd = ends.FirstOrDefault(candidate => candidate.Designator == opposite);
                            if (otherEnd is null) continue;
                            PointF start = Point(end.Latitude, end.Longitude), finish = Point(otherEnd.Latitude, otherEnd.Longitude);
                            if (!VisiblePoint(start) && !VisiblePoint(finish)) continue;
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
            using (var grid = new Pen(Color.FromArgb(22, 0, 229, 255)))
            {
                for (int x = 0; x < Width; x += 48) g.DrawLine(grid, x, 0, x, Height);
                for (int y = 0; y < Height; y += 48) g.DrawLine(grid, 0, y, Width, y);
            }
            DeskTheme.Brackets(g, new Rectangle(6, 6, Width - 13, Height - 13), DeskTheme.Accent);
            g.DrawString("LIVE-KARTE · NATURAL EARTH", small, light, 30, 21);
            g.DrawString(fixes.Count > 0 ? $"SimBrief-Route · {fixes.Count} Wegpunkte" : "GPS-Spur / Direktlinie", small, muted, 30, 41);
            if (aircraft is { } liveFix)
                g.DrawString($"{liveFix.Latitude:F3}°  {liveFix.Longitude:F3}°", small, muted, 30, Height - 38);

            var path = new List<PointF>();
            if (departure is { } origin) path.Add(Point(origin.Latitude, origin.Longitude));
            path.AddRange(fixes.Select(fix => Point(fix.Latitude, fix.Longitude)));
            if (arrival is { } destination) path.Add(Point(destination.Latitude, destination.Longitude));
            if (path.Count > 1)
            {
                using var planned = new Pen(DeskTheme.Signal, 2) { DashStyle = fixes.Count == 0 ? DashStyle.Dash : DashStyle.Solid };
                g.DrawLines(planned, path.ToArray());
            }
            PointF? previousLabel = null;
            foreach (var fix in fixes)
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
                var trailPoints = trail.Select(p => Point(p.Lat, p.Lon)).ToArray();
                g.DrawLines(trailGlow, trailPoints);
                g.DrawLines(stroke, trailPoints);
            }
            if (ShowTraffic)
            {
                using var trafficStroke = new Pen(Color.FromArgb(250, 184, 101), 1.4f);
                using var trafficText = new SolidBrush(trafficStroke.Color);
                int visible = 0;
                var labelCells = new HashSet<(int X, int Y)>();
                foreach (var target in traffic)
                {
                    var mark = Point(target.Latitude, target.Longitude);
                    if (!area.Contains((int)mark.X, (int)mark.Y)) continue;
                    visible++;
                    trafficMarkers.Add((target, mark));
                    g.DrawPolygon(trafficStroke, [new PointF(mark.X, mark.Y - 5), new PointF(mark.X + 5, mark.Y),
                        new PointF(mark.X, mark.Y + 5), new PointF(mark.X - 5, mark.Y)]);
                    bool selected = target.Id == selectedTraffic;
                    if (selected)
                        g.DrawEllipse(trafficStroke, mark.X - 9, mark.Y - 9, 18, 18);
                    var cell = ((int)mark.X / 120, (int)mark.Y / 26);
                    if (selected || (target.Callsign is not null || !target.OnGround) && labelCells.Add(cell))
                    {
                        string altitude = target.OnGround ? "GND" : $"{target.AltitudeFeet:0} ft";
                        g.DrawString($"{target.Label} · {altitude}", small, trafficText, mark.X + 7, mark.Y - 8);
                    }
                }
                g.DrawString($"MSFS-Verkehr · {trafficStatus} · {visible} im Ausschnitt", small, trafficText, 30, Height - 21);
            }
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


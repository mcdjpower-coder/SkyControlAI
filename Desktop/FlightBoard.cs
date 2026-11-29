using System.Drawing.Drawing2D;
using SkyControl;

internal sealed class FlightBoard : UserControl
{
    private readonly AirportDirectory? airports;
    private readonly Label route = DeskTheme.Label("Kein Flugplan aktiv", 18, true);
    private readonly Label details = DeskTheme.Label("Flugplan in der Flugplanung anlegen oder aus SimBrief importieren.", 10, false, DeskTheme.Muted);
    private readonly Label telemetry = DeskTheme.Label("Warte auf Simulatordaten", 11, true);
    private readonly TrackPlot plot = new() { Dock = DockStyle.Fill, AccessibleName = "Streckenskizze" };
    private Airport? destination;

    public FlightBoard(AirportDirectory? airports, Action showPlan, Action showRadio)
    {
        this.airports = airports;
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(24, 20, 24, 22) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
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
        grid.Controls.Add(plot, 0, 1);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var zoomOut = new Button { Text = "−", Width = 34, AccessibleName = "Karte verkleinern" };
        var zoomIn = new Button { Text = "+", Width = 34, AccessibleName = "Karte vergrößern" };
        var fit = new Button { Text = "Einpassen", AutoSize = true };
        foreach (var button in new[] { zoomOut, zoomIn, fit }) DeskTheme.Button(button);
        zoomOut.Click += (_, _) => plot.Zoom(0.7);
        zoomIn.Click += (_, _) => plot.Zoom(1.4);
        fit.Click += (_, _) => plot.Zoom(0);
        footer.Controls.AddRange([zoomOut, zoomIn, fit, telemetry]);
        grid.Controls.Add(footer, 0, 2);
        Controls.Add(grid);
    }

    public void SetPlan(FlightPlan plan, FlightRules rules)
    {
        route.Text = $"{plan.Departure}  →  {plan.Arrival}";
        details.Text = $"{plan.Callsign}  ·  {rules.ToString().ToUpperInvariant()}  ·  Start {plan.DepartureRunway ?? "offen"}  /  Landung {plan.ArrivalRunway ?? "offen"}";
        destination = airports?.Find(plan.Arrival);
        plot.SetPlan(airports?.Find(plan.Departure), destination, plan.Fixes);
    }

    public void UpdateAircraft(AircraftPosition? aircraft)
    {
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

        public TrackPlot()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.Selectable, true);
            BackColor = DeskTheme.Terminal;
            ResizeRedraw = true;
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
            double next = Math.Clamp(zoom * factor, 0.2, 7);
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
            dragFrom = e.Location;
            Capture = true;
            Cursor = Cursors.SizeAll;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragFrom is not { } last) return;
            pan = new PointF(pan.X + e.X - last.X, pan.Y + e.Y - last.Y);
            dragFrom = e.Location;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) Capture = false;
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
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Width < 120 || Height < 110) return;
            var area = new Rectangle(0, 0, Width, Height);
            using var wash = new LinearGradientBrush(area, Color.FromArgb(8, 24, 52), Color.FromArgb(2, 6, 16), 62);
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
                g.DrawString("Warte auf Flugplan oder GPS-Position", small, muted, 30, 30);
                return;
            }

            double Wrap(double value) => LandMap.Wrap(value - reference);
            double minLat = points.Min(p => p.Lat), maxLat = points.Max(p => p.Lat);
            double minLon = points.Min(p => Wrap(p.Lon)), maxLon = points.Max(p => Wrap(p.Lon));
            double longitudeScale = Math.Max(.1, Math.Cos((minLat + maxLat) * Math.PI / 360));
            double scale = Math.Min((Width - 145) / Math.Max(2.4, (maxLon - minLon) * longitudeScale),
                (Height - 90) / Math.Max(2.4, maxLat - minLat)) * zoom;
            PointF Project(double lat, double normalizedLongitude) => new((float)(Width / 2.0 + pan.X + (normalizedLongitude - (minLon + maxLon) / 2) * longitudeScale * scale),
                (float)((Height + 28) / 2.0 + pan.Y - (lat - (minLat + maxLat) / 2) * scale));
            PointF Point(double lat, double lon) => Project(lat, Wrap(lon));
            LandMap.Draw(g, Project, reference);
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
            Place(departure);
            Place(arrival);
            if (aircraft is { } live)
            {
                var position = Point(live.Latitude, live.Longitude);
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
                g.FillEllipse(light, point.X - 4, point.Y - 4, 8, 8);
                g.DrawString(airport.Code, small, light, point.X + 7, point.Y - 18);
            }
        }
    }
}


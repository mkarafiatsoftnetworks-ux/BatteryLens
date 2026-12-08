using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BatteryLens.App.Controls;

/// <summary>
/// The capacity ruler: one scale from 0 to the design capacity, with the full-charge capacity
/// and the remaining charge drawn on it and marked with their values. The part of the design
/// capacity the battery has lost is hatched. Missing values are simply not drawn. The bar is
/// the large version of the <see cref="BatteryCell"/> on the battery cards: same body, cap and fills.
/// </summary>
public sealed class CapacityRuler : FrameworkElement
{
    private const double LabelRowHeight = 28;
    private const double BarTop = 32;
    private const double BarHeight = 24;
    private const double TickTop = BarTop + BarHeight + 4;
    private const double TickHeight = 4;
    private const double TickLabelTop = TickTop + TickHeight + 3;

    public static readonly DependencyProperty DesignProperty = RegValue(nameof(Design));
    public static readonly DependencyProperty FullProperty = RegValue(nameof(Full));
    public static readonly DependencyProperty RemainingProperty = RegValue(nameof(Remaining));

    /// <summary>0 to 1 while the fills travel from their previous lengths to the new ones.</summary>
    private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register("Progress", typeof(double), typeof(CapacityRuler),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private static DependencyProperty RegValue(string name) =>
        DependencyProperty.Register(name, typeof(double?), typeof(CapacityRuler),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((CapacityRuler)d).OnValueChanged()));

    // Fill lengths as fractions of the width: where the travel started and where it ends.
    private double _fullFrom, _fullTo, _nowFrom, _nowTo;

    private double Progress => (double)GetValue(ProgressProperty);
    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    // The fill lengths last painted, as fractions of the width.
    private double _paintedFull, _paintedNow;
    private bool _pending;

    /// <summary>
    /// A new battery or a refresh changed the values. Design, Full and Remaining change one
    /// after another in the same pass, so the travel is started once, after all three, from the
    /// lengths actually on screen. With Windows animation effects off the fills jump.
    /// </summary>
    private void OnValueChanged()
    {
        UpdateName();
        if (_pending) return;
        _pending = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, StartTravel);
    }

    private void StartTravel()
    {
        _pending = false;
        var max = CellGeometry.Max(Design, Full, Remaining);
        double Frac(double? v) => max is > 0 && v is { } x ? Math.Clamp(x / max.Value, 0, 1) : 0;
        _fullFrom = _paintedFull;
        _nowFrom = _paintedNow;
        _fullTo = Frac(Full);
        _nowTo = Frac(Remaining);
        if (Motion.Reduced || !IsLoaded || !IsVisible)
        {
            BeginAnimation(ProgressProperty, null);
            _fullFrom = _fullTo;
            _nowFrom = _nowTo;
            SetValue(ProgressProperty, 1.0);
            InvalidateVisual();
            return;
        }
        BeginAnimation(ProgressProperty, new DoubleAnimation(0, 1, Motion.Focal) { EasingFunction = Motion.Arrive });
    }

    public static readonly DependencyProperty UnitProperty = Reg(nameof(Unit), typeof(string), "mWh");
    public static readonly DependencyProperty TrackBrushProperty = Reg(nameof(TrackBrush), typeof(Brush), Brushes.Gray);
    public static readonly DependencyProperty HatchBrushProperty = Reg(nameof(HatchBrush), typeof(Brush), Brushes.DarkGray);
    public static readonly DependencyProperty FullBrushProperty = Reg(nameof(FullBrush), typeof(Brush), Brushes.SlateGray);
    public static readonly DependencyProperty NowBrushProperty = Reg(nameof(NowBrush), typeof(Brush), Brushes.LightBlue);
    public static readonly DependencyProperty StrongBrushProperty = Reg(nameof(StrongBrush), typeof(Brush), Brushes.White);
    public static readonly DependencyProperty MutedBrushProperty = Reg(nameof(MutedBrush), typeof(Brush), Brushes.Gray);
    public static readonly DependencyProperty OutlineBrushProperty = Reg(nameof(OutlineBrush), typeof(Brush), Brushes.Gray);
    public static readonly DependencyProperty DisplayFontProperty = Reg(nameof(DisplayFont), typeof(FontFamily), null);
    public static readonly DependencyProperty FlowMarkBrushProperty = Reg(nameof(FlowMarkBrush), typeof(Brush), Brushes.Transparent);
    public static readonly DependencyProperty PlugBrushProperty = Reg(nameof(PlugBrush), typeof(Brush), Brushes.LightGreen);
    public static readonly DependencyProperty UnplugBrushProperty = Reg(nameof(UnplugBrush), typeof(Brush), Brushes.Khaki);
    public static readonly DependencyProperty DimBrushProperty = Reg(nameof(DimBrush), typeof(Brush), Brushes.Transparent);
    public static readonly DependencyProperty LostProperty = Reg(nameof(Lost), typeof(string), "");
    public static readonly DependencyProperty LostBrushProperty = Reg(nameof(LostBrush), typeof(Brush), Brushes.Khaki);

    /// <summary>+1 charging, -1 discharging, 0 neither: drives the chevron drift.</summary>
    public static readonly DependencyProperty FlowProperty = DependencyProperty.Register(nameof(Flow), typeof(int), typeof(CapacityRuler),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => CellMotion.UpdateFlow((UIElement)d, (int)e.NewValue)));

    /// <summary>The selected battery's last charger event; a fresh one plays the plug-in / unplug moment.</summary>
    public static readonly DependencyProperty PulseProperty = DependencyProperty.Register(nameof(Pulse), typeof(PowerPulse), typeof(CapacityRuler),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => CellMotion.MaybePlay((UIElement)d, (PowerPulse?)e.NewValue)));

    private static DependencyProperty Reg(string name, Type type, object? fallback) =>
        DependencyProperty.Register(name, type, typeof(CapacityRuler),
            new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((CapacityRuler)d).UpdateName()));

    public double? Design { get => (double?)GetValue(DesignProperty); set => SetValue(DesignProperty, value); }
    public double? Full { get => (double?)GetValue(FullProperty); set => SetValue(FullProperty, value); }
    public double? Remaining { get => (double?)GetValue(RemainingProperty); set => SetValue(RemainingProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public Brush TrackBrush { get => (Brush)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush HatchBrush { get => (Brush)GetValue(HatchBrushProperty); set => SetValue(HatchBrushProperty, value); }
    public Brush FullBrush { get => (Brush)GetValue(FullBrushProperty); set => SetValue(FullBrushProperty, value); }
    public Brush NowBrush { get => (Brush)GetValue(NowBrushProperty); set => SetValue(NowBrushProperty, value); }
    public Brush StrongBrush { get => (Brush)GetValue(StrongBrushProperty); set => SetValue(StrongBrushProperty, value); }
    public Brush MutedBrush { get => (Brush)GetValue(MutedBrushProperty); set => SetValue(MutedBrushProperty, value); }
    public Brush OutlineBrush { get => (Brush)GetValue(OutlineBrushProperty); set => SetValue(OutlineBrushProperty, value); }
    /// <summary>The display face for the Now / Full charge / Design figures.</summary>
    public FontFamily? DisplayFont { get => (FontFamily?)GetValue(DisplayFontProperty); set => SetValue(DisplayFontProperty, value); }
    public Brush FlowMarkBrush { get => (Brush)GetValue(FlowMarkBrushProperty); set => SetValue(FlowMarkBrushProperty, value); }
    public Brush PlugBrush { get => (Brush)GetValue(PlugBrushProperty); set => SetValue(PlugBrushProperty, value); }
    public Brush UnplugBrush { get => (Brush)GetValue(UnplugBrushProperty); set => SetValue(UnplugBrushProperty, value); }
    /// <summary>Laid over the parts of the bar outside the hovered figure.</summary>
    public Brush DimBrush { get => (Brush)GetValue(DimBrushProperty); set => SetValue(DimBrushProperty, value); }
    /// <summary>Capacity lost to wear, for example "2,675 mWh · 11.8 %"; drawn at the right of the label row.</summary>
    public string Lost { get => (string)GetValue(LostProperty); set => SetValue(LostProperty, value); }
    public Brush LostBrush { get => (Brush)GetValue(LostBrushProperty); set => SetValue(LostBrushProperty, value); }
    public int Flow { get => (int)GetValue(FlowProperty); set => SetValue(FlowProperty, value); }
    public PowerPulse? Pulse { get => (PowerPulse?)GetValue(PulseProperty); set => SetValue(PulseProperty, value); }

    // ---- Hover: a figure and the stretch of the bar it stands for light up together ---------

    private string? _hover;
    private readonly List<(string Key, Rect Area)> _hits = [];
    private double _hitNowX = -1, _hitFullX = -1, _hitBodyRight;

    private static string Explain(string key) => key switch
    {
        "now" => "Now: the energy in the battery at this moment (the light fill).",
        "full" => "Full charge: the most this battery can hold today (the light and darker fills together).",
        _ => "Design: what the battery held when new (the whole cell). The hatched end is capacity it has lost.",
    };

    private string? HitTest(Point p)
    {
        foreach (var (key, area) in _hits)
            if (area.Contains(p)) return key;
        if (p.Y < BarTop - 2 || p.Y > BarTop + BarHeight + 2 || p.X < 0 || p.X > _hitBodyRight) return null;
        if (_hitNowX >= 0 && p.X <= _hitNowX) return "now";
        if (_hitFullX >= 0 && p.X <= _hitFullX) return "full";
        return Design is null ? null : "design";
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var key = HitTest(e.GetPosition(this));
        if (key == _hover) return;
        _hover = key;
        ToolTip = key is null ? null : Explain(key);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover is null) return;
        _hover = null;
        ToolTip = null;
        InvalidateVisual();
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    public CapacityRuler()
    {
        SnapsToDevicePixels = true;
        UpdateName();
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, TickLabelTop + 16);

    private string N(double v) => v.ToString("N0", CultureInfo.CurrentCulture);

    private void UpdateName()
    {
        var parts = new List<string>();
        if (Remaining is { } r) parts.Add($"now {N(r)}");
        if (Full is { } f) parts.Add($"full charge {N(f)}");
        if (Design is { } d) parts.Add($"design {N(d)}");
        if (!string.IsNullOrEmpty(Lost)) parts.Add($"lost to wear {Lost}");
        AutomationProperties.SetName(this, parts.Count == 0
            ? "Capacity not reported"
            : $"Capacity in {Unit}: {string.Join(", ", parts)}");
    }

    private FormattedText Text(string s, Brush brush, bool bold, double size = 11.5, bool display = false)
    {
        var family = display && DisplayFont is { } df ? df : TextElement.GetFontFamily(this);
        var typeface = new Typeface(family, FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);
        return new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    /// <summary>A marker label: the name in bold, the value muted, ending at the marker line.</summary>
    private (FormattedText Name, FormattedText Value, double Width) Label(string name, string value)
    {
        var n = Text(name + "  ", MutedBrush, bold: false, size: 12);
        var v = Text(value, StrongBrush, bold: true, size: 17, display: true);
        return (n, v, n.WidthIncludingTrailingWhitespace + v.Width);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        if (w < 40) return;
        _hits.Clear();
        _hitNowX = _hitFullX = -1;
        // Transparent ground so the whole area, gaps included, takes the pointer.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

        var scale = CellGeometry.Max(Design, Full, Remaining);
        if (scale is not > 0)
        {
            dc.DrawText(Text("Capacity not reported by this battery", MutedBrush, bold: false), new Point(0, BarTop - 2));
            return;
        }
        var max = scale.Value;
        // The scale runs along the cell body; the terminal cap sits past the design capacity.
        var bw = w - BatteryCell.CapWidthFor(BarHeight) - 2;
        double X(double v) => Math.Round(Math.Clamp(v / max, 0, 1) * bw);

        // The cell: track, the lost part hatched, full-charge and charge-now fills, outline, cap.
        var t = Progress;
        _paintedFull = Full is null ? 0 : Lerp(_fullFrom, _fullTo, t);
        _paintedNow = Remaining is null ? 0 : Lerp(_nowFrom, _nowTo, t);
        var bodyRect = new Rect(0, BarTop, bw, BarHeight);
        BatteryCell.DrawCell(dc, (Full is null ? -1 : _paintedFull, _paintedNow, true), bodyRect, Design is not null,
            TrackBrush, HatchBrush, FullBrush, NowBrush, OutlineBrush,
            new BatteryCell.CellFx(Flow, CellMotion.GetFlowPhase(this), FlowMarkBrush, Pulse, CellMotion.GetPulseProgress(this), PlugBrush, UnplugBrush));
        _hitBodyRight = bw;
        if (Remaining is not null) _hitNowX = Math.Round(_paintedNow * bw);
        if (Full is not null) _hitFullX = Math.Round(_paintedFull * bw);

        // Hovered figure: the rest of the bar dims, its own stretch keeps full colour and gets a bright outline.
        if (_hover is not null)
        {
            var end = _hover switch { "now" => _hitNowX, "full" => _hitFullX, _ => bw };
            if (end >= 0)
            {
                var r = BatteryCell.RadiusFor(BarHeight);
                dc.PushClip(new RectangleGeometry(bodyRect, r, r));
                if (end < bw) dc.DrawRectangle(DimBrush, null, new Rect(end, BarTop, bw - end, BarHeight));
                dc.Pop();
                var hl = new Pen(StrongBrush, 2);
                hl.Freeze();
                dc.DrawRoundedRectangle(null, hl, new Rect(1, BarTop + 1, Math.Max(2, end - 2), BarHeight - 2), r, r);
            }
        }

        // Ticks on a round step, about five across the scale; up to the last reported value when the design is unknown.
        var tickEnd = Design ?? max * 0.88;
        var step = NiceStep(tickEnd / 5);
        var tickPen = new Pen(MutedBrush, 1);
        tickPen.Freeze();
        var lastLabelEnd = double.NegativeInfinity;
        for (var v = 0.0; v <= tickEnd + 0.5; v += step)
        {
            var x = Math.Min(X(v), bw - 1.5) + 0.5;
            dc.DrawLine(tickPen, new Point(x, TickTop), new Point(x, TickTop + TickHeight));
            var tl = Text(N(v), MutedBrush, bold: false, size: 11);
            var left = v == 0 ? 0 : Math.Min(x - tl.Width / 2, bw - tl.Width);
            if (left > lastLabelEnd + 8)
            {
                dc.DrawText(tl, new Point(left, TickLabelTop));
                lastLabelEnd = left + tl.Width;
            }
        }

        // Markers: each label ends at its line. Labels that would collide are merged.
        var markers = new List<(double X, string Name, string Value, string Key)>();
        // Now and Full charge markers ride on the animated fill ends, so tick and fill never part.
        if (Remaining is { } rv) markers.Add((Math.Round(_paintedNow * bw), "Now", N(rv), "now"));
        if (Full is { } f) markers.Add((Math.Round(_paintedFull * bw), "Full charge", N(f), "full"));
        if (Design is { } d) markers.Add((X(d), "Design", $"{N(d)} {Unit}", "design"));
        else if (markers.Count > 0) markers[^1] = markers[^1] with { Value = $"{markers[^1].Value} {Unit}" };

        var linePen = new Pen(StrongBrush, 1);
        linePen.Freeze();

        // Each label normally ends at its own marker line. If any two would overlap (marks close
        // together, or a narrow window), all labels go on one legend line from the left instead,
        // and the marker lines start below it.
        var labels = markers.Select(m => (m.X, L: Label(m.Name, m.Value), m.Key)).ToList();

        // "Lost to wear" keeps the right end of the label row. Marker labels that would reach into
        // it switch to the legend line; if even the legend is too long, the lost figure is left out
        // (the Wear row in the Condition table carries the same figure).
        FormattedText? lostName = null, lostValue = null;
        var lostLeft = w;
        if (!string.IsNullOrEmpty(Lost))
        {
            lostName = Text("Lost to wear  ", MutedBrush, bold: false, size: 12);
            lostValue = Text(Lost, LostBrush, bold: true, size: 16, display: true);
            lostLeft = w - lostName.WidthIncludingTrailingWhitespace - lostValue.Width;
        }

        var fits = true;
        var prevEnd = double.NegativeInfinity;
        foreach (var (x, l, _) in labels)
        {
            var left = x - 5 - l.Width;
            if (left < 0 || left < prevEnd + 12 || x - 5 > lostLeft - 20) { fits = false; break; }
            prevEnd = x;
        }
        var legendEnd = labels.Count == 0 ? 0 : labels.Sum(l => l.L.Width + 18) - 18;
        var showLost = lostValue is not null && (fits || legendEnd <= lostLeft - 20);

        foreach (var (x0, _, _) in labels)
        {
            var x = Math.Min(x0, bw - 1.5) + 0.5;
            dc.DrawLine(linePen, new Point(x, fits ? 2 : LabelRowHeight), new Point(x, BarTop + BarHeight));
        }

        if (Design is null)
        {
            var note = Text("Design capacity not reported", MutedBrush, bold: false, size: 12);
            var noteLeft = w - note.Width;
            var labelsEnd = fits ? labels.Select(l => l.X).DefaultIfEmpty(0).Max() : legendEnd + 18;
            if (noteLeft > labelsEnd + 16) dc.DrawText(note, new Point(noteLeft, LabelRowHeight - note.Height - 4));
        }

        if (fits)
        {
            foreach (var (x0, l, key) in labels)
            {
                var x = Math.Min(x0, bw - 1.5) + 0.5;
                DrawLabel(dc, l, x - 5 - l.Width, key);
            }
        }
        else
        {
            var cursor = 0.0;
            foreach (var (_, l, key) in labels)
            {
                DrawLabel(dc, l, cursor, key);
                cursor += l.Width + 18;
            }
        }

        if (showLost)
        {
            // On the same baseline as the marker figures.
            var baseline = labels.Count > 0 ? labels[0].L.Value.Baseline : lostValue!.Baseline;
            dc.DrawText(lostName!, new Point(lostLeft, baseline - lostName!.Baseline));
            dc.DrawText(lostValue!, new Point(lostLeft + lostName.WidthIncludingTrailingWhitespace, baseline - lostValue!.Baseline));
        }
    }

    /// <summary>A figure label, its hit area, and its hover state: the others fade back, this one is underlined.</summary>
    private void DrawLabel(DrawingContext dc, (FormattedText Name, FormattedText Value, double Width) l, double left, string key)
    {
        var area = new Rect(left - 4, 0, l.Width + 8, LabelRowHeight);
        _hits.Add((key, area));
        var dimmed = _hover is not null && _hover != key;
        if (dimmed) dc.PushOpacity(0.45);
        // Baselines aligned: the small name sits on the figure's baseline.
        dc.DrawText(l.Value, new Point(left + l.Name.WidthIncludingTrailingWhitespace, 0));
        dc.DrawText(l.Name, new Point(left, l.Value.Baseline - l.Name.Baseline));
        if (dimmed) dc.Pop();
        if (_hover == key)
            dc.DrawRectangle(StrongBrush, null, new Rect(left, l.Value.Baseline + 4, l.Width, 2));
    }

    private static double NiceStep(double raw)
    {
        if (raw <= 0) return 1;
        var mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var f = raw / mag;
        var nice = f < 1.5 ? 1 : f < 3.5 ? 2 : f < 7.5 ? 5 : 10;
        return nice * mag;
    }
}

/// <summary>
/// The health ramp: a fixed 0-100 % scale split at 75 % and 80 % (Replace, Fair, Good) with a
/// marker at the battery's health, so two packs can be compared by eye.
/// </summary>
public sealed class HealthRamp : FrameworkElement
{
    public static readonly DependencyProperty PercentProperty = DependencyProperty.Register(nameof(Percent), typeof(double?), typeof(HealthRamp),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((HealthRamp)d).OnPercentChanged()));

    private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register("Progress", typeof(double), typeof(HealthRamp),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private double _from, _to;
    private bool _hasShown;

    /// <summary>The marker slides from where it is drawn to the new health; it jumps with animation effects off.</summary>
    private void OnPercentChanged()
    {
        if (Percent is not { } p) return;
        var target = Math.Clamp(p / 100, 0, 1);
        var t = (double)GetValue(ProgressProperty);
        var current = _from + (_to - _from) * t;
        _to = target;
        if (!_hasShown || Motion.Reduced || !IsLoaded)
        {
            _hasShown = true;
            BeginAnimation(ProgressProperty, null);
            _from = target;
            SetValue(ProgressProperty, 1.0);
            InvalidateVisual();
            return;
        }
        _from = current;
        BeginAnimation(ProgressProperty, new DoubleAnimation(0, 1, Motion.Focal) { EasingFunction = Motion.Arrive });
    }
    public static readonly DependencyProperty WornBrushProperty = Reg(nameof(WornBrush), typeof(Brush), Brushes.IndianRed);
    public static readonly DependencyProperty FairBrushProperty = Reg(nameof(FairBrush), typeof(Brush), Brushes.Khaki);
    public static readonly DependencyProperty GoodBrushProperty = Reg(nameof(GoodBrush), typeof(Brush), Brushes.DarkSeaGreen);
    public static readonly DependencyProperty MarkerBrushProperty = Reg(nameof(MarkerBrush), typeof(Brush), Brushes.White);
    public static readonly DependencyProperty MutedBrushProperty = Reg(nameof(MutedBrush), typeof(Brush), Brushes.Gray);

    private static DependencyProperty Reg(string name, Type type, object? fallback) =>
        DependencyProperty.Register(name, type, typeof(HealthRamp),
            new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));

    public double? Percent { get => (double?)GetValue(PercentProperty); set => SetValue(PercentProperty, value); }
    public Brush WornBrush { get => (Brush)GetValue(WornBrushProperty); set => SetValue(WornBrushProperty, value); }
    public Brush FairBrush { get => (Brush)GetValue(FairBrushProperty); set => SetValue(FairBrushProperty, value); }
    public Brush GoodBrush { get => (Brush)GetValue(GoodBrushProperty); set => SetValue(GoodBrushProperty, value); }
    public Brush MarkerBrush { get => (Brush)GetValue(MarkerBrushProperty); set => SetValue(MarkerBrushProperty, value); }
    public Brush MutedBrush { get => (Brush)GetValue(MutedBrushProperty); set => SetValue(MutedBrushProperty, value); }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    public HealthRamp()
    {
        SnapsToDevicePixels = true;
        AutomationProperties.SetName(this, "Health scale: Replace below 75 %, Fair 75 to 80 %, Good 80 % and up");
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width, 34);

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        if (w < 40) return;
        const double top = 6, h = 6;
        dc.PushClip(new RectangleGeometry(new Rect(0, top, w, h), 3, 3));
        dc.DrawRectangle(WornBrush, null, new Rect(0, top, w * 0.75, h));
        dc.DrawRectangle(FairBrush, null, new Rect(w * 0.75, top, w * 0.05, h));
        dc.DrawRectangle(GoodBrush, null, new Rect(w * 0.8, top, w * 0.2, h));
        dc.Pop();

        if (Percent is { } p)
        {
            var t = (double)GetValue(ProgressProperty);
            var x = (_hasShown ? _from + (_to - _from) * t : Math.Clamp(p / 100, 0, 1)) * w;
            dc.DrawRoundedRectangle(MarkerBrush, null, new Rect(Math.Clamp(x - 2, 0, w - 4), 0, 4, 18), 2, 2);
        }

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        FormattedText T(string s) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 11, MutedBrush, dpi);
        dc.DrawText(T("Replace below 75 %"), new Point(0, 18));
        var good = T("Good, 80 %+");
        dc.DrawText(good, new Point(Math.Max(w * 0.8 + 2, w - good.Width), 18));
    }
}

/// <summary>
/// The window's motion rules: one focal duration, one arrival curve, and the Windows
/// "Animation effects" setting, which turns spatial movement off.
/// </summary>
public static class Motion
{
    /// <summary>True when Windows animation effects are off (Settings, Accessibility, Visual effects).</summary>
    public static bool Reduced => !SystemParameters.ClientAreaAnimation || ForcedOff;

    /// <summary>The opposite of <see cref="Reduced"/>, for XAML triggers.</summary>
    public static bool AnimationsOn => !Reduced;

    /// <summary>BATTERYLENS_REDUCE_MOTION=1 turns movement off for this app only.</summary>
    private static readonly bool ForcedOff = Environment.GetEnvironmentVariable("BATTERYLENS_REDUCE_MOTION") == "1";

    /// <summary>The capacity ruler and health marker travel: an authored, but short, arrival.</summary>
    public static readonly Duration Focal = new(TimeSpan.FromMilliseconds(480));

    /// <summary>Natural deceleration, no bounce.</summary>
    public static readonly IEasingFunction Arrive = Freeze(new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 });

    private static IEasingFunction Freeze(ExponentialEase e) { e.Freeze(); return e; }
}

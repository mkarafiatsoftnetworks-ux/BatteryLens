using System.Windows;
using System.Windows.Media;

namespace BatteryLens.App.Controls;

/// <summary>
/// BatteryLens's signature mark: a battery cell drawn to scale. The body's length is the design
/// capacity (relative to the largest pack listed, through <see cref="Scale"/>); inside it the
/// charge now is filled, the rest of the full-charge capacity is plain, and the capacity the
/// pack has lost is hatched, exactly as on the capacity ruler. Decorative: the same figures are
/// written out next to it, so it has no automation peer.
/// </summary>
public sealed class BatteryCell : FrameworkElement
{
    private const double CapGap = 2;
    private const double Inset = 2;
    private const double HatchSpacing = 6;

    /// <summary>The terminal cap grows with the body, so the large ruler reads as the same cell enlarged.</summary>
    public static double CapWidthFor(double height) => Math.Max(3, Math.Round(height * 0.2));
    public static double RadiusFor(double height) => Math.Clamp(Math.Round(height * 0.18), 2.5, 6);

    public static readonly DependencyProperty DesignProperty = Reg(nameof(Design), typeof(double?), null);
    public static readonly DependencyProperty FullProperty = Reg(nameof(Full), typeof(double?), null);
    public static readonly DependencyProperty RemainingProperty = Reg(nameof(Remaining), typeof(double?), null);
    public static readonly DependencyProperty ScaleProperty = Reg(nameof(Scale), typeof(double), 1.0);
    public static readonly DependencyProperty TrackBrushProperty = Reg(nameof(TrackBrush), typeof(Brush), Brushes.Gray);
    public static readonly DependencyProperty HatchBrushProperty = Reg(nameof(HatchBrush), typeof(Brush), Brushes.DarkGray);
    public static readonly DependencyProperty FullBrushProperty = Reg(nameof(FullBrush), typeof(Brush), Brushes.SlateGray);
    public static readonly DependencyProperty NowBrushProperty = Reg(nameof(NowBrush), typeof(Brush), Brushes.LightBlue);
    public static readonly DependencyProperty OutlineBrushProperty = Reg(nameof(OutlineBrush), typeof(Brush), Brushes.Gray);
    public static readonly DependencyProperty FlowMarkBrushProperty = Reg(nameof(FlowMarkBrush), typeof(Brush), Brushes.Transparent);
    public static readonly DependencyProperty PlugBrushProperty = Reg(nameof(PlugBrush), typeof(Brush), Brushes.LightGreen);
    public static readonly DependencyProperty UnplugBrushProperty = Reg(nameof(UnplugBrush), typeof(Brush), Brushes.Khaki);

    /// <summary>+1 charging, -1 discharging, 0 neither: drives the chevron drift.</summary>
    public static readonly DependencyProperty FlowProperty = DependencyProperty.Register(nameof(Flow), typeof(int), typeof(BatteryCell),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => CellMotion.UpdateFlow((UIElement)d, (int)e.NewValue)));

    /// <summary>The last charger event; a fresh one plays the plug-in / unplug moment.</summary>
    public static readonly DependencyProperty PulseProperty = DependencyProperty.Register(nameof(Pulse), typeof(PowerPulse), typeof(BatteryCell),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => CellMotion.MaybePlay((UIElement)d, (PowerPulse?)e.NewValue)));

    private static DependencyProperty Reg(string name, Type type, object? fallback) =>
        DependencyProperty.Register(name, type, typeof(BatteryCell),
            new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));

    public double? Design { get => (double?)GetValue(DesignProperty); set => SetValue(DesignProperty, value); }
    public double? Full { get => (double?)GetValue(FullProperty); set => SetValue(FullProperty, value); }
    public double? Remaining { get => (double?)GetValue(RemainingProperty); set => SetValue(RemainingProperty, value); }
    /// <summary>Body length as a share of the available width, 0 to 1.</summary>
    public double Scale { get => (double)GetValue(ScaleProperty); set => SetValue(ScaleProperty, value); }
    public Brush TrackBrush { get => (Brush)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush HatchBrush { get => (Brush)GetValue(HatchBrushProperty); set => SetValue(HatchBrushProperty, value); }
    public Brush FullBrush { get => (Brush)GetValue(FullBrushProperty); set => SetValue(FullBrushProperty, value); }
    public Brush NowBrush { get => (Brush)GetValue(NowBrushProperty); set => SetValue(NowBrushProperty, value); }
    public Brush OutlineBrush { get => (Brush)GetValue(OutlineBrushProperty); set => SetValue(OutlineBrushProperty, value); }
    public Brush FlowMarkBrush { get => (Brush)GetValue(FlowMarkBrushProperty); set => SetValue(FlowMarkBrushProperty, value); }
    public Brush PlugBrush { get => (Brush)GetValue(PlugBrushProperty); set => SetValue(PlugBrushProperty, value); }
    public Brush UnplugBrush { get => (Brush)GetValue(UnplugBrushProperty); set => SetValue(UnplugBrushProperty, value); }
    public int Flow { get => (int)GetValue(FlowProperty); set => SetValue(FlowProperty, value); }
    public PowerPulse? Pulse { get => (PowerPulse?)GetValue(PulseProperty); set => SetValue(PulseProperty, value); }

    public BatteryCell()
    {
        SnapsToDevicePixels = true;
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 160 : availableSize.Width, Height is > 0 and var h ? h : 16);

    protected override void OnRender(DrawingContext dc)
    {
        var h = ActualHeight;
        var bodyWidth = Math.Round(Math.Clamp(Scale, 0, 1) * (ActualWidth - CapWidthFor(h) - CapGap));
        if (bodyWidth < 12 || h < 4) return;
        DrawCell(dc, CellGeometry.Fills(Design, Full, Remaining), new Rect(0, 0, bodyWidth, h), Design is not null,
            TrackBrush, HatchBrush, FullBrush, NowBrush, OutlineBrush,
            new CellFx(Flow, CellMotion.GetFlowPhase(this), FlowMarkBrush, Pulse, CellMotion.GetPulseProgress(this), PlugBrush, UnplugBrush));
    }

    /// <summary>The motion layered on a cell: chevron flow and the charger pulse.</summary>
    internal readonly record struct CellFx(int Flow, double Phase, Brush FlowMark, PowerPulse? Pulse, double PulseProgress, Brush Plug, Brush Unplug);

    /// <summary>
    /// Draws a whole cell in <paramref name="outer"/> (the body; the cap goes past its right edge):
    /// outline, fills inset inside it, and the terminal cap. Without a design capacity the end of
    /// the pack is unknown, so the outline is dashed and there is no cap.
    /// </summary>
    internal static void DrawCell(DrawingContext dc, (double Full, double Now, bool Known) f, Rect outer, bool endKnown,
        Brush track, Brush hatch, Brush full, Brush now, Brush outlineBrush, CellFx? fx = null)
    {
        var h = outer.Height;
        var r = RadiusFor(h);
        var body = new Rect(outer.Left + 0.5, outer.Top + 0.5, outer.Width - 1, h - 1);
        var inset = h >= 12 ? Inset : 1;
        var inner = new Rect(body.Left + inset, body.Top + inset, Math.Max(0, body.Width - 2 * inset), Math.Max(0, body.Height - 2 * inset));
        DrawFill(dc, f, inner, Math.Max(1, r - inset), endKnown, track, hatch, full, now);
        if (fx is { } m && f.Known)
            CellMotion.DrawFlow(dc, new Rect(inner.Left, inner.Top, Math.Round(f.Now * inner.Width), inner.Height), m.Flow, m.Phase, m.FlowMark);

        var outline = new Pen(outlineBrush, h >= 24 ? 1.5 : 1);
        if (!endKnown) outline.DashStyle = new DashStyle([3, 2], 0);
        outline.Freeze();
        dc.DrawRoundedRectangle(null, outline, body, r, r);
        var cap = Rect.Empty;
        if (endKnown)
        {
            var capHeight = Math.Round(h * 0.5);
            var capWidth = CapWidthFor(h);
            cap = new Rect(outer.Right + CapGap, outer.Top + Math.Round((h - capHeight) / 2), capWidth, capHeight);
            dc.DrawRoundedRectangle(outlineBrush, null, cap, capWidth / 3, capWidth / 3);
        }
        if (fx is { } p)
            CellMotion.DrawPulse(dc, p.Pulse, p.PulseProgress, inner, body, cap, r, p.Plug, p.Unplug);
    }

    /// <summary>
    /// Paints track, hatched loss, full-charge and charge-now fills inside a cell body. A negative
    /// Full means the full-charge capacity is unknown: then no loss and no full-charge fill are drawn.
    /// </summary>
    private static void DrawFill(DrawingContext dc, (double Full, double Now, bool Known) f, Rect body, double radius, bool lossKnown,
        Brush track, Brush hatch, Brush full, Brush now)
    {
        if (body.Width <= 0 || body.Height <= 0) return;
        dc.PushClip(new RectangleGeometry(body, radius, radius));
        dc.DrawRectangle(track, null, body);
        if (f.Known && f.Full >= 0 && lossKnown)
        {
            var hatchPen = new Pen(hatch, 1);
            hatchPen.Freeze();
            var lossStart = body.Left + f.Full * body.Width;
            dc.PushClip(new RectangleGeometry(new Rect(lossStart, body.Top, Math.Max(0, body.Right - lossStart), body.Height)));
            for (var x = lossStart - body.Height; x < body.Right; x += HatchSpacing)
                dc.DrawLine(hatchPen, new Point(x, body.Bottom), new Point(x + body.Height, body.Top));
            dc.Pop();
        }
        if (f.Known && f.Full >= 0)
            dc.DrawRectangle(full, null, new Rect(body.Left, body.Top, Math.Round(f.Full * body.Width), body.Height));
        if (f.Known)
            dc.DrawRectangle(now, null, new Rect(body.Left, body.Top, Math.Round(f.Now * body.Width), body.Height));
        dc.Pop();
    }
}

/// <summary>Shared arithmetic for the cell on the cards and the capacity ruler.</summary>
internal static class CellGeometry
{
    /// <summary>Full-charge and charge-now as shares of the design capacity (or of the largest value reported).</summary>
    /// <summary>
    /// The value the body's end stands for. Without a design capacity the end is unknown: the
    /// largest reported value then takes 88 % of the body, so the drawing never implies a pack
    /// at full health.
    /// </summary>
    public static double? Max(double? design, double? full, double? remaining) =>
        design is > 0 ? design : (full ?? remaining) is > 0 and var v ? v / 0.88 : null;

    public static (double Full, double Now, bool Known) Fills(double? design, double? full, double? remaining)
    {
        var max = Max(design, full, remaining);
        if (max is not > 0) return (0, 0, false);
        double Frac(double? v) => v is { } x ? Math.Clamp(x / max.Value, 0, 1) : 0;
        // Without a full-charge figure, nothing is known about lost capacity: -1 draws neither.
        return (full is null ? -1 : Frac(full), Frac(remaining), true);
    }
}

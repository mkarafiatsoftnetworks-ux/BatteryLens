using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BatteryLens.App.Controls;

/// <summary>What just happened to the charger, for the one-off plug-in / unplug animation.</summary>
public enum PowerPulseKind { None, PluggedIn, Unplugged }

/// <summary>A charger event and when it was seen. Only a fresh pulse plays (switching batteries never replays an old one).</summary>
public sealed record PowerPulse(PowerPulseKind Kind, DateTime AtUtc);

/// <summary>
/// The cell's power motion, shared by the battery cards and the capacity bar:
/// <list type="bullet">
/// <item>Flow: chevrons inside the charge fill drift toward the terminal while charging and away
/// from it while discharging. With Windows animation effects off they stay put, still pointing
/// the right way, so the direction never depends on movement.</item>
/// <item>Pulse: one authored moment when the charger is connected (green light runs in from the
/// terminal) or removed (amber light runs out to it). With animation effects off only the
/// outline colour flashes and fades.</item>
/// </list>
/// </summary>
public static class CellMotion
{
    // ---- Flow ------------------------------------------------------------------------------

    /// <summary>0 to 1: how far the chevrons have travelled through one spacing.</summary>
    public static readonly DependencyProperty FlowPhaseProperty = DependencyProperty.RegisterAttached(
        "FlowPhase", typeof(double), typeof(CellMotion), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty RunningFlowProperty = DependencyProperty.RegisterAttached(
        "RunningFlow", typeof(int), typeof(CellMotion), new PropertyMetadata(0));

    private static readonly DependencyProperty HookedProperty = DependencyProperty.RegisterAttached(
        "Hooked", typeof(bool), typeof(CellMotion), new PropertyMetadata(false));

    public static double GetFlowPhase(UIElement e) => (double)e.GetValue(FlowPhaseProperty);

    /// <summary>
    /// Starts, reverses or stops the chevron drift. +1 charging, -1 discharging, 0 none. The loop
    /// runs at 30 frames a second and only while the element is visible.
    /// </summary>
    public static void UpdateFlow(UIElement host, int flow)
    {
        if (!(bool)host.GetValue(HookedProperty))
        {
            host.SetValue(HookedProperty, true);
            host.IsVisibleChanged += (s, _) =>
            {
                var el = (UIElement)s;
                var want = (int)el.GetValue(WantedFlowProperty);
                el.SetValue(RunningFlowProperty, 0); // force a restart or a stop
                UpdateFlow(el, want);
            };
        }
        host.SetValue(WantedFlowProperty, flow);

        var run = flow != 0 && host.IsVisible && !Motion.Reduced ? flow : 0;
        if ((int)host.GetValue(RunningFlowProperty) == run && run != 0) return;
        host.SetValue(RunningFlowProperty, run);

        if (run == 0)
        {
            host.BeginAnimation(FlowPhaseProperty, null);
            host.SetValue(FlowPhaseProperty, 0.35); // a resting position that reads as "chevrons", not a seam
            return;
        }
        // Charging drifts a little faster than discharging: energy arriving reads as more active.
        var loop = new DoubleAnimation(0, 1, new Duration(TimeSpan.FromSeconds(run > 0 ? 1.3 : 1.9)))
        {
            RepeatBehavior = RepeatBehavior.Forever,
        };
        Timeline.SetDesiredFrameRate(loop, 30);
        host.BeginAnimation(FlowPhaseProperty, loop);
    }

    private static readonly DependencyProperty WantedFlowProperty = DependencyProperty.RegisterAttached(
        "WantedFlow", typeof(int), typeof(CellMotion), new PropertyMetadata(0));

    /// <summary>Draws the chevrons inside the charge fill, clipped to it.</summary>
    public static void DrawFlow(DrawingContext dc, Rect fill, int flow, double phase, Brush mark)
    {
        if (flow == 0 || fill.Width < 4 || fill.Height < 6) return;
        var h = fill.Height;
        var spacing = Math.Max(17, Math.Round(h * 1.15));
        var depth = Math.Max(3, h * 0.26);                 // how far the chevron's point sticks out
        var pad = Math.Max(2, h * 0.24);
        var pen = new Pen(mark, Math.Max(1.25, h * 0.085)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();

        dc.PushClip(new RectangleGeometry(fill));
        // Charging: points toward the terminal (right) and moves right. Discharging: the reverse.
        var offset = (flow > 0 ? phase : 1 - phase) * spacing;
        for (var x = fill.Left - spacing + offset; x < fill.Right + spacing; x += spacing)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                var tipX = flow > 0 ? x + depth / 2 : x - depth / 2;
                var tailX = flow > 0 ? x - depth / 2 : x + depth / 2;
                c.BeginFigure(new Point(tailX, fill.Top + pad), false, false);
                c.LineTo(new Point(tipX, fill.Top + h / 2), true, true);
                c.LineTo(new Point(tailX, fill.Bottom - pad), true, true);
            }
            g.Freeze();
            dc.DrawGeometry(null, pen, g);
        }
        dc.Pop();
    }

    // ---- Pulse -----------------------------------------------------------------------------

    /// <summary>0 to 1 through the plug-in / unplug moment; 1 when nothing is playing.</summary>
    public static readonly DependencyProperty PulseProgressProperty = DependencyProperty.RegisterAttached(
        "PulseProgress", typeof(double), typeof(CellMotion), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty PlayedAtProperty = DependencyProperty.RegisterAttached(
        "PlayedAt", typeof(DateTime), typeof(CellMotion), new PropertyMetadata(DateTime.MinValue));

    private static readonly IEasingFunction Sweep = FreezeEase(new SineEase { EasingMode = EasingMode.EaseInOut });
    private static IEasingFunction FreezeEase(SineEase e) { e.Freeze(); return e; }

    public static double GetPulseProgress(UIElement e) => (double)e.GetValue(PulseProgressProperty);

    /// <summary>The authored moment: long enough to notice from across the bench, short enough not to feel like lag.</summary>
    private static readonly Duration PulseDuration = new(TimeSpan.FromMilliseconds(1100));

    /// <summary>Plays a pulse that is new and fresh (seen in the last two seconds); ignores anything older.</summary>
    public static void MaybePlay(UIElement host, PowerPulse? pulse)
    {
        if (pulse is null || pulse.Kind == PowerPulseKind.None) return;
        if ((DateTime)host.GetValue(PlayedAtProperty) == pulse.AtUtc) return;
        host.SetValue(PlayedAtProperty, pulse.AtUtc);
        if (DateTime.UtcNow - pulse.AtUtc > TimeSpan.FromSeconds(2) || !host.IsVisible) return;
        // An even sweep (not a snap): the light visibly travels the length of the cell.
        host.BeginAnimation(PulseProgressProperty, new DoubleAnimation(0, 1, PulseDuration) { EasingFunction = Sweep });
    }

    /// <summary>
    /// Draws the pulse over a cell. <paramref name="inner"/> is the fill area, <paramref name="body"/>
    /// the outline, <paramref name="cap"/> the terminal (empty when the end is unknown).
    /// </summary>
    public static void DrawPulse(DrawingContext dc, PowerPulse? pulse, double progress, Rect inner, Rect body, Rect cap,
        double radius, Brush plug, Brush unplug)
    {
        if (pulse is null || pulse.Kind == PowerPulseKind.None || progress >= 1) return;
        var plugged = pulse.Kind == PowerPulseKind.PluggedIn;
        var colour = (plugged ? plug : unplug) is SolidColorBrush b ? b.Color : Colors.White;
        // The outline holds its colour through most of the sweep, then lets go.
        var fade = progress < 0.6 ? 1 : (1 - progress) / 0.4;

        // The outline and the terminal light up, then fade: the part that carries meaning even without movement.
        var glow = new SolidColorBrush(colour) { Opacity = fade };
        glow.Freeze();
        var pen = new Pen(glow, 2);
        pen.Freeze();
        dc.DrawRoundedRectangle(null, pen, body, radius, radius);
        if (!cap.IsEmpty) dc.DrawRoundedRectangle(glow, null, cap, cap.Width / 3, cap.Width / 3);

        if (Motion.Reduced || inner.Width < 8) return;

        // The sweep runs the way the chevrons will drift afterwards: plugged in, light rises from
        // the base toward the terminal; unplugged, a shadow ebbs from the terminal back to the base.
        var band = Math.Max(inner.Height * 4, inner.Width * 0.3);
        var travel = inner.Width + band;
        var centre = plugged
            ? inner.Left - band / 2 + progress * travel
            : inner.Right + band / 2 - progress * travel;
        // Plugged in: a bright band of light (the Aurora green lifted toward white) travels in.
        // Unplugged: a shadow travels out toward the terminal, as the charge starts to drain.
        static byte Lift(byte c) => (byte)(c + (255 - c) * 0.7);
        var tint = plugged ? Color.FromRgb(Lift(colour.R), Lift(colour.G), Lift(colour.B)) : Color.FromRgb(0x10, 0x14, 0x1C);
        var peak = Color.FromArgb((byte)((plugged ? 255 : 150) * Math.Min(1, fade * 1.5)), tint.R, tint.G, tint.B);
        var clear = Color.FromArgb(0, tint.R, tint.G, tint.B);
        var light = new LinearGradientBrush(
            [new GradientStop(clear, 0), new GradientStop(peak, 0.5), new GradientStop(clear, 1)],
            new Point(centre - band / 2, 0), new Point(centre + band / 2, 0)) { MappingMode = BrushMappingMode.Absolute };
        light.Freeze();
        dc.PushClip(new RectangleGeometry(inner, Math.Max(1, radius - 2), Math.Max(1, radius - 2)));
        dc.DrawRectangle(light, null, inner);
        dc.Pop();
    }
}

namespace BatteryLens.Core;

public enum EstimateSource
{
    /// <summary>The battery itself reported the time.</summary>
    ReportedByBattery,
    /// <summary>The app calculated it from capacity and the present rate.</summary>
    CalculatedFromRate,
}

public sealed record TimeEstimate(TimeSpan Duration, EstimateSource Source);

public enum ChargeStateKind
{
    Unknown,
    Charging,
    Discharging,
    PluggedInNotCharging,
    FullyCharged,
    Idle,
}

public enum HealthLevel
{
    Unknown,
    Good,
    Fair,
    Worn,
}

/// <summary>Pure calculations on a reading. No I/O, no formatting.</summary>
public static class BatteryCalculations
{
    private static readonly TimeSpan MaxMeaningfulEstimate = TimeSpan.FromHours(100);

    /// <summary>A design or full-charge capacity is only usable when it is above zero.</summary>
    public static long? ValidCapacity(long? value) => value is > 0 ? value : null;

    /// <summary>
    /// Battery health = full-charge capacity ÷ design capacity × 100.
    /// Null when either value is missing or not above zero.
    /// </summary>
    /// A full-charge capacity of 0 is a real reading (a dead pack: 0 %) as long as the design
    /// capacity is known. The result is cut to one decimal (79.98 becomes 79.9), so the figure
    /// shown and the Good/Fair/Replace rating always agree.
    public static double? HealthPercent(long? fullChargeCapacity, long? designCapacity)
    {
        var design = ValidCapacity(designCapacity);
        if (fullChargeCapacity is not >= 0 || design is null) return null;
        // Whole-number division rounds down exactly; floating point could turn 91.0 into 90.9.
        return fullChargeCapacity.Value * 1000 / design.Value / 10.0;
    }

    /// <summary>A health figure shown without decimals: rounded down, so 79.9 shows as 79, not 80.</summary>
    public static double WholePercent(double healthPercent) => Math.Floor(healthPercent);

    /// <summary>Wear = 100 − health, never below zero.</summary>
    public static double? WearPercent(long? fullChargeCapacity, long? designCapacity)
    {
        var health = HealthPercent(fullChargeCapacity, designCapacity);
        return health is null ? null : Math.Max(0.0, 100.0 - health.Value);
    }

    /// <summary>
    /// Current charge = remaining capacity ÷ full-charge capacity × 100, capped at 100.
    /// This is independent of health.
    /// </summary>
    public static double? ChargePercent(long? remainingCapacity, long? fullChargeCapacity)
    {
        var full = ValidCapacity(fullChargeCapacity);
        if (full is null || remainingCapacity is null || remainingCapacity < 0) return null;
        return Math.Min(100.0, (double)remainingCapacity.Value / full.Value * 100.0);
    }

    /// <summary>Health at or above this is Good.</summary>
    public const double GoodThreshold = 80;

    /// <summary>Health below this means the battery needs to be replaced.</summary>
    public const double ReplaceThreshold = 75;

    public static HealthLevel LevelFor(double? healthPercent) => healthPercent switch
    {
        null => HealthLevel.Unknown,
        >= GoodThreshold => HealthLevel.Good,
        >= ReplaceThreshold => HealthLevel.Fair,
        _ => HealthLevel.Worn,
    };

    public static ChargeStateKind StateOf(BatteryReading reading)
    {
        if (reading.Power is not { } p) return ChargeStateKind.Unknown;
        if (p.HasFlag(PowerFlags.Charging)) return ChargeStateKind.Charging;
        if (p.HasFlag(PowerFlags.Discharging)) return ChargeStateKind.Discharging;
        if (p.HasFlag(PowerFlags.OnLine))
        {
            var charge = ChargePercent(reading.RemainingCapacity, reading.FullChargeCapacity);
            return charge is >= 99.5 ? ChargeStateKind.FullyCharged : ChargeStateKind.PluggedInNotCharging;
        }
        return ChargeStateKind.Idle;
    }

    public static bool IsCritical(BatteryReading reading) =>
        reading.Power is { } p && p.HasFlag(PowerFlags.Critical);

    /// <summary>
    /// Time until empty. Only while discharging. Uses the battery's own estimate when it gives
    /// one, otherwise remaining ÷ |rate|. Relative units work the same way because the rate is
    /// then in units per hour.
    /// </summary>
    public static TimeEstimate? TimeToEmpty(BatteryReading reading)
    {
        if (StateOf(reading) != ChargeStateKind.Discharging) return null;

        if (reading.DeviceEstimatedRuntime is { } reported && reported >= TimeSpan.Zero && reported < MaxMeaningfulEstimate)
            return new TimeEstimate(reported, EstimateSource.ReportedByBattery);

        if (reading.Rate is < 0 && reading.RemainingCapacity is >= 0)
        {
            var hours = (double)reading.RemainingCapacity.Value / Math.Abs(reading.Rate.Value);
            return FromHours(hours);
        }
        return null;
    }

    /// <summary>
    /// Time until the charge reaches the manufacturer's low-battery threshold, which is when
    /// Windows would normally warn. Only while discharging: (remaining − low threshold) ÷ |rate|.
    /// Zero when the battery is already at or below the threshold.
    /// </summary>
    public static TimeEstimate? TimeToLowWarning(BatteryReading reading)
    {
        if (StateOf(reading) != ChargeStateKind.Discharging) return null;
        if (reading.LowThreshold is not > 0 || reading.RemainingCapacity is null or < 0) return null;

        var above = reading.RemainingCapacity.Value - reading.LowThreshold.Value;
        if (above <= 0) return new TimeEstimate(TimeSpan.Zero, EstimateSource.CalculatedFromRate);
        if (reading.Rate is not < 0) return null;
        return FromHours((double)above / Math.Abs(reading.Rate.Value));
    }

    /// <summary>Time until full. Only while charging: (full − remaining) ÷ rate.</summary>
    public static TimeEstimate? TimeToFull(BatteryReading reading)
    {
        if (StateOf(reading) != ChargeStateKind.Charging) return null;
        var full = ValidCapacity(reading.FullChargeCapacity);
        if (full is null || reading.RemainingCapacity is null or < 0 || reading.Rate is null or <= 0) return null;

        var missing = full.Value - reading.RemainingCapacity.Value;
        if (missing < 0) missing = 0;
        return FromHours((double)missing / reading.Rate.Value);
    }

    private static TimeEstimate? FromHours(double hours)
    {
        if (double.IsNaN(hours) || double.IsInfinity(hours) || hours < 0) return null;
        var span = TimeSpan.FromHours(hours);
        return span < MaxMeaningfulEstimate ? new TimeEstimate(span, EstimateSource.CalculatedFromRate) : null;
    }
}

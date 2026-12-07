using System.Globalization;
using System.Text;

namespace BatteryLens.Core;

/// <summary>One line of the detail table: a labelled value in a named group.</summary>
public sealed record DetailRow(string Key, string Group, string Label, string Value, bool IsAvailable, bool IsLive = false);

/// <summary>The short facts shown on a battery's summary card.</summary>
public sealed record BatterySummary(
    string Name,
    double? ChargePercent,
    string ChargeText,
    double? HealthPercent,
    string HealthText,
    HealthLevel HealthLevel,
    ChargeStateKind State,
    bool IsCritical,
    string StateText);

/// <summary>Turns a battery state into display text. Shared by the UI and the clipboard text.</summary>
public static class BatteryDetails
{
    public const string Unavailable = "Unavailable";

    public const string GroupIdentity = "Identity";
    public const string GroupCondition = "Condition";
    public const string GroupLive = "Live readings";
    public const string GroupEstimates = "Estimates and thresholds";

    public static string CapacityUnit(BatteryReading? r) => r is { RelativeUnits: true } ? "relative units" : "mWh";
    public static string RateUnit(BatteryReading? r) => r is { RelativeUnits: true } ? "relative units/h" : "mW";

    public static string ChemistryName(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return Unavailable;
        var friendly = code.Trim().ToUpperInvariant() switch
        {
            "LION" or "LI-I" or "LIION" => "Lithium-ion",
            "LIP" or "LIPO" or "LI-P" => "Lithium polymer",
            "PBAC" => "Lead acid",
            "NICD" => "Nickel cadmium",
            "NIMH" => "Nickel metal hydride",
            "NIZN" => "Nickel zinc",
            "RAM" => "Rechargeable alkaline-manganese",
            _ => null,
        };
        return friendly is null ? code.Trim() : $"{friendly} ({code.Trim()})";
    }

    public static string StateText(ChargeStateKind state, bool critical) => state switch
    {
        ChargeStateKind.Charging => "Charging",
        ChargeStateKind.Discharging => critical ? "Discharging (critical)" : "Discharging",
        ChargeStateKind.PluggedInNotCharging => "Plugged in, not charging",
        ChargeStateKind.FullyCharged => "Fully charged",
        ChargeStateKind.Idle => critical ? "Idle (critical)" : "Idle",
        _ => Unavailable,
    };

    public static string HealthWord(HealthLevel level) => level switch
    {
        HealthLevel.Good => "Good",
        HealthLevel.Fair => "Fair",
        HealthLevel.Worn => "Replace",
        _ => "",
    };

    /// <summary>A plain-language verdict on the health figure, including when to replace.</summary>
    public static string? Advice(HealthLevel level) => level switch
    {
        HealthLevel.Good => "Good. No action needed.",
        HealthLevel.Fair => "Fair. Runtime is shorter than when new; plan a replacement before health drops below 75 %.",
        HealthLevel.Worn => "Replace. Health is below 75 %; this battery needs to be replaced.",
        _ => null,
    };

    public static string FormatDuration(TimeSpan span)
    {
        if (span < TimeSpan.FromMinutes(1)) return "less than 1 min";
        var totalMinutes = (long)Math.Round(span.TotalMinutes);
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        return hours > 0 ? $"{hours} h {minutes:00} min" : $"{minutes} min";
    }

    public static string DisplayDeviceId(string deviceId)
    {
        // "\\?\acpi#pnp0c0a#1#{72631e54-...}" -> "ACPI\PNP0C0A\1"
        var s = deviceId;
        if (s.StartsWith(@"\\?\", StringComparison.Ordinal)) s = s[4..];
        var brace = s.LastIndexOf("#{", StringComparison.Ordinal);
        if (brace > 0) s = s[..brace];
        return s.Replace('#', '\\').ToUpperInvariant();
    }

    public static BatterySummary Summarize(BatteryState state, IFormatProvider? provider = null)
    {
        var f = provider ?? CultureInfo.CurrentCulture;
        var r = state.Reading;
        if (r is null)
        {
            return new BatterySummary("Not responding", null, Unavailable, null, Unavailable,
                HealthLevel.Unknown, ChargeStateKind.Unknown, false, Unavailable);
        }

        var charge = BatteryCalculations.ChargePercent(r.RemainingCapacity, r.FullChargeCapacity);
        var health = BatteryCalculations.HealthPercent(r.FullChargeCapacity, r.DesignCapacity);
        var level = BatteryCalculations.LevelFor(health);
        var kind = BatteryCalculations.StateOf(r);
        var critical = BatteryCalculations.IsCritical(r);

        return new BatterySummary(
            string.IsNullOrWhiteSpace(r.Name) ? "Unnamed battery" : r.Name!,
            charge,
            charge is null ? Unavailable : string.Format(f, "{0:0} %", charge.Value),
            health,
            health is null ? Unavailable : string.Format(f, "{0:0} % ({1})", BatteryCalculations.WholePercent(health.Value), HealthWord(level)),
            level,
            kind,
            critical,
            StateText(kind, critical));
    }

    public static IReadOnlyList<DetailRow> Build(BatteryState state, IFormatProvider? provider = null)
    {
        var f = provider ?? CultureInfo.CurrentCulture;
        var r = state.Reading ?? new BatteryReading();
        var capUnit = CapacityUnit(r);
        var rateUnit = RateUnit(r);
        var rows = new List<DetailRow>(24);

        void Add(string key, string group, string label, string? value, string? whyNot = null, bool live = false)
        {
            if (value is not null) rows.Add(new DetailRow(key, group, label, value, true, live));
            else rows.Add(new DetailRow(key, group, label, whyNot is null ? Unavailable : $"{Unavailable} ({whyNot})", false, live));
        }

        static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        string? Capacity(long? v) => v is null ? null : string.Format(f, "{0:N0} {1}", v.Value, capUnit);

        // Identity
        Add("label", GroupIdentity, "Battery", state.Label);
        Add("name", GroupIdentity, "Battery name", Text(r.Name));
        Add("manufacturer", GroupIdentity, "Manufacturer", Text(r.Manufacturer));
        Add("serial", GroupIdentity, "Serial number", Text(r.SerialNumber));
        Add("chemistry", GroupIdentity, "Chemistry", Text(r.Chemistry) is null ? null : ChemistryName(r.Chemistry));
        Add("mfgDate", GroupIdentity, "Manufacture date", r.ManufactureDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add("deviceId", GroupIdentity, "Device ID", DisplayDeviceId(state.DeviceId));

        // Condition
        var design = BatteryCalculations.ValidCapacity(r.DesignCapacity);
        var full = BatteryCalculations.ValidCapacity(r.FullChargeCapacity);
        var health = BatteryCalculations.HealthPercent(r.FullChargeCapacity, r.DesignCapacity);
        var wear = BatteryCalculations.WearPercent(r.FullChargeCapacity, r.DesignCapacity);
        var healthWhyNot = design is null ? "design capacity not reported" : r.FullChargeCapacity is not >= 0 ? "full-charge capacity not reported" : null;

        Add("health", GroupCondition, "Battery health",
            health is null ? null : string.Format(f, "{0:0.0} % ({1})", health.Value, HealthWord(BatteryCalculations.LevelFor(health))),
            healthWhyNot);
        Add("wear", GroupCondition, "Wear",
            wear is null ? null : string.Format(f, "{0:0.0} % of the original capacity lost", wear.Value), healthWhyNot);
        Add("advice", GroupCondition, "Assessment", Advice(BatteryCalculations.LevelFor(health)), healthWhyNot);
        Add("cycles", GroupCondition, "Cycle count",
            r.CycleCount is > 0 ? string.Format(f, "{0:N0} cycles", r.CycleCount.Value) : null,
            r.CycleCount == 0 ? "battery reports 0, which Windows defines as no cycle counter" : null);
        Add("design", GroupCondition, "Design capacity", Capacity(design));
        Add("full", GroupCondition, "Full-charge capacity", Capacity(r.FullChargeCapacity is >= 0 ? r.FullChargeCapacity : null));

        // Live readings
        var charge = BatteryCalculations.ChargePercent(r.RemainingCapacity, r.FullChargeCapacity);
        var kind = BatteryCalculations.StateOf(r);
        var critical = BatteryCalculations.IsCritical(r);

        Add("charge", GroupLive, "Current charge", charge is null ? null : string.Format(f, "{0:0.0} %", charge.Value), live: true);
        Add("remaining", GroupLive, "Remaining capacity", r.RemainingCapacity is >= 0 ? Capacity(r.RemainingCapacity) : null, live: true);
        Add("state", GroupLive, "State", kind == ChargeStateKind.Unknown ? null : StateText(kind, critical), live: true);
        Add("voltage", GroupLive, "Voltage",
            r.VoltageMillivolts is null ? null : string.Format(f, "{0:N0} mV ({1:0.00} V)", r.VoltageMillivolts.Value, r.VoltageMillivolts.Value / 1000.0),
            live: true);
        Add("rate", GroupLive, "Charge/discharge rate", FormatRate(r.Rate, rateUnit, f), live: true);
        Add("temperature", GroupLive, "Temperature",
            r.TemperatureCelsius is null ? null : string.Format(f, "{0:0.0} °C", r.TemperatureCelsius.Value), live: true);

        // Estimates and thresholds
        var toEmpty = BatteryCalculations.TimeToEmpty(r);
        var toFull = BatteryCalculations.TimeToFull(r);
        Add("timeToEmpty", GroupEstimates, "Time to empty", FormatEstimate(toEmpty),
            kind == ChargeStateKind.Discharging ? "rate not reported" : kind == ChargeStateKind.Unknown ? null : "not discharging", live: true);
        var toLow = BatteryCalculations.TimeToLowWarning(r);
        Add("timeToLow", GroupEstimates, "Time to low-battery warning",
            toLow is null ? null
                : toLow.Duration == TimeSpan.Zero ? "Already at or below the low threshold"
                : FormatEstimate(toLow),
            kind == ChargeStateKind.Unknown ? null
                : kind != ChargeStateKind.Discharging ? "not discharging"
                : r.LowThreshold is not > 0 ? "low threshold not reported"
                : "rate not reported",
            live: true);
        Add("timeToFull", GroupEstimates, "Time to full", FormatEstimate(toFull),
            kind == ChargeStateKind.Charging ? "rate not reported" : kind == ChargeStateKind.Unknown ? null : "not charging", live: true);
        Add("lowThreshold", GroupEstimates, "Low capacity threshold", r.LowThreshold is >= 0 ? Capacity(r.LowThreshold) : null);
        Add("criticalThreshold", GroupEstimates, "Critical capacity threshold", r.CriticalThreshold is >= 0 ? Capacity(r.CriticalThreshold) : null);

        return rows;
    }

    private static string? FormatRate(long? rate, string unit, IFormatProvider f) => rate switch
    {
        null => null,
        0 => $"0 {unit}",
        > 0 => string.Format(f, "+{0:N0} {1} (charging)", rate.Value, unit),
        _ => string.Format(f, "-{0:N0} {1} (discharging)", Math.Abs(rate.Value), unit),
    };

    private static string? FormatEstimate(TimeEstimate? estimate) => estimate switch
    {
        null => null,
        { Source: EstimateSource.ReportedByBattery } => $"{FormatDuration(estimate.Duration)} (estimate reported by the battery)",
        _ => $"{FormatDuration(estimate.Duration)} (estimate calculated from the current rate)",
    };

    /// <summary>
    /// Plain-text details for the clipboard. The first line names the battery so two packs
    /// can be told apart after pasting.
    /// </summary>
    /// <summary>
    /// "Battery 2 of 2". Numbers are never reused, so after a pack is swapped the number can be
    /// higher than the count: then "Battery 3 (2 connected)" instead of "Battery 3 of 2".
    /// </summary>
    public static string PositionText(int number, int count, bool capitalised)
    {
        var word = capitalised ? "Battery" : "battery";
        return number <= count
            ? string.Format(CultureInfo.InvariantCulture, "{0} {1} of {2}", word, number, count)
            : string.Format(CultureInfo.InvariantCulture, "{0} {1} ({2} connected)", word, number, count);
    }

    public static string ToPlainText(BatteryState state, int batteryCount, bool simulated, IFormatProvider? provider = null)
    {
        var rows = Build(state, provider);
        var summary = Summarize(state, provider);
        var sb = new StringBuilder();

        sb.Append(PositionText(state.Number, batteryCount, capitalised: true));
        if (state.Reading is not null) sb.Append(": ").Append(summary.Name);
        sb.AppendLine();

        if (state.ReadingTime is { } t)
            sb.Append("Read at: ").AppendLine(t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        if (state.IsStale)
        {
            sb.Append("STALE: this battery did not answer the latest refresh");
            if (!string.IsNullOrWhiteSpace(state.LastError)) sb.Append(" (").Append(state.LastError).Append(')');
            sb.AppendLine(".");
        }
        if (simulated) sb.AppendLine("Simulated data, not a real battery.");

        var width = rows.Max(r => r.Label.Length) + 1;
        string? group = null;
        foreach (var row in rows)
        {
            if (row.Group != group)
            {
                group = row.Group;
                sb.AppendLine().AppendLine(group);
            }
            sb.Append("  ").Append((row.Label + ":").PadRight(width + 1)).AppendLine(row.Value);
        }
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }
}

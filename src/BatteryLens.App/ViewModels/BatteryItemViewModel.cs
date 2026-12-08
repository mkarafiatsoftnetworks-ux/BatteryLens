using BatteryLens.App.Controls;
using BatteryLens.Core;

namespace BatteryLens.App.ViewModels;

/// <summary>
/// One battery: its card in the sidebar and, when selected, the hero figures and capacity ruler
/// of the details panel. Updated in place on every refresh.
/// </summary>
public sealed class BatteryItemViewModel : ObservableObject
{
    private string _name = "";
    private string _serialText = "";
    private string _chargeText = BatteryDetails.Unavailable;
    private double _chargeValue;
    private bool _hasCharge;
    private string _healthText = BatteryDetails.Unavailable;
    private string _healthBig = "—";
    private string _healthWord = "";
    private string _healthSentence = "";
    private double? _healthPercent;
    private HealthLevel _healthLevel;
    private string _cyclesBig = "—";
    private string _cyclesCaption = "";
    private string _stateText = BatteryDetails.Unavailable;
    private string _stateGlyph = "?";
    private ChargeStateKind _stateKind;
    private bool _isCritical;
    private bool _isStale;
    private double? _designCapacity;
    private double? _fullCapacity;
    private double? _remainingCapacity;
    private string _capacityUnit = "mWh";
    private string _automationName = "";
    private string _healthNumber = "—";
    private string _chargeNumber = "—";
    private double _cellScale = 1;
    private int _flow;
    private PowerPulse? _pulse;
    private bool? _wasOnline;
    private string _rateLabel = "Rate";
    private string _rateNumber = "—";
    private string _rateUnit = "";
    private string _voltageNumber = "—";
    private string _voltageUnit = "";
    private string _powerSource = "";
    private string _temperatureNumber = "—";
    private string _temperatureUnit = "";
    private string _lostText = "";
    private string _cardPowerText = "";

    public BatteryItemViewModel(BatteryState state)
    {
        State = state;
        Update(state);
    }

    public BatteryState State { get; private set; }

    /// <summary>The battery appeared while the app was running (for example, a docked base).</summary>
    public bool JustConnected { get; init; }

    public string DeviceId => State.DeviceId;
    public int Number => State.Number;
    public string Label => State.Label;

    public string Name { get => _name; private set => Set(ref _name, value); }
    /// <summary>"X910 Pack · S/N 0387114406": tells two packs of the same model apart on the card.</summary>
    public string SerialText { get => _serialText; private set => Set(ref _serialText, value); }
    public string ChargeText { get => _chargeText; private set => Set(ref _chargeText, value); }
    public double ChargeValue { get => _chargeValue; private set => Set(ref _chargeValue, value); }
    public bool HasCharge { get => _hasCharge; private set => Set(ref _hasCharge, value); }
    public string HealthText { get => _healthText; private set => Set(ref _healthText, value); }
    /// <summary>"71 %", or a dash when health cannot be calculated.</summary>
    public string HealthBig { get => _healthBig; private set => Set(ref _healthBig, value); }
    /// <summary>"Good", "Fair", "Replace", or "Unavailable".</summary>
    public string HealthWord { get => _healthWord; private set => Set(ref _healthWord, value); }
    public string HealthSentence { get => _healthSentence; private set => Set(ref _healthSentence, value); }
    public double? HealthPercent { get => _healthPercent; private set => Set(ref _healthPercent, value); }
    public HealthLevel HealthLevel { get => _healthLevel; private set => Set(ref _healthLevel, value); }
    public string CyclesBig { get => _cyclesBig; private set => Set(ref _cyclesBig, value); }
    public string CyclesCaption { get => _cyclesCaption; private set => Set(ref _cyclesCaption, value); }
    public string StateText { get => _stateText; private set => Set(ref _stateText, value); }
    public string StateGlyph { get => _stateGlyph; private set => Set(ref _stateGlyph, value); }
    public ChargeStateKind StateKind { get => _stateKind; private set => Set(ref _stateKind, value); }
    public bool IsCritical { get => _isCritical; private set => Set(ref _isCritical, value); }
    public bool IsStale { get => _isStale; private set => Set(ref _isStale, value); }
    public double? DesignCapacity { get => _designCapacity; private set => Set(ref _designCapacity, value); }
    public double? FullCapacity { get => _fullCapacity; private set => Set(ref _fullCapacity, value); }
    public double? RemainingCapacity { get => _remainingCapacity; private set => Set(ref _remainingCapacity, value); }
    public string CapacityUnit { get => _capacityUnit; private set => Set(ref _capacityUnit, value); }
    public string AutomationName { get => _automationName; private set => Set(ref _automationName, value); }

    /// <summary>"88" without the unit, so the % sign can be set smaller; a dash when unknown.</summary>
    public string HealthNumber { get => _healthNumber; private set { if (Set(ref _healthNumber, value)) { OnPropertyChanged(nameof(HasHealth)); OnPropertyChanged(nameof(HealthSuffix)); } } }
    /// <summary>The unit set small after the figure: a thin space and %, or nothing beside a dash.</summary>
    public string HealthSuffix => _healthPercent is null ? "" : " %";
    public bool HasHealth => _healthPercent is not null;
    /// <summary>"77" without the unit; a dash when the charge is not reported.</summary>
    public string ChargeNumber { get => _chargeNumber; private set { if (Set(ref _chargeNumber, value)) OnPropertyChanged(nameof(ChargeSuffix)); } }
    public string ChargeSuffix => _hasCharge ? " %" : "";

    /// <summary>
    /// Length of the battery cell drawn on the card, 0 to 1: this pack's design capacity against
    /// the largest pack listed, so a small screen battery and a large base battery look different.
    /// Set by the main view-model, which knows every battery.
    /// </summary>
    public double CellScale { get => _cellScale; set => Set(ref _cellScale, value); }

    // ---- Power: direction, charger events, rate and voltage --------------------------------

    /// <summary>+1 charging, -1 discharging, 0 neither: the direction the cell's chevrons point and drift.</summary>
    public int Flow { get => _flow; private set => Set(ref _flow, value); }
    public bool HasFlow => _flow != 0;
    /// <summary>The last time the charger was connected or removed, seen between two readings.</summary>
    public PowerPulse? Pulse { get => _pulse; private set => Set(ref _pulse, value); }
    /// <summary>"Charge rate", "Discharge rate" or "Rate".</summary>
    public string RateLabel { get => _rateLabel; private set => Set(ref _rateLabel, value); }
    /// <summary>"+6.40" / "−9.80" (a true minus sign), or a dash.</summary>
    public string RateNumber { get => _rateNumber; private set => Set(ref _rateNumber, value); }
    public string RateUnit { get => _rateUnit; private set => Set(ref _rateUnit, value); }
    public string VoltageNumber { get => _voltageNumber; private set => Set(ref _voltageNumber, value); }
    public string VoltageUnit { get => _voltageUnit; private set => Set(ref _voltageUnit, value); }
    /// <summary>"Charger connected" or "On battery", in words, so discharging never depends on colour or motion.</summary>
    public string PowerSource { get => _powerSource; private set => Set(ref _powerSource, value); }
    public string TemperatureNumber { get => _temperatureNumber; private set => Set(ref _temperatureNumber, value); }
    public string TemperatureUnit { get => _temperatureUnit; private set => Set(ref _temperatureUnit, value); }
    /// <summary>"2,675 mWh · 12 %": design capacity the pack no longer holds; empty when unknown.</summary>
    public string LostText { get => _lostText; private set => Set(ref _lostText, value); }
    /// <summary>"−9.80 W · 11.64 V" for the card.</summary>
    public string CardPowerText { get => _cardPowerText; private set => Set(ref _cardPowerText, value); }

    /// <summary>Updates every figure; returns the charger event seen since the last reading, if any.</summary>
    public PowerPulseKind Update(BatteryState state)
    {
        State = state;
        var s = BatteryDetails.Summarize(state);
        var r = state.Reading;
        var f = System.Globalization.CultureInfo.CurrentCulture;

        Name = s.Name;
        var serial = string.IsNullOrWhiteSpace(r?.SerialNumber) ? "no serial reported" : $"S/N {r!.SerialNumber!.Trim()}";
        SerialText = $"{s.Name} · {serial}";
        ChargeText = s.ChargeText;
        ChargeValue = s.ChargePercent ?? 0;
        HasCharge = s.ChargePercent is not null;
        HealthText = s.HealthText;
        HealthLevel = s.HealthLevel;
        HealthPercent = s.HealthPercent;
        HealthBig = s.HealthPercent is { } h ? string.Format(f, "{0:0} %", BatteryCalculations.WholePercent(h)) : "—";
        HealthNumber = s.HealthPercent is { } hn ? BatteryCalculations.WholePercent(hn).ToString("0", f) : "—";
        ChargeNumber = s.ChargePercent is { } cn ? cn.ToString("0", f) : "—";
        HealthWord = s.HealthPercent is null ? BatteryDetails.Unavailable : BatteryDetails.HealthWord(s.HealthLevel);
        HealthSentence = s.HealthPercent is { } hp
            ? string.Format(f, "Holds {0:0} % of the charge it held when new. ", BatteryCalculations.WholePercent(hp)) + s.HealthLevel switch
            {
                HealthLevel.Good => "No action needed.",
                HealthLevel.Fair => "Plan a replacement before it drops below 75 %.",
                _ => "Below 75 %: this battery needs to be replaced.",
            }
            : r is null ? "This battery is not answering."
            : BatteryCalculations.ValidCapacity(r.DesignCapacity) is null
                ? "Cannot be calculated: the battery does not report its design capacity."
                : "Cannot be calculated: the battery does not report its full-charge capacity.";

        CyclesBig = r?.CycleCount is > 0 ? r.CycleCount.Value.ToString("N0", f) : "—";
        CyclesCaption = r?.CycleCount switch
        {
            > 0 => "since manufacture",
            0 => "no cycle counter on this battery",
            _ => "not reported",
        };

        StateText = s.StateText;
        StateKind = s.State;
        IsCritical = s.IsCritical;
        IsStale = state.IsStale;

        DesignCapacity = BatteryCalculations.ValidCapacity(r?.DesignCapacity);
        FullCapacity = BatteryCalculations.ValidCapacity(r?.FullChargeCapacity);
        RemainingCapacity = r?.RemainingCapacity is >= 0 ? r.RemainingCapacity : null;
        CapacityUnit = BatteryDetails.CapacityUnit(r);

        // A drawn battery icon (Segoe Fluent Icons / MDL2) showing the charge level, beside the
        // state word, so state never depends on colour alone.
        StateGlyph = BatteryGlyphs.For(s.State, s.ChargePercent);

        // Direction, rate, voltage.
        var flow = s.State switch { ChargeStateKind.Charging => 1, ChargeStateKind.Discharging => -1, _ => 0 };
        if (Set(ref _flow, flow, nameof(Flow))) OnPropertyChanged(nameof(HasFlow));
        RateLabel = flow > 0 ? "Charge rate" : flow < 0 ? "Discharge rate" : "Rate";
        if (r?.Rate is { } rate)
        {
            if (r.RelativeUnits)
            {
                RateNumber = rate == 0 ? "0" : (rate > 0 ? "+" : "−") + Math.Abs(rate).ToString("N0", f);
                RateUnit = " per hour (relative)";
            }
            else
            {
                var watts = Math.Abs(rate) / 1000.0;
                RateNumber = rate == 0 ? "0" : (rate > 0 ? "+" : "−") + watts.ToString(watts < 10 ? "0.00" : "0.0", f);
                RateUnit = " W";
            }
        }
        else { RateNumber = "—"; RateUnit = ""; }
        if (r?.VoltageMillivolts is { } mv) { VoltageNumber = (mv / 1000.0).ToString("0.00", f); VoltageUnit = " V"; }
        else { VoltageNumber = "—"; VoltageUnit = ""; }
        if (r?.TemperatureCelsius is { } t) { TemperatureNumber = t.ToString("0.0", f); TemperatureUnit = " °C"; }
        else { TemperatureNumber = "—"; TemperatureUnit = ""; }
        // Same wear figure as the Wear row, so the two never disagree in the last digit.
        var wear = BatteryCalculations.WearPercent(r?.FullChargeCapacity, r?.DesignCapacity);
        LostText = DesignCapacity is { } dc && FullCapacity is { } fc && fc < dc && wear is { } w
            ? string.Format(f, "{0:N0} {1} · {2:0.0} %", dc - fc, CapacityUnit, w)
            : "";
        CardPowerText = string.Join(" · ", new[]
        {
            RateNumber == "—" ? null : RateNumber + RateUnit,
            VoltageNumber == "—" ? null : VoltageNumber + VoltageUnit,
        }.Where(x => x is not null));

        // Charger connected or removed since the last reading of this battery.
        var pulse = PowerPulseKind.None;
        if (r?.Power is { } power && !state.IsStale)
        {
            var online = power.HasFlag(PowerFlags.OnLine);
            if (_wasOnline is { } before && before != online)
            {
                pulse = online ? PowerPulseKind.PluggedIn : PowerPulseKind.Unplugged;
                Pulse = new PowerPulse(pulse, DateTime.UtcNow);
            }
            _wasOnline = online;
            PowerSource = online ? "Charger connected" : "On battery";
        }
        else if (r?.Power is null) PowerSource = "";

        AutomationName =
            $"{Label}, {Name}, {serial}, charge {ChargeText}, health {HealthText}, {StateText}" +
            (CardPowerText.Length > 0 ? $", {RateLabel.ToLowerInvariant()} {CardPowerText}" : "") +
            (IsStale ? ", stale reading" : "");
        return pulse;
    }
}

/// <summary>Segoe Fluent Icons / Segoe MDL2 Assets battery glyphs.</summary>
internal static class BatteryGlyphs
{
    /// <summary>Battery level glyph for 0-100 %, charging or not; the unknown battery for no reading.</summary>
    public static string For(ChargeStateKind state, double? percent)
    {
        if (state == ChargeStateKind.Unknown || percent is null) return "";
        var tenth = (int)Math.Clamp(Math.Round(percent.Value / 10), 0, 10);
        var charging = state is ChargeStateKind.Charging or ChargeStateKind.PluggedInNotCharging or ChargeStateKind.FullyCharged;
        int code = charging
            ? tenth switch { 10 => 0xEA93 /* BatteryCharging10 */, 9 => 0xE83E, _ => 0xE85A + tenth }
            : tenth == 10 ? 0xE83F : 0xE850 + tenth;
        return char.ConvertFromUtf32(code);
    }
}

/// <summary>One field of the comparison table: one value per battery, flagged when they differ.</summary>
public sealed class ComparisonRowViewModel : ObservableObject
{
    private IReadOnlyList<string> _values;
    private bool _differs;

    public ComparisonRowViewModel(ComparisonRow row)
    {
        Key = row.Key;
        Group = row.Group;
        Label = row.Label;
        _values = row.Values;
        _differs = row.Differs;
    }

    public string Key { get; }
    public string Group { get; }
    public string Label { get; }
    public IReadOnlyList<string> Values { get => _values; private set => Set(ref _values, value); }
    public bool Differs { get => _differs; private set => Set(ref _differs, value); }
    public string AutomationName => $"{Label}: {string.Join(", ", _values)}" + (_differs ? " (values differ)" : "");

    public void Update(ComparisonRow row)
    {
        if (!_values.SequenceEqual(row.Values)) Values = row.Values;
        Differs = row.Differs;
        OnPropertyChanged(nameof(AutomationName));
    }
}

/// <summary>One line of the detail table. The set of rows is fixed; only values change.</summary>
public sealed class DetailRowViewModel : ObservableObject
{
    private string _value;
    private bool _isAvailable;
    private bool _isStale;

    public DetailRowViewModel(DetailRow row, bool stale)
    {
        Key = row.Key;
        Group = row.Group;
        Label = row.Label;
        IsLive = row.IsLive;
        _value = row.Value;
        _isAvailable = row.IsAvailable;
        _isStale = stale && row.IsLive;
        Help = BatteryReport.Explain(row.Key);
        IsHeaderRow = BatteryReport.IsHeaderRow(row.Key);
    }

    public string Key { get; }
    /// <summary>Tooltip explaining the field, or null.</summary>
    public string? Help { get; }
    public bool HasHelp => Help is not null;
    /// <summary>Serial numbers and device IDs are shown in a monospace face.</summary>
    public bool IsMono => Key is "serial" or "deviceId";
    /// <summary>Rows that only repeat the panel title; hidden on screen, kept in copied text.</summary>
    public bool IsHeaderRow { get; }
    public string Group { get; }
    public string Label { get; }
    public bool IsLive { get; }

    public string Value { get => _value; private set { if (Set(ref _value, value)) OnPropertyChanged(nameof(AutomationName)); } }
    public bool IsAvailable { get => _isAvailable; private set => Set(ref _isAvailable, value); }
    public bool IsStale { get => _isStale; private set { if (Set(ref _isStale, value)) OnPropertyChanged(nameof(AutomationName)); } }

    private bool _isCopied;
    /// <summary>True for a moment after this value was copied: the row says "Copied".</summary>
    public bool IsCopied { get => _isCopied; set => Set(ref _isCopied, value); }

    public string AutomationName => $"{Label}: {Value}" + (IsStale ? " (stale)" : "");

    public void Update(DetailRow row, bool stale)
    {
        Value = row.Value;
        IsAvailable = row.IsAvailable;
        IsStale = stale && row.IsLive;
    }
}

/// <summary>A simulated battery slot with an attach/detach button.</summary>
public sealed class SimSlotViewModel : ObservableObject
{
    private bool _attached;

    public SimSlotViewModel(string deviceId, int number, bool attached, RelayCommand toggle)
    {
        DeviceId = deviceId;
        Number = number;
        _attached = attached;
        ToggleCommand = toggle;
    }

    public string DeviceId { get; }
    public int Number { get; }
    public RelayCommand ToggleCommand { get; }

    public bool Attached
    {
        get => _attached;
        set { if (Set(ref _attached, value)) OnPropertyChanged(nameof(ToggleText)); }
    }

    public string ToggleText => Attached ? $"Detach Battery {Number}" : $"Attach Battery {Number}";
}

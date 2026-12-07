using System.Collections.ObjectModel;
using System.Globalization;
using BatteryLens.Core;

namespace BatteryLens.App.ViewModels;

/// <summary>
/// Everything the window shows. Owns the monitor, keeps the battery list and the detail rows
/// updated in place, and decides which battery is selected when one appears or disappears.
/// </summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan StatusLifetime = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan SlowReadDelay = TimeSpan.FromSeconds(4);

    private readonly Func<string?, IBatteryDataSource> _sourceFactory;
    private readonly Action<Action> _post;
    private readonly IClipboardService _clipboard;
    private readonly Action<AppTheme>? _applyTheme;
    private readonly Func<(string Path, ReportFormat Format)?>? _askReportPath;

    private BatteryMonitor _monitor = null!;
    private IBatteryDataSource _source = null!;
    private BatteryItemViewModel? _selectedBattery;
    private DetailRowViewModel? _selectedDetail;
    private DataSourceOption _selectedDataSource;
    private IntervalOption _selectedInterval;
    private ThemeOption _selectedTheme;
    private string _lastUpdatedText = "Not updated yet";
    private string _statusMessage = "";
    private DateTimeOffset _statusSetAt;
    private bool _statusSticky;
    private string _systemChargeText = BatteryDetails.Unavailable;
    private string _selectedStaleText = "";
    private string _simulationBanner = "";
    private int _refreshesRunning;
    private bool _statusFromRefreshFailure;
    private bool _hasLoaded;
    private bool _isDataStale;
    private bool _isSimulated;
    private bool _slowReads;
    private bool _isComparing;
    private bool _isPaused;
    private IReadOnlyList<string> _compareHeaders = [];
    private string _compareSummary = "";
    private bool _isSerialCopied;
    private string? _reportPath;
    private readonly Dictionary<object, int> _copyTokens = [];
    private bool _disposed;

    public MainViewModel(
        Func<string?, IBatteryDataSource> sourceFactory,
        Action<Action> post,
        IClipboardService clipboard,
        string? initialScenario = null,
        AppTheme initialTheme = AppTheme.System,
        Action<AppTheme>? applyTheme = null,
        Func<(string Path, ReportFormat Format)?>? askReportPath = null)
    {
        _askReportPath = askReportPath;
        _sourceFactory = sourceFactory;
        _post = post;
        _clipboard = clipboard;
        _applyTheme = applyTheme;

        var sources = new List<DataSourceOption> { new("Real hardware", null) };
#if SIMULATION
        sources.AddRange(SimulatedBatteryDataSource.Scenarios.Select(s => new DataSourceOption($"Simulated: {s.Title}", s.Key)));
#endif
        DataSources = sources;
        _showDataSource = sources.Count > 1;

        Intervals =
        [
            new("2 seconds", TimeSpan.FromSeconds(2)),
            new("5 seconds", TimeSpan.FromSeconds(5)),
            new("10 seconds", TimeSpan.FromSeconds(10)),
            new("30 seconds", TimeSpan.FromSeconds(30)),
        ];
        _selectedInterval = Intervals[1];

        Themes =
        [
            new("Follow Windows", AppTheme.System),
            new("Light", AppTheme.Light),
            new("Dark", AppTheme.Dark),
        ];
        _selectedTheme = Themes.First(t => t.Theme == initialTheme);

        RefreshCommand = new RelayCommand(() => _ = RefreshAsync());
        CopyDetailsCommand = new RelayCommand(CopyDetails);
        CopyValueCommand = new RelayCommand(p => CopyRow(p as DetailRowViewModel ?? SelectedDetail, withLabel: false));
        CopyRowCommand = new RelayCommand(p => CopyRow(p as DetailRowViewModel ?? SelectedDetail, withLabel: true));
        SaveReportCommand = new RelayCommand(SaveReport);
        CompareCommand = new RelayCommand(() => IsComparing = !IsComparing);
        PauseCommand = new RelayCommand(() => IsPaused = !IsPaused);
        CopySerialCommand = new RelayCommand(CopySerial);
        ShowReportCommand = new RelayCommand(ShowReport);

        _selectedDataSource = DataSources.FirstOrDefault(d => d.Key == initialScenario) ?? DataSources[0];
        StartSource(_selectedDataSource.Key);
    }

    // ---- Lists -------------------------------------------------------------------------

    public ObservableCollection<BatteryItemViewModel> Batteries { get; } = [];
    public ObservableCollection<DetailRowViewModel> Details { get; } = [];
    public ObservableCollection<SimSlotViewModel> SimSlots { get; } = [];
    public ObservableCollection<ComparisonRowViewModel> ComparisonRows { get; } = [];

    public IReadOnlyList<DataSourceOption> DataSources { get; }

    /// <summary>The Data source picker exists only in builds with simulation (development and tests).</summary>
    public bool ShowDataSource { get => _showDataSource; set => Set(ref _showDataSource, value); }
    private bool _showDataSource;
    public IReadOnlyList<IntervalOption> Intervals { get; }
    public IReadOnlyList<ThemeOption> Themes { get; }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand CopyDetailsCommand { get; }
    public RelayCommand CopyValueCommand { get; }
    public RelayCommand CopyRowCommand { get; }
    public RelayCommand SaveReportCommand { get; }
    public RelayCommand CompareCommand { get; }
    public RelayCommand PauseCommand { get; }
    public RelayCommand CopySerialCommand { get; }
    public RelayCommand ShowReportCommand { get; }

    /// <summary>True for a moment after the serial number was copied: the button says "Copied".</summary>
    public bool IsSerialCopied { get => _isSerialCopied; private set => Set(ref _isSerialCopied, value); }

    /// <summary>The report just saved, offered as "Show in folder" until the next status message.</summary>
    public bool HasReportLink => _reportPath is not null;

    /// <summary>Opens Explorer on the saved report. Supplied by the window; tests leave it unset.</summary>
    public Action<string>? RevealFile { get; set; }

    /// <summary>"4 fields differ: Serial number, Manufacture date, …" above the comparison.</summary>
    public string CompareSummary { get => _compareSummary; private set => Set(ref _compareSummary, value); }
    /// <summary>The names of the differing fields, for the summary's tooltip and screen readers.</summary>
    public string CompareDetail { get => _compareDetail; private set => Set(ref _compareDetail, value); }
    private string _compareDetail = "";

    // ---- Selection ---------------------------------------------------------------------

    public BatteryItemViewModel? SelectedBattery
    {
        get => _selectedBattery;
        set
        {
            // The list control reports "nothing selected" on Ctrl+click; keep the current battery.
            if (value is null && Batteries.Count > 0 && _selectedBattery is not null && Batteries.Contains(_selectedBattery))
            {
                OnPropertyChanged();
                return;
            }
            if (!Set(ref _selectedBattery, value)) return;
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(IsShowingDetails));
            OnPropertyChanged(nameof(SelectedTitle));
            OnPropertyChanged(nameof(SelectedSubtitle));
            OnPropertyChanged(nameof(SelectedSerial)); OnPropertyChanged(nameof(HasSelectedSerial));
            UpdateDetails();
        }
    }

    public DetailRowViewModel? SelectedDetail { get => _selectedDetail; set => Set(ref _selectedDetail, value); }

    public bool HasSelection => _selectedBattery is not null;
    public string SelectedTitle => _selectedBattery is { } b ? $"{b.Label} — {b.Name}" : "";

    /// <summary>"Fabrikam · Lithium-ion · manufactured 2020-05-19 · battery 2 of 2"</summary>
    public string SelectedSubtitle
    {
        get
        {
            if (_selectedBattery is not { } b) return "";
            var r = b.State.Reading;
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(r?.Manufacturer)) parts.Add(r!.Manufacturer!.Trim());
            if (!string.IsNullOrWhiteSpace(r?.Chemistry))
            {
                var chem = BatteryDetails.ChemistryName(r!.Chemistry);
                var paren = chem.IndexOf(" (", StringComparison.Ordinal);
                parts.Add(paren > 0 ? chem[..paren] : chem);
            }
            if (r?.ManufactureDate is { } d) parts.Add("manufactured " + d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            parts.Add(BatteryDetails.PositionText(b.Number, Batteries.Count, capitalised: false));
            return string.Join(" · ", parts);
        }
    }

    /// <summary>The selected battery's serial number, or "not reported".</summary>
    public bool HasSelectedSerial => !string.IsNullOrWhiteSpace(_selectedBattery?.State.Reading?.SerialNumber);

    public string SelectedSerial =>
        _selectedBattery?.State.Reading?.SerialNumber is { } sn && !string.IsNullOrWhiteSpace(sn) ? sn.Trim() : "not reported";

    // ---- Compare -----------------------------------------------------------------------

    /// <summary>Compare needs at least two batteries.</summary>
    public bool CanCompare => Batteries.Count >= 2;

    public bool IsComparing
    {
        get => _isComparing;
        set
        {
            var v = value && CanCompare;
            if (!Set(ref _isComparing, v)) return;
            OnPropertyChanged(nameof(IsShowingDetails));
            UpdateComparison();
        }
    }

    /// <summary>The single-battery details are shown unless Compare is on.</summary>
    public bool IsShowingDetails => HasSelection && !_isComparing;

    /// <summary>Column headings of the comparison, one per battery: "Battery 1 · S/N 0412508731".</summary>
    public IReadOnlyList<string> CompareHeaders { get => _compareHeaders; private set => Set(ref _compareHeaders, value); }

    // ---- Pause -------------------------------------------------------------------------

    /// <summary>Stops automatic refresh so values hold still while they are read or typed.</summary>
    public bool IsPaused
    {
        get => _isPaused;
        set
        {
            if (!Set(ref _isPaused, value)) return;
            if (value) _monitor.Stop(); else _monitor.Start();
            OnPropertyChanged(nameof(PauseText));
            OnPropertyChanged(nameof(LiveText));
            SetStatus(value ? "Auto-refresh paused. F5 still reads the batteries." : "Auto-refresh resumed.");
        }
    }

    public string PauseText => _isPaused ? "Resume" : "Pause";

    /// <summary>"Live · last updated 09:13:53" or "Paused · last updated 09:13:53".</summary>
    public string LiveText => (_isPaused ? "Paused · " : "Live · ") + _lastUpdatedText.ToLowerInvariant().Replace("last updated", "updated", StringComparison.Ordinal);

    // ---- Options -----------------------------------------------------------------------

    public DataSourceOption SelectedDataSource
    {
        get => _selectedDataSource;
        set
        {
            if (value is null || !Set(ref _selectedDataSource, value)) return;
            StartSource(value.Key);
            SetStatus($"Data source: {value.Title}.");
        }
    }

    public IntervalOption SelectedInterval
    {
        get => _selectedInterval;
        set
        {
            if (value is null || !Set(ref _selectedInterval, value)) return;
            _monitor.Interval = value.Interval;
        }
    }

    public ThemeOption SelectedTheme
    {
        get => _selectedTheme;
        set
        {
            if (value is null || !Set(ref _selectedTheme, value)) return;
            _applyTheme?.Invoke(value.Theme);
        }
    }

    /// <summary>Simulation only: make each read take four seconds, so a detach can land mid-read.</summary>
    public bool SlowReads
    {
        get => _slowReads;
        set
        {
            if (!Set(ref _slowReads, value)) return;
#if SIMULATION
            if (_source is SimulatedBatteryDataSource sim) sim.ReadDelay = value ? SlowReadDelay : TimeSpan.Zero;
#endif
        }
    }

    // ---- Status ------------------------------------------------------------------------

    public string LastUpdatedText
    {
        get => _lastUpdatedText;
        private set { if (Set(ref _lastUpdatedText, value)) OnPropertyChanged(nameof(LiveText)); }
    }
    public string StatusMessage { get => _statusMessage; private set => Set(ref _statusMessage, value); }
    public string SystemChargeText { get => _systemChargeText; private set => Set(ref _systemChargeText, value); }
    public string SelectedStaleText
    {
        get => _selectedStaleText;
        private set { if (Set(ref _selectedStaleText, value)) OnPropertyChanged(nameof(IsSelectedStale)); }
    }
    public bool IsSelectedStale => _selectedStaleText.Length > 0;
    public string SimulationBanner { get => _simulationBanner; private set => Set(ref _simulationBanner, value); }
    public bool IsSimulated { get => _isSimulated; private set => Set(ref _isSimulated, value); }
    /// <summary>True while at least one manual refresh is still reading (a double F5 keeps it on).</summary>
    public bool IsRefreshing => _refreshesRunning > 0;

    /// <summary>True when the last refresh failed as a whole and the readings shown are old.</summary>
    public bool IsDataStale { get => _isDataStale; private set => Set(ref _isDataStale, value); }

    public bool HasBatteries => Batteries.Count > 0;
    public bool IsEmpty => _hasLoaded && Batteries.Count == 0;
    public bool IsLoading => !_hasLoaded;

    public string EmptyTitle => "No internal battery found";

    public string EmptyText => IsSimulated
        ? "The simulated PC has no battery connected. Attach one above, or choose another data source."
        : "Windows does not report an internal battery on this PC. This is normal for a desktop. " +
          "If a battery was just attached, it appears here on the next refresh.";

    // ---- Source handling ---------------------------------------------------------------

    private void StartSource(string? key)
    {
        if (_monitor is not null)
        {
            _monitor.Updated -= OnMonitorUpdated;
            _monitor.Dispose();
        }
#if SIMULATION
        if (_source is SimulatedBatteryDataSource oldSim) oldSim.Changed -= OnSimulationChanged;
#endif

        Batteries.Clear();
        SelectedBattery = null;
        Details.Clear();
        _isPaused = false;
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(PauseText));
        IsComparing = false;
        _hasLoaded = false;
        IsDataStale = false;
        LastUpdatedText = "Not updated yet";
        SystemChargeText = BatteryDetails.Unavailable;
        NotifyListState();

        _source = _sourceFactory(key);
        IsSimulated = _source.IsSimulated;
        // "Simulated: Two batteries, same model" -> "Two batteries, same model"; the banner says "Simulated data." itself.
        SimulationBanner = _source.IsSimulated ? StripPrefix(_source.Description, "Simulated: ") : "";
        OnPropertyChanged(nameof(EmptyText));

        SimSlots.Clear();
#if SIMULATION
        if (_source is SimulatedBatteryDataSource sim)
        {
            sim.ReadDelay = _slowReads ? SlowReadDelay : TimeSpan.Zero;
            sim.Changed += OnSimulationChanged;
            SimChargerText = sim.ChargerConnected ? "Unplug charger" : "Plug in charger";
            foreach (var slot in sim.Slots)
            {
                var id = slot.DeviceId;
                SimSlots.Add(new SimSlotViewModel(id, slot.Number, slot.Attached, new RelayCommand(() => ToggleSimSlot(id))));
            }
        }
#endif

        _monitor = new BatteryMonitor(_source) { Interval = _selectedInterval.Interval };
        _monitor.Updated += OnMonitorUpdated;
        _monitor.Start();
    }

#if SIMULATION
    /// <summary>Simulation only: "Unplug charger" / "Plug in charger".</summary>
    public string SimChargerText { get => _simChargerText; private set => Set(ref _simChargerText, value); }
    private string _simChargerText = "";
    public RelayCommand SimChargerCommand => _simChargerCommand ??= new RelayCommand(() =>
    {
        if (_source is not SimulatedBatteryDataSource sim) return;
        sim.SetChargerConnected(!sim.ChargerConnected);
        SimChargerText = sim.ChargerConnected ? "Unplug charger" : "Plug in charger";
    });
    private RelayCommand? _simChargerCommand;

    private void ToggleSimSlot(string deviceId)
    {
        if (_source is not SimulatedBatteryDataSource sim) return;
        var slot = sim.Slots.FirstOrDefault(s => s.DeviceId == deviceId);
        if (slot is null) return;
        sim.SetAttached(deviceId, !slot.Attached);
    }

    private void OnSimulationChanged(object? sender, EventArgs e)
    {
        if (sender is not SimulatedBatteryDataSource sim) return;
        var slots = sim.Slots;
        _post(() =>
        {
            foreach (var vm in SimSlots)
                vm.Attached = slots.FirstOrDefault(s => s.DeviceId == vm.DeviceId)?.Attached ?? vm.Attached;
        });
        // Same as a Windows device-change notification: read again straight away.
        RequestRefresh();
    }
#endif

    /// <summary>
    /// Asks for a refresh without waiting. Used for Windows notifications. While paused, only a
    /// battery being attached or removed is read; charge-level notifications are ignored so the
    /// values hold still (Resume reads at once).
    /// </summary>
    public void RequestRefresh(bool batteryAddedOrRemoved = true)
    {
        if (_disposed) return;
        if (_isPaused && !batteryAddedOrRemoved) return;
        _ = _monitor.RefreshNowAsync();
    }

    public async Task RefreshAsync()
    {
        if (_disposed) return;
        var monitor = _monitor;
        _post(() => { _refreshesRunning++; OnPropertyChanged(nameof(IsRefreshing)); });
        try
        {
            await monitor.RefreshNowAsync().ConfigureAwait(false);
        }
        finally
        {
            _post(() => { _refreshesRunning = Math.Max(0, _refreshesRunning - 1); OnPropertyChanged(nameof(IsRefreshing)); });
        }
    }

    private void OnMonitorUpdated(object? sender, MonitorUpdate update)
    {
        _post(() =>
        {
            if (_disposed || !ReferenceEquals(sender, _monitor)) return;
            ApplyUpdate(update);
        });
    }

    // ---- Applying a refresh --------------------------------------------------------------

    internal void ApplyUpdate(MonitorUpdate update)
    {
        var present = update.Batteries.ToDictionary(b => b.DeviceId, StringComparer.OrdinalIgnoreCase);
        var newlyStale = new List<string>();
        var charger = BatteryLens.App.Controls.PowerPulseKind.None;

        // 1. Update existing cards in place and insert new ones in number order.
        foreach (var state in update.Batteries)
        {
            var existing = Batteries.FirstOrDefault(b => string.Equals(b.DeviceId, state.DeviceId, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                if (state.IsStale && !existing.IsStale) newlyStale.Add(state.Label);
                var pulse = existing.Update(state);
                if (pulse != BatteryLens.App.Controls.PowerPulseKind.None) charger = pulse;
            }
            else
            {
                var index = 0;
                while (index < Batteries.Count && Batteries[index].Number < state.Number) index++;
                Batteries.Insert(index, new BatteryItemViewModel(state) { JustConnected = !update.IsFirst });
            }
        }

        // 2. If the selected battery is gone, move the selection before removing its card.
        string? message = null;
        var selected = _selectedBattery;
        if (selected is not null && !present.ContainsKey(selected.DeviceId))
        {
            var replacement = Batteries.FirstOrDefault(b => present.ContainsKey(b.DeviceId));
            _selectedBattery = null; // allow the change even though the old card is still listed
            SelectedBattery = replacement;
            OnPropertyChanged(nameof(SelectedBattery));
            message = replacement is not null
                ? $"{selected.Label} was disconnected. Showing {replacement.Label}."
                : $"{selected.Label} was disconnected. No battery is connected.";
        }

        // 3. Remove cards of batteries that are gone.
        for (var i = Batteries.Count - 1; i >= 0; i--)
        {
            if (present.ContainsKey(Batteries[i].DeviceId)) continue;
            var gone = Batteries[i];
            Batteries.RemoveAt(i);
            message ??= $"{gone.Label} was disconnected.";
        }

        // 4. Make sure something is selected whenever a battery exists.
        if (_selectedBattery is null && Batteries.Count > 0)
            SelectedBattery = Batteries[0];

        if (message is null && !update.IsFirst && update.Added.Count > 0)
            message = update.Added.Count == 1
                ? $"{update.Added[0].Label} connected."
                : $"{string.Join(" and ", update.Added.Select(a => a.Label))} connected.";

        if (message is null && charger != BatteryLens.App.Controls.PowerPulseKind.None)
            message = charger == BatteryLens.App.Controls.PowerPulseKind.PluggedIn
                ? "Charger connected."
                : "Charger unplugged: running on battery.";

        if (message is null && newlyStale.Count > 0)
            message = $"{string.Join(" and ", newlyStale)} did not respond. Showing the last reading, marked stale.";

        ScaleCells();

        // 5. Header, status bar, detail rows.
        // A failed first read keeps "Looking for batteries…" instead of claiming there is none.
        if (update.SourceError is null || Batteries.Count > 0) _hasLoaded = true;
        NotifyListState();
        OnPropertyChanged(nameof(SelectedTitle));
        OnPropertyChanged(nameof(SelectedSubtitle));
        OnPropertyChanged(nameof(SelectedSerial)); OnPropertyChanged(nameof(HasSelectedSerial));
        OnPropertyChanged(nameof(CanCompare));
        if (_isComparing && !CanCompare) IsComparing = false;

        if (update.SourceError is null)
        {
            IsDataStale = false;
            LastUpdatedText = $"Last updated {update.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}";
            SystemChargeText = FormatSystemCharge(update.System);
            if (_statusFromRefreshFailure) ClearStatus();
        }
        else
        {
            IsDataStale = true;
            SetStatus($"Refresh failed at {update.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}: {update.SourceError} Readings shown are stale.", sticky: true, refreshFailure: true);
        }

        if (message is not null) SetStatus(message);
        else if (!_statusSticky && _statusMessage.Length > 0 && update.Time - _statusSetAt > StatusLifetime) ClearStatus();

        UpdateDetails();
        UpdateComparison();
    }

    /// <summary>
    /// Draws each card's cell to scale: the pack with the largest design capacity fills the
    /// width, the others are shorter in proportion (never below a third, so they stay legible).
    /// Packs reported in different units cannot be compared, so then every cell is full length.
    /// </summary>
    private void ScaleCells()
    {
        double? Size(BatteryItemViewModel b) => b.DesignCapacity ?? b.FullCapacity;
        var sameUnit = Batteries.Select(b => b.CapacityUnit).Distinct().Count() <= 1;
        var max = Batteries.Select(Size).Max() ?? 0;
        foreach (var b in Batteries)
            b.CellScale = sameUnit && max > 0 && Size(b) is { } v ? Math.Clamp(v / max, 0.34, 1) : 1;
    }

    private void UpdateComparison()
    {
        if (!_isComparing)
        {
            if (ComparisonRows.Count > 0) ComparisonRows.Clear();
            return;
        }
        var states = Batteries.Select(b => b.State).ToList();
        var rows = BatteryReport.Compare(states);
        CompareHeaders = Batteries.Select(b => b.State.Reading?.SerialNumber is { } sn && !string.IsNullOrWhiteSpace(sn)
            ? $"{b.Label} · S/N {sn.Trim()}" : b.Label).ToList();

        // Device IDs always differ between two devices, so they are left out of the sentence.
        var differing = rows.Where(r => r.Differs && r.Key != "deviceId").Select(r => r.Label).ToList();
        var compared = rows.Count(r => r.Key != "deviceId");
        CompareSummary = differing.Count == 0
            ? "Identity and condition match on every field."
            : $"{differing.Count} of {compared} fields differ, marked ≠";
        CompareDetail = differing.Count == 0 ? "" : $"Differ: {string.Join(", ", differing)}.";

        var sameShape = ComparisonRows.Count == rows.Count;
        for (var i = 0; sameShape && i < rows.Count; i++)
            sameShape = ComparisonRows[i].Key == rows[i].Key && ComparisonRows[i].Values.Count == rows[i].Values.Count;
        if (sameShape)
        {
            for (var i = 0; i < rows.Count; i++) ComparisonRows[i].Update(rows[i]);
        }
        else
        {
            ComparisonRows.Clear();
            foreach (var row in rows) ComparisonRows.Add(new ComparisonRowViewModel(row));
        }
    }

    private void NotifyListState()
    {
        OnPropertyChanged(nameof(HasBatteries));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(IsShowingDetails));
        OnPropertyChanged(nameof(CanCompare));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsLoading));
    }

    private void UpdateDetails()
    {
        var selected = _selectedBattery;
        if (selected is null)
        {
            if (Details.Count > 0) Details.Clear();
            SelectedDetail = null;
            SelectedStaleText = "";
            return;
        }

        var state = selected.State;
        var rows = BatteryDetails.Build(state);
        var stale = state.IsStale || IsDataStale;

        var sameShape = Details.Count == rows.Count;
        for (var i = 0; sameShape && i < rows.Count; i++)
            sameShape = Details[i].Key == rows[i].Key;

        if (sameShape)
        {
            // Same rows as before: change only the values, so nothing flickers or scrolls.
            for (var i = 0; i < rows.Count; i++) Details[i].Update(rows[i], stale);
        }
        else
        {
            Details.Clear();
            SelectedDetail = null; // the old row object no longer exists
            foreach (var row in rows) Details.Add(new DetailRowViewModel(row, stale));
        }

        if (state.IsStale)
        {
            var when = state.ReadingTime is { } t
                ? $"Live readings are from {t.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}."
                : "No reading has been received yet.";
            SelectedStaleText = $"Stale: {selected.Label} did not answer the latest refresh. {when}";
        }
        else if (IsDataStale)
        {
            SelectedStaleText = "Stale: the latest refresh failed. Live readings are from the last successful refresh.";
        }
        else
        {
            SelectedStaleText = "";
        }
    }

    private static string StripPrefix(string text, string prefix) =>
        text.StartsWith(prefix, StringComparison.Ordinal) ? text[prefix.Length..] : text;

    private static string FormatSystemCharge(SystemPower? system)
    {
        if (system is null) return BatteryDetails.Unavailable;
        if (!system.HasSystemBattery) return $"{BatteryDetails.Unavailable} (no battery)";
        var power = system.OnAcPower switch { true => "on AC power", false => "on battery", _ => "power source unknown" };
        return system.ChargePercent is { } p ? $"{p} % ({power})" : $"{BatteryDetails.Unavailable} ({power})";
    }

    // ---- Status message ------------------------------------------------------------------

    /// <param name="sticky">Stays until replaced, instead of fading after eight seconds.</param>
    /// <param name="refreshFailure">A failed refresh: cleared by the next good refresh. Other
    /// sticky messages (a failed save) stay until the next message.</param>
    /// <summary>A short, fading status message from the window (for example the zoom level).</summary>
    public void ShowStatus(string message) => SetStatus(message);

    private void SetStatus(string message, bool sticky = false, string? reportPath = null, bool refreshFailure = false)
    {
        if (_reportPath != reportPath)
        {
            _reportPath = reportPath;
            OnPropertyChanged(nameof(HasReportLink));
        }
        _statusSetAt = DateTimeOffset.Now;
        _statusSticky = sticky;
        _statusFromRefreshFailure = refreshFailure;
        StatusMessage = message;
    }

    private void ClearStatus()
    {
        if (_reportPath is not null)
        {
            _reportPath = null;
            OnPropertyChanged(nameof(HasReportLink));
        }
        _statusSticky = false;
        _statusFromRefreshFailure = false;
        StatusMessage = "";
    }

    // ---- Copy --------------------------------------------------------------------------

    private void CopyRow(DetailRowViewModel? row, bool withLabel)
    {
        if (row is null)
        {
            SetStatus("Select a row first, then copy.");
            return;
        }
        var text = withLabel ? $"{row.Label}: {row.Value}" : row.Value;
        var ok = _clipboard.SetText(text);
        SetStatus(ok
            ? $"Copied {row.Label} ({_selectedBattery?.Label})."
            : "Could not copy: the clipboard is in use by another app.");
        if (ok) FlashCopied(row, v => row.IsCopied = v);
    }

    private void CopyDetails()
    {
        var selected = _selectedBattery;
        if (selected is null)
        {
            SetStatus("There is no battery to copy.");
            return;
        }
        var text = BatteryDetails.ToPlainText(selected.State, Batteries.Count, IsSimulated);
        SetStatus(_clipboard.SetText(text)
            ? $"Copied all details of {selected.Label}."
            : "Could not copy: the clipboard is in use by another app.");
    }

    private void CopySerial()
    {
        var selected = _selectedBattery;
        var serial = selected?.State.Reading?.SerialNumber?.Trim();
        if (selected is null || string.IsNullOrEmpty(serial))
        {
            SetStatus("This battery does not report a serial number.");
            return;
        }
        var ok = _clipboard.SetText(serial);
        SetStatus(ok
            ? $"Copied the serial number of {selected.Label}."
            : "Could not copy: the clipboard is in use by another app.");
        if (ok) FlashCopied(this, v => IsSerialCopied = v);
    }

    /// <summary>Shows "Copied" on the control for 1.5 seconds; a newer copy restarts it.</summary>
    private void FlashCopied(object target, Action<bool> set)
    {
        var token = _copyTokens.TryGetValue(target, out var t) ? t + 1 : 1;
        _copyTokens[target] = token;
        set(true);
        _ = Task.Delay(1500).ContinueWith(_ => _post(() =>
        {
            if (_copyTokens.TryGetValue(target, out var current) && current == token)
            {
                _copyTokens.Remove(target);
                set(false);
            }
        }), TaskScheduler.Default);
    }

    private void ShowReport()
    {
        if (_reportPath is { } path) RevealFile?.Invoke(path);
    }

    // ---- Save report ---------------------------------------------------------------------

    private void SaveReport()
    {
        if (_askReportPath is null) return;
        var choice = _askReportPath();
        if (choice is not { } c) return;
        try
        {
            var text = BatteryReport.Create(Batteries.Select(b => b.State).ToList(), SystemChargeText, IsSimulated, DateTimeOffset.Now, c.Format);
            System.IO.File.WriteAllText(c.Path, text, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: c.Format == ReportFormat.Csv));
            SetStatus($"Saved the report to {System.IO.Path.GetFileName(c.Path)}.", reportPath: c.Path);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            SetStatus($"Could not save the report: {ex.Message}", sticky: true);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _monitor.Updated -= OnMonitorUpdated;
        _monitor.Dispose();
#if SIMULATION
        if (_source is SimulatedBatteryDataSource sim) sim.Changed -= OnSimulationChanged;
#endif
    }
}

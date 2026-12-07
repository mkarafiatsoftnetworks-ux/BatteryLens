namespace BatteryLens.Core;

/// <summary>Power state bits as reported by the battery (BATTERY_STATUS.PowerState).</summary>
[Flags]
public enum PowerFlags
{
    None = 0,
    OnLine = 1,
    Discharging = 2,
    Charging = 4,
    Critical = 8,
}

/// <summary>
/// One reading of one battery. Every value is nullable: null means the battery did not
/// report it, reported an "unknown" sentinel, or does not support it. Zero is a real value.
/// </summary>
public sealed record BatteryReading
{
    public string? Name { get; init; }
    public string? Manufacturer { get; init; }
    public string? SerialNumber { get; init; }
    /// <summary>Raw chemistry code, for example "LION".</summary>
    public string? Chemistry { get; init; }
    public DateOnly? ManufactureDate { get; init; }

    /// <summary>
    /// True when the battery reports capacity and rate in relative units instead of mWh / mW
    /// (BATTERY_CAPACITY_RELATIVE).
    /// </summary>
    public bool RelativeUnits { get; init; }

    public long? DesignCapacity { get; init; }
    public long? FullChargeCapacity { get; init; }
    public long? RemainingCapacity { get; init; }

    /// <summary>Raw cycle count. Windows documents 0 as "no cycle counter".</summary>
    public long? CycleCount { get; init; }

    public long? VoltageMillivolts { get; init; }

    /// <summary>Signed rate: positive while charging, negative while discharging.</summary>
    public long? Rate { get; init; }

    public double? TemperatureCelsius { get; init; }

    /// <summary>Run time the battery itself estimates (BatteryEstimatedTime).</summary>
    public TimeSpan? DeviceEstimatedRuntime { get; init; }

    /// <summary>Manufacturer's suggested low-battery level (DefaultAlert2).</summary>
    public long? LowThreshold { get; init; }

    /// <summary>Manufacturer's suggested critical-battery level (DefaultAlert1).</summary>
    public long? CriticalThreshold { get; init; }

    public PowerFlags? Power { get; init; }
}

/// <summary>
/// Result of trying to read one battery device. <see cref="Reading"/> is null and
/// <see cref="Error"/> is set when the device is present but did not answer.
/// A device that is gone is simply not in the list.
/// </summary>
public sealed record BatteryReadResult(string DeviceId, BatteryReading? Reading, string? Error);

/// <summary>The overall charge Windows shows in the taskbar, across all batteries.</summary>
public sealed record SystemPower(int? ChargePercent, bool? OnAcPower, bool HasSystemBattery);

public sealed record BatterySnapshot(IReadOnlyList<BatteryReadResult> Batteries, SystemPower? System);

/// <summary>Finds batteries and reads them. Implementations must not touch any UI.</summary>
public interface IBatteryDataSource
{
    /// <summary>Short text for the user, for example "Real hardware".</summary>
    string Description { get; }

    bool IsSimulated { get; }

    Task<BatterySnapshot> ReadAsync(CancellationToken cancellationToken);
}

/// <summary>A battery as tracked by <see cref="BatteryMonitor"/> across refreshes.</summary>
public sealed record BatteryState(
    string DeviceId,
    int Number,
    BatteryReading? Reading,
    DateTimeOffset? ReadingTime,
    bool IsStale,
    string? LastError)
{
    /// <summary>"Battery 1", "Battery 2", ... Stable for the life of the monitor.</summary>
    public string Label => $"Battery {Number}";
}

public sealed record MonitorUpdate(
    IReadOnlyList<BatteryState> Batteries,
    SystemPower? System,
    DateTimeOffset Time,
    IReadOnlyList<BatteryState> Added,
    IReadOnlyList<BatteryState> Removed,
    string? SourceError,
    bool IsFirst);

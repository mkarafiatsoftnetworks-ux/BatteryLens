#if SIMULATION
// Development and test builds only; see Directory.Build.props.
namespace BatteryLens.Core;

public sealed record SimulatedSlot(string DeviceId, int Number, bool Attached, bool Failing);

public sealed record SimulationScenario(string Key, string Title);

/// <summary>
/// A stand-in for real batteries so the same UI can be exercised on a PC without them:
/// one battery, two batteries with the same model name, no battery, missing data,
/// relative units, a battery that fails now and then, and attach/detach at any moment.
/// </summary>
public sealed class SimulatedBatteryDataSource : IBatteryDataSource
{
    public static readonly IReadOnlyList<SimulationScenario> Scenarios =
    [
        new("single", "One battery"),
        new("dual-same-model", "Two batteries, same model"),
        new("no-battery", "No battery"),
        new("missing-data", "Missing data"),
        new("relative-units", "Relative units"),
        new("flaky", "Two batteries, one flaky"),
    ];

    private sealed class Slot
    {
        public required string DeviceId;
        public required int Number;
        public required BatteryReading Baseline;
        public bool Attached = true;
        public bool Failing;
        public int FailEvery;
    }

    private readonly object _gate = new();
    private readonly List<Slot> _slots;
    private readonly TimeProvider _time;
    private readonly DateTimeOffset _start;
    private int _readCount;

    public SimulatedBatteryDataSource(string scenario, TimeProvider? timeProvider = null)
    {
        Scenario = Scenarios.FirstOrDefault(s => string.Equals(s.Key, scenario, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown simulation scenario '{scenario}'.", nameof(scenario));
        _time = timeProvider ?? TimeProvider.System;
        _start = _time.GetUtcNow();
        _slots = BuildSlots(Scenario.Key);
    }

    public SimulationScenario Scenario { get; }

    public string Description => $"Simulated: {Scenario.Title}";

    public bool IsSimulated => true;

    /// <summary>Total time one read takes. Lets a detach land in the middle of a refresh.</summary>
    public TimeSpan ReadDelay { get; set; } = TimeSpan.Zero;

    /// <summary>When true, remaining capacity moves over time so live refresh is visible.</summary>
    public bool Drift { get; set; } = true;

    /// <summary>Raised after attach/detach, like a Windows device-change notification.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<SimulatedSlot> Slots
    {
        get
        {
            lock (_gate) return _slots.Select(s => new SimulatedSlot(s.DeviceId, s.Number, s.Attached, s.Failing)).ToList();
        }
    }

    public void SetAttached(string deviceId, bool attached)
    {
        lock (_gate)
        {
            var slot = _slots.FirstOrDefault(s => s.DeviceId == deviceId);
            if (slot is null || slot.Attached == attached) return;
            slot.Attached = attached;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetFailing(string deviceId, bool failing)
    {
        lock (_gate)
        {
            var slot = _slots.FirstOrDefault(s => s.DeviceId == deviceId);
            if (slot is null) return;
            slot.Failing = failing;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<BatterySnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        List<Slot> present;
        lock (_gate) present = _slots.Where(s => s.Attached).ToList();
        var readNumber = Interlocked.Increment(ref _readCount);

        var results = new List<BatteryReadResult>();
        var perSlotDelay = present.Count > 0 ? ReadDelay / present.Count : ReadDelay;
        if (present.Count == 0 && ReadDelay > TimeSpan.Zero)
            await Task.Delay(ReadDelay, cancellationToken).ConfigureAwait(false);

        foreach (var slot in present)
        {
            if (perSlotDelay > TimeSpan.Zero)
                await Task.Delay(perSlotDelay, cancellationToken).ConfigureAwait(false);

            bool attached, failing;
            lock (_gate)
            {
                attached = slot.Attached;
                failing = slot.Failing || (slot.FailEvery > 0 && readNumber % slot.FailEvery == 0);
            }

            // Detached while this read was running: the device is gone, so it yields nothing.
            if (!attached) continue;

            results.Add(failing
                ? new BatteryReadResult(slot.DeviceId, null, "The battery did not respond (simulated failure).")
                : new BatteryReadResult(slot.DeviceId, Evolve(slot.Baseline), null));
        }

        return new BatterySnapshot(results, SystemPowerFrom(results));
    }

    private BatteryReading Evolve(BatteryReading b)
    {
        if (!Drift || b.Rate is null or 0 || b.RemainingCapacity is null || b.FullChargeCapacity is not > 0) return b;

        // Run the clock 60 times faster so charge visibly moves between refreshes.
        var hours = (_time.GetUtcNow() - _start).TotalHours * 60.0;
        var remaining = b.RemainingCapacity.Value + (long)(b.Rate.Value * hours);
        var voltage = b.VoltageMillivolts is { } v
            ? v + (long)(Math.Sin((_time.GetUtcNow() - _start).TotalSeconds / 7.0) * 12)
            : (long?)null;

        if (remaining >= b.FullChargeCapacity.Value)
            return b with { RemainingCapacity = b.FullChargeCapacity, Rate = 0, Power = PowerFlags.OnLine, VoltageMillivolts = voltage };
        if (remaining <= 0)
            return b with { RemainingCapacity = 0, Rate = 0, Power = PowerFlags.Critical, VoltageMillivolts = voltage };
        return b with { RemainingCapacity = remaining, VoltageMillivolts = voltage };
    }

    private static SystemPower SystemPowerFrom(List<BatteryReadResult> results)
    {
        var readings = results.Where(r => r.Reading is not null).Select(r => r.Reading!).ToList();
        if (readings.Count == 0) return new SystemPower(null, true, false);

        long remaining = 0, full = 0;
        foreach (var r in readings)
        {
            if (r.RemainingCapacity is { } rem && r.FullChargeCapacity is > 0)
            {
                remaining += rem;
                full += r.FullChargeCapacity.Value;
            }
        }
        var onAc = readings.Any(r => r.Power is { } p && (p.HasFlag(PowerFlags.OnLine) || p.HasFlag(PowerFlags.Charging)));
        return new SystemPower(full > 0 ? (int)Math.Round(100.0 * remaining / full) : null, onAc, true);
    }

    private static List<Slot> BuildSlots(string scenario)
    {
        static Slot Make(int number, BatteryReading reading, int failEvery = 0) => new()
        {
            DeviceId = $@"\\?\simulated#battery#{number}#{{72631e54-78a4-11d0-bcf7-00aa00b7b32a}}",
            Number = number,
            Baseline = reading,
            FailEvery = failEvery,
        };

        var single = new BatteryReading
        {
            Name = "BL-4500",
            Manufacturer = "Contoso Energy",
            SerialNumber = "A1B2-00417",
            Chemistry = "LION",
            ManufactureDate = new DateOnly(2023, 3, 14),
            DesignCapacity = 57000,
            FullChargeCapacity = 51870,
            RemainingCapacity = 38200,
            CycleCount = 212,
            VoltageMillivolts = 11640,
            Rate = -9800,
            TemperatureCelsius = 31.4,
            LowThreshold = 5700,
            CriticalThreshold = 2850,
            Power = PowerFlags.Discharging,
        };

        // Same model name on both packs, as on a detachable with a screen and a base battery.
        var screenPack = new BatteryReading
        {
            Name = "X910 Pack",
            Manufacturer = "Fabrikam",
            SerialNumber = "0412508731",
            Chemistry = "LION",
            ManufactureDate = new DateOnly(2020, 6, 2),
            DesignCapacity = 22785,
            FullChargeCapacity = 20110,
            RemainingCapacity = 15480,
            CycleCount = 341,
            VoltageMillivolts = 7912,
            Rate = 6400,
            TemperatureCelsius = 33.1,
            LowThreshold = 2278,
            CriticalThreshold = 1139,
            Power = PowerFlags.OnLine | PowerFlags.Charging,
        };
        var basePack = screenPack with
        {
            SerialNumber = "0387114406",
            ManufactureDate = new DateOnly(2020, 5, 19),
            DesignCapacity = 62186,
            FullChargeCapacity = 44150,
            RemainingCapacity = 30020,
            CycleCount = 498,
            VoltageMillivolts = 11208,
            Rate = 0,
            TemperatureCelsius = 29.6,
            LowThreshold = 6218,
            CriticalThreshold = 3109,
            Power = PowerFlags.OnLine,
        };

        return scenario switch
        {
            "single" => [Make(1, single)],
            "dual-same-model" => [Make(1, screenPack), Make(2, basePack)],
            "no-battery" => [],
            "missing-data" =>
            [
                Make(1, new BatteryReading
                {
                    Name = "Generic Battery",
                    Chemistry = "LiP",
                    DesignCapacity = null,
                    FullChargeCapacity = 41300,
                    RemainingCapacity = 0,
                    CycleCount = 0,
                    VoltageMillivolts = 10350,
                    Rate = 0,
                    TemperatureCelsius = null,
                    Power = PowerFlags.OnLine,
                }),
            ],
            "relative-units" =>
            [
                Make(1, new BatteryReading
                {
                    Name = "Relative Gauge Battery",
                    Manufacturer = "Northwind",
                    Chemistry = "NiMH",
                    RelativeUnits = true,
                    DesignCapacity = 100,
                    FullChargeCapacity = 86,
                    RemainingCapacity = 61,
                    Rate = -20,
                    VoltageMillivolts = 7200,
                    LowThreshold = 10,
                    CriticalThreshold = 5,
                    Power = PowerFlags.Discharging,
                }),
            ],
            "flaky" => [Make(1, screenPack), Make(2, basePack, failEvery: 2)],
            _ => [],
        };
    }
}
#endif

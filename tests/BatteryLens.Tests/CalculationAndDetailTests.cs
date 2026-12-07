using System.Globalization;
using BatteryLens.Core;

namespace BatteryLens.Tests;

public class CalculationTests
{
    [Fact]
    public void Health_is_full_charge_divided_by_design_times_100()
    {
        Assert.Equal(91.0, BatteryCalculations.HealthPercent(51870, 57000)!.Value, 3);
        Assert.Equal(9.0, BatteryCalculations.WearPercent(51870, 57000)!.Value, 3);
    }

    [Theory]
    [InlineData(51870L, null)]
    [InlineData(51870L, 0L)]
    [InlineData(51870L, -5L)]
    [InlineData(null, 57000L)]
    [InlineData(-1L, 57000L)]
    public void Health_is_unavailable_when_a_capacity_is_missing_or_invalid(long? full, long? design)
    {
        Assert.Null(BatteryCalculations.HealthPercent(full, design));
        Assert.Null(BatteryCalculations.WearPercent(full, design));
    }

    [Fact]
    public void A_full_charge_capacity_of_zero_is_a_dead_pack_not_a_missing_value()
    {
        Assert.Equal(0.0, BatteryCalculations.HealthPercent(0, 57000));
        Assert.Equal(HealthLevel.Worn, BatteryCalculations.LevelFor(BatteryCalculations.HealthPercent(0, 57000)));
    }

    [Theory]
    [InlineData(39990L, 50000L, "79 % (Fair)", "79.9 % (Fair)")]   // 79.98 %: must not read "80 % Fair"
    [InlineData(40000L, 50000L, "80 % (Good)", "80.0 % (Good)")]
    [InlineData(37480L, 50000L, "74 % (Replace)", "74.9 % (Replace)")] // 74.96 %: must not read "75 % Replace"
    public void Shown_health_and_its_rating_always_agree(long full, long design, string summary, string detail)
    {
        var state = new BatteryState("id", 1, new BatteryReading { FullChargeCapacity = full, DesignCapacity = design }, DateTimeOffset.Now, false, null);
        Assert.Equal(summary, BatteryDetails.Summarize(state, CultureInfo.InvariantCulture).HealthText);
        Assert.Equal(detail, BatteryDetails.Build(state, CultureInfo.InvariantCulture).Single(r => r.Key == "health").Value);
    }

    [Fact]
    public void Battery_position_never_reads_3_of_2()
    {
        Assert.Equal("Battery 2 of 2", BatteryDetails.PositionText(2, 2, capitalised: true));
        Assert.Equal("Battery 3 (2 connected)", BatteryDetails.PositionText(3, 2, capitalised: true));
    }

    [Fact]
    public void Wear_never_goes_below_zero_when_full_charge_exceeds_design()
    {
        Assert.Equal(0.0, BatteryCalculations.WearPercent(58000, 57000));
        Assert.True(BatteryCalculations.HealthPercent(58000, 57000) > 100);
    }

    [Fact]
    public void Charge_is_separate_from_health_and_keeps_a_real_zero()
    {
        Assert.Equal(0.0, BatteryCalculations.ChargePercent(0, 41300));
        Assert.Equal(50.0, BatteryCalculations.ChargePercent(10000, 20000));
        Assert.Null(BatteryCalculations.ChargePercent(null, 20000));
        Assert.Null(BatteryCalculations.ChargePercent(10000, null));
    }

    [Fact]
    public void Time_to_empty_is_calculated_from_rate_only_while_discharging()
    {
        var r = new BatteryReading { RemainingCapacity = 30000, FullChargeCapacity = 50000, Rate = -10000, Power = PowerFlags.Discharging };
        var estimate = BatteryCalculations.TimeToEmpty(r)!;
        Assert.Equal(TimeSpan.FromHours(3), estimate.Duration);
        Assert.Equal(EstimateSource.CalculatedFromRate, estimate.Source);
        Assert.Null(BatteryCalculations.TimeToFull(r));

        Assert.Null(BatteryCalculations.TimeToEmpty(r with { Rate = null }));
        Assert.Null(BatteryCalculations.TimeToEmpty(r with { Rate = 0 }));
        Assert.Null(BatteryCalculations.TimeToEmpty(r with { Power = PowerFlags.OnLine }));
    }

    [Fact]
    public void A_time_reported_by_the_battery_is_preferred_and_labelled_as_such()
    {
        var r = new BatteryReading
        {
            RemainingCapacity = 30000, FullChargeCapacity = 50000, Rate = -10000,
            Power = PowerFlags.Discharging, DeviceEstimatedRuntime = TimeSpan.FromMinutes(95),
        };
        var estimate = BatteryCalculations.TimeToEmpty(r)!;
        Assert.Equal(TimeSpan.FromMinutes(95), estimate.Duration);
        Assert.Equal(EstimateSource.ReportedByBattery, estimate.Source);
    }

    [Fact]
    public void Time_to_full_uses_the_missing_capacity_and_the_charge_rate()
    {
        var r = new BatteryReading { RemainingCapacity = 30000, FullChargeCapacity = 50000, Rate = 10000, Power = PowerFlags.OnLine | PowerFlags.Charging };
        Assert.Equal(TimeSpan.FromHours(2), BatteryCalculations.TimeToFull(r)!.Duration);
        Assert.Null(BatteryCalculations.TimeToEmpty(r));
    }
}

public class AdviceAndLowWarningTests
{
    [Theory]
    [InlineData(51870L, 57000L, "Good. No action needed.")]
    [InlineData(44150L, 62186L, "Replace. Health is below 75 %; this battery needs to be replaced.")]
    [InlineData(44000L, 57000L, "Fair. Runtime is shorter than when new; plan a replacement before health drops below 75 %.")]
    [InlineData(42750L, 57000L, "Fair. Runtime is shorter than when new; plan a replacement before health drops below 75 %.")]
    [InlineData(42693L, 57000L, "Replace. Health is below 75 %; this battery needs to be replaced.")]
    [InlineData(30000L, 57000L, "Replace. Health is below 75 %; this battery needs to be replaced.")]
    public void Assessment_follows_health_and_recommends_replacement_only_when_worn(long full, long design, string expected)
    {
        var level = BatteryCalculations.LevelFor(BatteryCalculations.HealthPercent(full, design));
        Assert.Equal(expected, BatteryDetails.Advice(level));
    }

    [Fact]
    public void Time_to_low_warning_stops_at_the_low_threshold_not_at_empty()
    {
        var r = new BatteryReading { RemainingCapacity = 30000, FullChargeCapacity = 50000, LowThreshold = 5000, Rate = -10000, Power = PowerFlags.Discharging };
        Assert.Equal(TimeSpan.FromHours(2.5), BatteryCalculations.TimeToLowWarning(r)!.Duration);
        Assert.Equal(TimeSpan.FromHours(3), BatteryCalculations.TimeToEmpty(r)!.Duration);

        Assert.Equal(TimeSpan.Zero, BatteryCalculations.TimeToLowWarning(r with { RemainingCapacity = 4000 })!.Duration);
        Assert.Null(BatteryCalculations.TimeToLowWarning(r with { LowThreshold = null }));
        Assert.Null(BatteryCalculations.TimeToLowWarning(r with { LowThreshold = 0 }));
        Assert.Null(BatteryCalculations.TimeToLowWarning(r with { Rate = null }));
        Assert.Null(BatteryCalculations.TimeToLowWarning(r with { Power = PowerFlags.OnLine | PowerFlags.Charging, Rate = 10000 }));
    }
}

public class DetailTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static async Task<List<BatteryState>> ReadAsync(string scenario)
    {
        var source = new SimulatedBatteryDataSource(scenario) { Drift = false };
        using var monitor = new BatteryMonitor(source);
        return (await monitor.RefreshNowAsync()).Batteries.ToList();
    }

    private static string Value(IReadOnlyList<DetailRow> rows, string key) => rows.Single(r => r.Key == key).Value;

    [Fact]
    public async Task Single_battery_shows_identity_health_capacity_and_live_readings()
    {
        var battery = Assert.Single(await ReadAsync("single"));
        var rows = BatteryDetails.Build(battery, Inv);

        Assert.Equal("Battery 1", Value(rows, "label"));
        Assert.Equal("BL-4500", Value(rows, "name"));
        Assert.Equal("Contoso Energy", Value(rows, "manufacturer"));
        Assert.Equal("A1B2-00417", Value(rows, "serial"));
        Assert.Equal("Lithium-ion (LION)", Value(rows, "chemistry"));
        Assert.Equal("2023-03-14", Value(rows, "mfgDate"));

        Assert.Equal("91.0 % (Good)", Value(rows, "health"));
        Assert.Equal("9.0 % of the original capacity lost", Value(rows, "wear"));
        Assert.Equal("Good. No action needed.", Value(rows, "advice"));
        Assert.Equal("212 cycles", Value(rows, "cycles"));
        Assert.Equal("57,000 mWh", Value(rows, "design"));
        Assert.Equal("51,870 mWh", Value(rows, "full"));

        Assert.Equal("73.6 %", Value(rows, "charge"));
        Assert.Equal("38,200 mWh", Value(rows, "remaining"));
        Assert.Equal("Discharging", Value(rows, "state"));
        Assert.Equal("11,640 mV (11.64 V)", Value(rows, "voltage"));
        Assert.Equal("-9,800 mW (discharging)", Value(rows, "rate"));
        Assert.Equal("31.4 °C", Value(rows, "temperature"));

        Assert.Equal("3 h 54 min (estimate calculated from the current rate)", Value(rows, "timeToEmpty"));
        Assert.Equal("Unavailable (not charging)", Value(rows, "timeToFull"));
        // (38,200 - 5,700) mWh / 9,800 mW = 3.316 h
        Assert.Equal("3 h 19 min (estimate calculated from the current rate)", Value(rows, "timeToLow"));
        Assert.Equal("5,700 mWh", Value(rows, "lowThreshold"));
        Assert.Equal("2,850 mWh", Value(rows, "criticalThreshold"));
    }

    [Fact]
    public async Task Missing_readings_are_unavailable_and_valid_zeros_are_kept()
    {
        var battery = Assert.Single(await ReadAsync("missing-data"));
        var rows = BatteryDetails.Build(battery, Inv);

        Assert.StartsWith("Unavailable", Value(rows, "cycles"));
        Assert.Equal("Unavailable", Value(rows, "temperature"));
        Assert.Equal("Unavailable", Value(rows, "design"));
        Assert.Equal("Unavailable (design capacity not reported)", Value(rows, "health"));
        Assert.Equal("Unavailable (design capacity not reported)", Value(rows, "wear"));
        Assert.Equal("Unavailable (design capacity not reported)", Value(rows, "advice"));
        Assert.Equal("Unavailable (not discharging)", Value(rows, "timeToLow"));
        Assert.Equal("Unavailable", Value(rows, "serial"));
        Assert.Equal("Unavailable", Value(rows, "manufacturer"));
        Assert.Equal("Unavailable", Value(rows, "mfgDate"));
        Assert.False(rows.Single(r => r.Key == "health").IsAvailable);

        // Zero remaining capacity, zero rate and 0 % charge are real readings.
        Assert.Equal("0 mWh", Value(rows, "remaining"));
        Assert.Equal("0 mW", Value(rows, "rate"));
        Assert.Equal("0.0 %", Value(rows, "charge"));
        Assert.Equal("41,300 mWh", Value(rows, "full"));

        var summary = BatteryDetails.Summarize(battery, Inv);
        Assert.Null(summary.HealthPercent);
        Assert.Equal("Unavailable", summary.HealthText);
        Assert.Equal("0 %", summary.ChargeText);
    }

    [Fact]
    public async Task Relative_units_are_labelled_and_never_shown_as_mWh()
    {
        var battery = Assert.Single(await ReadAsync("relative-units"));
        var rows = BatteryDetails.Build(battery, Inv);

        Assert.Equal("100 relative units", Value(rows, "design"));
        Assert.Equal("86 relative units", Value(rows, "full"));
        Assert.Equal("61 relative units", Value(rows, "remaining"));
        Assert.Equal("-20 relative units/h (discharging)", Value(rows, "rate"));
        Assert.Equal("86.0 % (Good)", Value(rows, "health"));
        Assert.Contains("3 h 03 min", Value(rows, "timeToEmpty"));
        Assert.DoesNotContain(rows, r => r.Value.Contains("mWh") || r.Value.Contains("mW "));
    }

    [Fact]
    public async Task Copied_text_names_the_battery_so_two_packs_can_be_told_apart()
    {
        var batteries = await ReadAsync("dual-same-model");
        var first = BatteryDetails.ToPlainText(batteries[0], batteries.Count, simulated: true, Inv);
        var second = BatteryDetails.ToPlainText(batteries[1], batteries.Count, simulated: true, Inv);

        Assert.StartsWith("Battery 1 of 2: X910 Pack", first);
        Assert.StartsWith("Battery 2 of 2: X910 Pack", second);
        Assert.Contains("0412508731", first);
        Assert.Contains("0387114406", second);
        Assert.Contains("Simulated data", second);
        Assert.Contains("Identity", second);
        Assert.Contains("Estimates and thresholds", second);
    }

    [Fact]
    public void Device_id_is_shortened_to_the_instance_path()
    {
        Assert.Equal(@"ACPI\PNP0C0A\1",
            BatteryDetails.DisplayDeviceId(@"\\?\acpi#pnp0c0a#1#{72631e54-78a4-11d0-bcf7-00aa00b7b32a}"));
    }
}

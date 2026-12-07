using System.Globalization;
using BatteryLens.Core;

namespace BatteryLens.Tests;

public class ReportAndCompareTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly DateTimeOffset At = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);

    private static async Task<List<BatteryState>> ReadAsync(string scenario)
    {
        var source = new SimulatedBatteryDataSource(scenario) { Drift = false };
        using var monitor = new BatteryMonitor(source);
        return (await monitor.RefreshNowAsync()).Batteries.ToList();
    }

    [Fact]
    public async Task Compare_flags_differing_identity_fields_but_never_live_readings()
    {
        var batteries = await ReadAsync("dual-same-model");
        var rows = BatteryReport.Compare(batteries, Inv);

        Assert.DoesNotContain(rows, r => r.Key == "label");
        Assert.All(rows, r => Assert.Equal(2, r.Values.Count));
        Assert.True(rows.Single(r => r.Key == "serial").Differs);
        Assert.False(rows.Single(r => r.Key == "name").Differs);   // same model on both packs
        Assert.False(rows.Single(r => r.Key == "manufacturer").Differs);
        Assert.Contains(rows, r => r.Group == BatteryDetails.GroupLive);
        Assert.All(rows.Where(r => r.Group == BatteryDetails.GroupLive), r => Assert.False(r.Differs));
    }

    [Fact]
    public async Task Text_report_lists_every_battery_and_flags_simulation()
    {
        var batteries = await ReadAsync("dual-same-model");
        var text = BatteryReport.Create(batteries, "71 % (on AC power)", simulated: true, At, ReportFormat.Text, Inv);

        Assert.Contains("Batteries found: 2", text);
        Assert.Contains("SIMULATED DATA", text);
        Assert.Contains("0412508731", text);
        Assert.Contains("0387114406", text);
    }

    [Fact]
    public async Task Csv_report_has_one_quoted_line_per_field()
    {
        var batteries = await ReadAsync("single");
        var csv = BatteryReport.Create(batteries, "x", simulated: true, At, ReportFormat.Csv, Inv);
        var lines = csv.TrimEnd().Split(Environment.NewLine);

        Assert.Equal("Battery,Group,Field,Value", lines[0]);
        Assert.Equal(BatteryDetails.Build(batteries[0], Inv).Count, lines.Length - 1);
        Assert.All(lines.Skip(1), l => Assert.StartsWith("\"Battery 1\",", l));
    }

    [Fact]
    public async Task Csv_cells_that_look_like_formulas_are_made_plain_text()
    {
        var states = await ReadAsync("single");
        var csv = BatteryReport.Create(states, "", true, DateTimeOffset.Now, ReportFormat.Csv, CultureInfo.InvariantCulture);
        Assert.Contains(",\"'-9,800 mW", csv);   // the discharge rate
        Assert.DoesNotContain(",\"-", csv);
        Assert.DoesNotContain(",\"=", csv);
        Assert.DoesNotContain(",\"+", csv);
    }

    [Fact]
    public async Task Html_report_escapes_text()
    {
        var batteries = await ReadAsync("single");
        var html = BatteryReport.Create(batteries, "<b>50 %</b>", simulated: false, At, ReportFormat.Html, Inv);

        Assert.StartsWith("<!doctype html>", html);
        Assert.Contains("&lt;b&gt;50 %&lt;/b&gt;", html);
        Assert.DoesNotContain("Simulated data.", html);
    }

    [Fact]
    public void Report_with_no_battery_says_so()
    {
        var text = BatteryReport.Create([], "Unavailable (no battery)", simulated: false, At, ReportFormat.Text, Inv);
        Assert.Contains("No internal battery found.", text);
    }
}

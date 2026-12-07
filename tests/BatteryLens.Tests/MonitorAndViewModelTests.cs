using System.Diagnostics;
using BatteryLens.App.ViewModels;
using BatteryLens.Core;

namespace BatteryLens.Tests;

public class MonitorTests
{
    [Fact]
    public async Task Two_batteries_with_the_same_name_are_separate_entries()
    {
        var source = new SimulatedBatteryDataSource("dual-same-model") { Drift = false };
        using var monitor = new BatteryMonitor(source);

        var update = await monitor.RefreshNowAsync();

        Assert.Equal(2, update.Batteries.Count);
        Assert.Equal(["Battery 1", "Battery 2"], update.Batteries.Select(b => b.Label));
        Assert.Equal(update.Batteries[0].Reading!.Name, update.Batteries[1].Reading!.Name);
        Assert.NotEqual(update.Batteries[0].Reading!.SerialNumber, update.Batteries[1].Reading!.SerialNumber);
        Assert.Equal(20110, update.Batteries[0].Reading!.FullChargeCapacity);
        Assert.Equal(44150, update.Batteries[1].Reading!.FullChargeCapacity);
        Assert.NotEqual(update.Batteries[0].DeviceId, update.Batteries[1].DeviceId);
    }

    [Fact]
    public async Task Detaching_during_a_refresh_removes_the_battery_and_reattaching_restores_its_label()
    {
        var source = new SimulatedBatteryDataSource("dual-same-model") { Drift = false };
        using var monitor = new BatteryMonitor(source);
        await monitor.RefreshNowAsync();
        var second = source.Slots[1].DeviceId;

        // The read takes 400 ms; the battery is pulled 60 ms into it.
        source.ReadDelay = TimeSpan.FromMilliseconds(400);
        var running = monitor.RefreshNowAsync();
        await Task.Delay(60);
        source.SetAttached(second, false);
        var update = await running;

        Assert.Null(update.SourceError);
        var remaining = Assert.Single(update.Batteries);
        Assert.Equal("Battery 1", remaining.Label);
        Assert.Equal("Battery 2", Assert.Single(update.Removed).Label);

        source.ReadDelay = TimeSpan.Zero;
        source.SetAttached(second, true);
        update = await monitor.RefreshNowAsync();

        Assert.Equal(2, update.Batteries.Count);
        var restored = Assert.Single(update.Added);
        Assert.Equal("Battery 2", restored.Label);
        Assert.Equal(second, restored.DeviceId);
        Assert.False(restored.IsStale);
    }

    [Fact]
    public async Task A_battery_that_fails_to_answer_keeps_its_last_reading_marked_stale()
    {
        var source = new SimulatedBatteryDataSource("dual-same-model") { Drift = false };
        using var monitor = new BatteryMonitor(source);
        var good = await monitor.RefreshNowAsync();
        var second = source.Slots[1].DeviceId;

        source.SetFailing(second, true);
        var update = await monitor.RefreshNowAsync();

        Assert.Equal(2, update.Batteries.Count);
        Assert.False(update.Batteries[0].IsStale);
        Assert.True(update.Batteries[1].IsStale);
        Assert.NotNull(update.Batteries[1].LastError);
        Assert.Equal(good.Batteries[1].Reading, update.Batteries[1].Reading);
        Assert.Equal(good.Batteries[1].ReadingTime, update.Batteries[1].ReadingTime);
        Assert.Empty(update.Removed);

        source.SetFailing(second, false);
        update = await monitor.RefreshNowAsync();
        Assert.False(update.Batteries[1].IsStale);
    }

    [Fact]
    public async Task No_battery_gives_an_empty_list_and_refresh_stays_responsive()
    {
        var source = new SimulatedBatteryDataSource("no-battery");
        using var monitor = new BatteryMonitor(source) { Interval = TimeSpan.FromMilliseconds(100) };
        var automatic = 0;
        monitor.Updated += (_, _) => Interlocked.Increment(ref automatic);
        monitor.Start();

        var watch = Stopwatch.StartNew();
        var updates = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => monitor.RefreshNowAsync()));
        await Task.Delay(450);

        Assert.All(updates, u => Assert.Empty(u.Batteries));
        Assert.All(updates, u => Assert.Null(u.SourceError));
        Assert.False(updates[0].System!.HasSystemBattery);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
        Assert.True(automatic >= 3, $"automatic refresh ran {automatic} times");
    }

    [Fact]
    public async Task A_read_that_hangs_times_out_and_marks_the_readings_stale()
    {
        var source = new SimulatedBatteryDataSource("single") { Drift = false };
        using var monitor = new BatteryMonitor(source) { ReadTimeout = TimeSpan.FromMilliseconds(150) };
        await monitor.RefreshNowAsync();

        source.ReadDelay = TimeSpan.FromSeconds(30);
        var update = await monitor.RefreshNowAsync();

        Assert.NotNull(update.SourceError);
        var battery = Assert.Single(update.Batteries);
        Assert.True(battery.IsStale);
        Assert.NotNull(battery.Reading);
    }
}

public class ViewModelTests
{
    private sealed class FakeClipboard : IClipboardService
    {
        public string? Text;
        public bool SetText(string text) { Text = text; return true; }
    }

    private static (MainViewModel Vm, SimulatedBatteryDataSource Source, FakeClipboard Clipboard) Create(string scenario)
    {
        SimulatedBatteryDataSource? created = null;
        var clipboard = new FakeClipboard();
        var vm = new MainViewModel(
            key => created = new SimulatedBatteryDataSource(key ?? scenario) { Drift = false },
            action => action(),
            clipboard,
            scenario);
        return (vm, created!, clipboard);
    }

    private static string Detail(MainViewModel vm, string key) => vm.Details.Single(d => d.Key == key).Value;

    [Fact]
    public async Task Switching_between_two_same_named_batteries_shows_each_ones_values()
    {
        var (vm, _, _) = Create("dual-same-model");
        using var _vm = vm;
        await vm.RefreshAsync();

        Assert.Equal(2, vm.Batteries.Count);
        Assert.Equal("Battery 1", vm.SelectedBattery!.Label);
        Assert.Equal("0412508731", Detail(vm, "serial"));
        Assert.Equal("22,785 mWh", Detail(vm, "design"));

        var rowsBefore = vm.Details.ToList();
        vm.SelectedBattery = vm.Batteries[1];

        Assert.Equal("Battery 2", Detail(vm, "label"));
        Assert.Equal("0387114406", Detail(vm, "serial"));
        Assert.Equal("62,186 mWh", Detail(vm, "design"));
        Assert.Equal("70.9 % (Replace)", Detail(vm, "health")); // 70.98 %, rounded down
        Assert.Equal(vm.Batteries[0].Name, vm.Batteries[1].Name);
        // Rows are reused, not rebuilt, so the table does not flicker.
        Assert.True(rowsBefore.SequenceEqual(vm.Details));

        vm.SelectedBattery = vm.Batteries[0];
        Assert.Equal("0412508731", Detail(vm, "serial"));
    }

    [Fact]
    public async Task Refresh_keeps_the_selected_battery_selected()
    {
        var (vm, _, _) = Create("dual-same-model");
        using var _vm = vm;
        await vm.RefreshAsync();
        vm.SelectedBattery = vm.Batteries[1];
        var card = vm.SelectedBattery;

        await vm.RefreshAsync();
        await vm.RefreshAsync();

        Assert.Same(card, vm.SelectedBattery);
        Assert.Equal("0387114406", Detail(vm, "serial"));
    }

    [Fact]
    public async Task Detaching_the_selected_battery_mid_refresh_moves_the_selection_and_reattach_restores_it()
    {
        var (vm, source, _) = Create("dual-same-model");
        using var _vm = vm;
        await vm.RefreshAsync();
        vm.SelectedBattery = vm.Batteries[1];
        var second = source.Slots[1].DeviceId;

        source.ReadDelay = TimeSpan.FromMilliseconds(400);
        var running = vm.RefreshAsync();
        await Task.Delay(60);
        source.SetAttached(second, false);
        await running;
        source.ReadDelay = TimeSpan.Zero;
        await vm.RefreshAsync();

        var only = Assert.Single(vm.Batteries);
        Assert.Equal("Battery 1", only.Label);
        Assert.Same(only, vm.SelectedBattery);
        Assert.Equal("0412508731", Detail(vm, "serial"));
        Assert.DoesNotContain(vm.Details, d => d.Value.Contains("0387114406"));
        Assert.Contains("Battery 2 was disconnected", vm.StatusMessage);
        Assert.Contains("Showing Battery 1", vm.StatusMessage);

        source.SetAttached(second, true);
        await vm.RefreshAsync();

        Assert.Equal(2, vm.Batteries.Count);
        Assert.Equal("Battery 2", vm.Batteries[1].Label);
        Assert.Equal("Battery 1", vm.SelectedBattery!.Label);
        Assert.Contains("Battery 2 connected", vm.StatusMessage);

        vm.SelectedBattery = vm.Batteries[1];
        Assert.Equal("0387114406", Detail(vm, "serial"));
    }

    [Fact]
    public async Task Detaching_the_only_battery_leaves_a_usable_empty_state()
    {
        var (vm, source, _) = Create("single");
        using var _vm = vm;
        await vm.RefreshAsync();
        Assert.False(vm.IsEmpty);

        source.SetAttached(source.Slots[0].DeviceId, false);
        await vm.RefreshAsync();

        Assert.Empty(vm.Batteries);
        Assert.Null(vm.SelectedBattery);
        Assert.Empty(vm.Details);
        Assert.True(vm.IsEmpty);
        Assert.Contains("No battery is connected", vm.StatusMessage);
    }

    [Fact]
    public async Task No_battery_shows_the_empty_state_and_refresh_still_works()
    {
        var (vm, _, _) = Create("no-battery");
        using var _vm = vm;
        await vm.RefreshAsync();
        await vm.RefreshAsync();

        Assert.True(vm.IsEmpty);
        Assert.False(vm.HasBatteries);
        Assert.False(vm.IsLoading);
        Assert.StartsWith("Last updated", vm.LastUpdatedText);
        Assert.Equal("Unavailable (no battery)", vm.SystemChargeText);
    }

    [Fact]
    public async Task A_battery_that_stops_answering_is_marked_stale_and_keeps_its_last_values()
    {
        var (vm, source, _) = Create("dual-same-model");
        using var _vm = vm;
        await vm.RefreshAsync();
        vm.SelectedBattery = vm.Batteries[1];

        source.SetFailing(source.Slots[1].DeviceId, true);
        await vm.RefreshAsync();

        Assert.True(vm.Batteries[1].IsStale);
        Assert.False(vm.Batteries[0].IsStale);
        Assert.True(vm.IsSelectedStale);
        Assert.StartsWith("Stale: Battery 2", vm.SelectedStaleText);
        Assert.Equal("0387114406", Detail(vm, "serial"));
        Assert.True(vm.Details.Single(d => d.Key == "voltage").IsStale);
        Assert.False(vm.Details.Single(d => d.Key == "serial").IsStale);
    }

    [Fact]
    public async Task Copy_puts_the_value_or_the_labelled_details_on_the_clipboard()
    {
        var (vm, _, clipboard) = Create("dual-same-model");
        using var _vm = vm;
        await vm.RefreshAsync();
        vm.SelectedBattery = vm.Batteries[1];

        vm.SelectedDetail = vm.Details.Single(d => d.Key == "serial");
        vm.CopyValueCommand.Execute(null);
        Assert.Equal("0387114406", clipboard.Text);

        vm.CopyRowCommand.Execute(null);
        Assert.Equal("Serial number: 0387114406", clipboard.Text);

        vm.CopyDetailsCommand.Execute(null);
        Assert.StartsWith("Battery 2 of 2: X910 Pack", clipboard.Text);
        Assert.Contains("Serial number:", clipboard.Text);
        Assert.Contains("Simulated data", clipboard.Text);
    }
}

using BatteryLens.App.ViewModels;
using BatteryLens.Core;

namespace BatteryLens.Tests;

/// <summary>Regression tests for the pre-release code review findings.</summary>
public class ReviewFixTests
{
    /// <summary>A simulated PC whose next reads can be made to fail, and which counts reads.</summary>
    private sealed class FlakySource(SimulatedBatteryDataSource inner) : IBatteryDataSource
    {
        private int _failNext;
        private int _reads;

        public int Reads => Volatile.Read(ref _reads);
        public void FailNextReads(int count) => Volatile.Write(ref _failNext, count);

        public string Description => inner.Description;
        public bool IsSimulated => inner.IsSimulated;

        public Task<BatterySnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _reads);
            return Interlocked.Decrement(ref _failNext) >= 0
                ? Task.FromException<BatterySnapshot>(new InvalidOperationException("The driver did not answer."))
                : inner.ReadAsync(cancellationToken);
        }
    }

    private sealed class FakeClipboard : IClipboardService
    {
        public bool SetText(string text) => true;
    }

    private static FlakySource Flaky(string scenario) => new(new SimulatedBatteryDataSource(scenario) { Drift = false });

    [Fact]
    public async Task A_failed_first_read_does_not_announce_the_batteries_as_newly_connected()
    {
        var source = Flaky("dual-same-model");
        source.FailNextReads(1);
        using var monitor = new BatteryMonitor(source);

        var failed = await monitor.RefreshNowAsync();
        Assert.NotNull(failed.SourceError);
        Assert.True(failed.IsFirst);

        var good = await monitor.RefreshNowAsync();
        Assert.Null(good.SourceError);
        Assert.True(good.IsFirst);   // still the first successful read
        Assert.Equal(2, good.Batteries.Count);

        Assert.False((await monitor.RefreshNowAsync()).IsFirst);
    }

    [Fact]
    public async Task After_a_failed_first_read_the_app_keeps_looking_instead_of_saying_there_is_no_battery()
    {
        var source = Flaky("dual-same-model");
        source.FailNextReads(int.MaxValue);
        using var vm = new MainViewModel(_ => source, a => a(), new FakeClipboard(), "dual-same-model");
        await vm.RefreshAsync();

        Assert.False(vm.IsEmpty);
        Assert.True(vm.IsLoading);

        source.FailNextReads(0);
        await vm.RefreshAsync();
        await vm.RefreshAsync();

        Assert.Equal(2, vm.Batteries.Count);
        Assert.All(vm.Batteries, b => Assert.False(b.JustConnected));
        Assert.DoesNotContain("connected", vm.StatusMessage);
    }

    [Fact]
    public async Task While_paused_charge_notifications_do_not_read_but_an_attach_or_detach_does()
    {
        var source = Flaky("dual-same-model");
        using var vm = new MainViewModel(_ => source, a => a(), new FakeClipboard(), "dual-same-model");
        await vm.RefreshAsync();
        vm.IsPaused = true;
        await Task.Delay(100);
        var before = source.Reads;

        vm.RequestRefresh(batteryAddedOrRemoved: false);
        await Task.Delay(200);
        Assert.Equal(before, source.Reads);

        vm.RequestRefresh(batteryAddedOrRemoved: true);
        await Task.Delay(200);
        Assert.Equal(before + 1, source.Reads);
    }

    [Fact]
    public async Task A_failed_save_keeps_its_message_through_the_next_refresh()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "batterylens-missing-" + Guid.NewGuid().ToString("N"), "report.txt");
        var source = Flaky("single");
        using var vm = new MainViewModel(_ => source, a => a(), new FakeClipboard(), "single",
            askReportPath: () => ((string, ReportFormat)?)(path, ReportFormat.Text));
        await vm.RefreshAsync();

        vm.SaveReportCommand.Execute(null);
        Assert.StartsWith("Could not save the report", vm.StatusMessage);

        await vm.RefreshAsync();
        Assert.StartsWith("Could not save the report", vm.StatusMessage);
    }

    [Fact]
    public async Task Double_refresh_keeps_the_indicator_on_until_both_finish()
    {
        var sim = new SimulatedBatteryDataSource("single") { Drift = false };
        using var vm = new MainViewModel(_ => sim, a => a(), new FakeClipboard(), "single");
        await vm.RefreshAsync();
        sim.ReadDelay = TimeSpan.FromMilliseconds(300);

        var first = vm.RefreshAsync();
        var second = vm.RefreshAsync();
        await first;
        Assert.True(vm.IsRefreshing);
        await second;
        Assert.False(vm.IsRefreshing);
    }
}

using BatteryLens.App.Controls;
using BatteryLens.App.ViewModels;
using BatteryLens.Core;
using Xunit;

namespace BatteryLens.Tests;

/// <summary>Charger events, charge direction and the rate / voltage figures behind the power animations.</summary>
public class PowerMotionTests
{
    private static BatteryState State(PowerFlags power, long? rate, long? mv = 11640, bool stale = false) =>
        new("id", 1, new BatteryReading
        {
            DesignCapacity = 57000, FullChargeCapacity = 51870, RemainingCapacity = 38200,
            Power = power, Rate = rate, VoltageMillivolts = mv,
        }, DateTimeOffset.Now, stale, null);

    [Fact]
    public void Unplugging_and_plugging_in_are_detected_once_each()
    {
        var vm = new BatteryItemViewModel(State(PowerFlags.OnLine | PowerFlags.Charging, 6400));
        Assert.Null(vm.Pulse); // the first reading is not an event

        Assert.Equal(PowerPulseKind.None, vm.Update(State(PowerFlags.OnLine | PowerFlags.Charging, 6300)));
        Assert.Equal(PowerPulseKind.Unplugged, vm.Update(State(PowerFlags.Discharging, -9800)));
        Assert.Equal(PowerPulseKind.Unplugged, vm.Pulse!.Kind);
        Assert.Equal(PowerPulseKind.None, vm.Update(State(PowerFlags.Discharging, -9700)));
        Assert.Equal(PowerPulseKind.PluggedIn, vm.Update(State(PowerFlags.OnLine | PowerFlags.Charging, 6400)));
        Assert.Equal("Charger connected", vm.PowerSource);
    }

    [Fact]
    public void A_stale_reading_never_fires_a_charger_event()
    {
        var vm = new BatteryItemViewModel(State(PowerFlags.OnLine, 0));
        Assert.Equal(PowerPulseKind.None, vm.Update(State(PowerFlags.Discharging, -9800, stale: true)));
        Assert.Null(vm.Pulse);
    }

    [Fact]
    public void Direction_and_figures_follow_the_state()
    {
        var vm = new BatteryItemViewModel(State(PowerFlags.Discharging, -9800));
        Assert.Equal(-1, vm.Flow);
        Assert.Equal("Discharge rate", vm.RateLabel);
        Assert.Equal("\u22129.80", vm.RateNumber);
        Assert.Equal(" W", vm.RateUnit);
        Assert.Equal("11.64", vm.VoltageNumber);
        Assert.Equal("On battery", vm.PowerSource);
        Assert.Contains("11.64 V", vm.CardPowerText);

        vm.Update(State(PowerFlags.OnLine | PowerFlags.Charging, 12500));
        Assert.Equal(1, vm.Flow);
        Assert.Equal("Charge rate", vm.RateLabel);
        Assert.Equal("+12.5", vm.RateNumber);

        vm.Update(State(PowerFlags.OnLine, 0, mv: null));
        Assert.Equal(0, vm.Flow);
        Assert.Equal("0", vm.RateNumber);
        Assert.Equal("—", vm.VoltageNumber);
    }
}

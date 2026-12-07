using System.Windows;
using BatteryLens.App.ViewModels;
using BatteryLens.Core;

namespace BatteryLens.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // An unexpected error in the window must not silently close the app.
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            MessageBox.Show(
                "BatteryLens ran into an unexpected error and will keep running.\n\n" + args.Exception.Message,
                "BatteryLens", MessageBoxButton.OK, MessageBoxImage.Warning);
        };

        string? scenario = null;
        var recording = false;
        double? zoom = null; // --zoom 80 sets the starting size in percent; default fits the screen
        var theme = AppTheme.Dark; // Nord dark is the app's own look; --theme light|system overrides it

        for (var i = 0; i < e.Args.Length; i++)
        {
            var arg = e.Args[i].ToLowerInvariant();
            var next = i + 1 < e.Args.Length ? e.Args[i + 1] : null;

#if SIMULATION
            if (arg == "--record")
            {
                // Demo footage: hide the simulation banner and the Data source picker.
                recording = true;
            }
            else if (arg == "--simulate" && next is not null)
            {
                scenario = next.ToLowerInvariant();
                i++;
                if (SimulatedBatteryDataSource.Scenarios.All(s => s.Key != scenario))
                {
                    MessageBox.Show(
                        $"Unknown simulation scenario \"{next}\".\n\nAvailable scenarios:\n  " +
                        string.Join("\n  ", SimulatedBatteryDataSource.Scenarios.Select(s => $"{s.Key}  ({s.Title})")),
                        "BatteryLens", MessageBoxButton.OK, MessageBoxImage.Warning);
                    scenario = null;
                }
            }
            else
#endif
            if (arg == "--theme" && next is not null)
            {
                theme = next.ToLowerInvariant() switch
                {
                    "light" => AppTheme.Light,
                    "system" => AppTheme.System,
                    _ => AppTheme.Dark,
                };
                i++;
            }
            else if (arg == "--zoom" && next is not null)
            {
                if (double.TryParse(next.TrimEnd('%'), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var percent) && percent > 0)
                    zoom = percent / 100.0;
                i++;
            }
        }

        var window = new MainWindow(scenario, theme, recording, zoom);
        MainWindow = window;
        window.Show();
    }
}

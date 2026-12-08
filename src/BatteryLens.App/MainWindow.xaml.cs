using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BatteryLens.App.ViewModels;
using BatteryLens.Core;

namespace BatteryLens.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly DispatcherTimer _deviceChangeDebounce;
    private IntPtr _notificationHandle;
    private bool _batteryAddedOrRemoved;

    public MainWindow(string? scenario, AppTheme theme, bool recording = false, double? zoom = null)
    {
        InitializeComponent();
        ApplyTheme(theme);

        // Scale the whole interface to the screen: on a 1080p laptop at 125 % or 150 % Windows
        // scaling, the full-size layout would fill (or overflow) the screen.
        _autoZoom = AutoZoomFor(SystemParameters.WorkArea);
        ApplyZoom(zoom ?? _autoZoom, resizeWindow: true, announce: false);
        PreviewMouseWheel += OnZoomWheel;
        PreviewKeyDown += OnZoomKey;

        _viewModel = new MainViewModel(
#if SIMULATION
            key => key is null ? new WindowsBatteryDataSource() : new SimulatedBatteryDataSource(key),
#else
            _ => new WindowsBatteryDataSource(),
#endif
            action => Dispatcher.BeginInvoke(action),
            new WpfClipboardService(),
            scenario,
            theme,
            ApplyTheme,
            AskReportPath);
        DataContext = _viewModel;
        if (recording)
        {
            // Keep the simulation controls in the UI Automation tree (the capture script clicks
            // Detach / Attach) but take them out of the picture.
            SimBanner.MaxHeight = 0;
            SimBanner.Margin = new Thickness(0);
            SimBanner.BorderThickness = new Thickness(0);
            SimBanner.Padding = new Thickness(0);
            _viewModel.ShowDataSource = false;
        }
        _viewModel.RevealFile = path =>
        {
            try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\""); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        };

        // Up front: four identity rows a tech copies into a ticket, and four condition rows. Every
        // other row (device ID, the health and cycle rows the key figures already show, live
        // readings, thresholds, estimates) sits in the Advanced diagnostics drawer. Each list is a
        // filtered, grouped view over the same rows; values change in place.
        LeftTable.ItemsSource = TableView(r => IdentityKeys.Contains(r.Key));
        RightTable.ItemsSource = TableView(r => ConditionKeys.Contains(r.Key));
        AdvancedTable.ItemsSource = TableView(r => !IdentityKeys.Contains(r.Key) && !ConditionKeys.Contains(r.Key));
        _tables = new[] { LeftTable, RightTable, AdvancedTable };
        foreach (var t in _tables) t.SelectionChanged += (sender, _) => OnTableSelection((ListBox)sender);
        foreach (var table in _tables)
        {
            table.InputBindings.Add(new KeyBinding(_viewModel.CopyValueCommand, Key.C, ModifierKeys.Control));
            table.ContextMenu = BuildTableMenu();
        }

        var compare = new CollectionViewSource { Source = _viewModel.ComparisonRows };
        compare.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ComparisonRowViewModel.Group)));
        CompareList.ItemsSource = compare.View;

        // A different battery, or Compare on/off: the panel content fades back in so the change
        // registers. Opacity only, so it stays with animation effects off.
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedBattery)) FadeIn(DetailsBody);
            else if (e.PropertyName == nameof(MainViewModel.IsComparing)) FadeIn(_viewModel.IsComparing ? CompareBody : DetailsBody);
        };

        // Narrow windows: stack the right-hand table under the left one, the key figures in two
        // rows, and the serial under the title.
        Tables.SizeChanged += (_, e) => LayoutTables(e.NewSize.Width);
        HeroGrid.SizeChanged += (_, e) => LayoutHero(e.NewSize.Width);
        PowerStrip.SizeChanged += (_, e) => LayoutPowerStrip(e.NewSize.Width);

        _deviceChangeDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _deviceChangeDebounce.Tick += (_, _) =>
        {
            _deviceChangeDebounce.Stop();
            // While paused, charge-level messages are ignored; an attach or detach is still read.
            _viewModel.RequestRefresh(_batteryAddedOrRemoved);
            _batteryAddedOrRemoved = false;
        };

        SourceInitialized += OnSourceInitialized;

        // Switching Windows high contrast on or off recolours the window at once.
        SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
        ApplyTextScale();
        Closed += OnClosed;
    }

    private static void FadeIn(UIElement element) =>
        element.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = Controls.Motion.Arrive,
        });

    private ICollectionView TableView(Predicate<DetailRowViewModel> include)
    {
        var source = new CollectionViewSource { Source = _viewModel.Details };
        var view = source.View;
        // Rows that only repeat the panel title (Battery, Battery name) stay in copied text only.
        view.Filter = o => o is DetailRowViewModel r && !r.IsHeaderRow && include(r);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DetailRowViewModel.Group)));
        return view;
    }

    private static readonly HashSet<string> IdentityKeys = new() { "manufacturer", "serial", "chemistry", "mfgDate" };
    private static readonly HashSet<string> ConditionKeys = new() { "wear", "advice", "design", "full" };
    private ListBox[] _tables = Array.Empty<ListBox>();

    private void OnTableSelection(ListBox selected)
    {
        if (selected.SelectedItem is not DetailRowViewModel row) return;
        foreach (var other in _tables) if (other != selected) other.SelectedItem = null;
        _viewModel.SelectedDetail = row;
    }

    private ContextMenu BuildTableMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = "Copy value", InputGestureText = "Ctrl+C", Command = _viewModel.CopyValueCommand });
        menu.Items.Add(new MenuItem { Header = "Copy field and value", Command = _viewModel.CopyRowCommand });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Copy all details of this battery", InputGestureText = "Ctrl+Shift+C", Command = _viewModel.CopyDetailsCommand });
        return menu;
    }

    private bool _stacked;

    private void LayoutTables(double width)
    {
        var stack = width < 760;
        if (stack == _stacked) return;
        _stacked = stack;
        Grid.SetColumn(RightTable, stack ? 0 : 2);
        Grid.SetRow(RightTable, stack ? 1 : 0);
        TableGap.Width = new GridLength(stack ? 0 : 40);
        TableRightColumn.Width = stack ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
    }

    /// <summary>Four telemetry readouts in a row; two by two when the panel is narrow. A hairline
    /// separates readouts that sit side by side, never the first in a row.</summary>
    private void LayoutPowerStrip(double width)
    {
        var columns = width < 620 ? 2 : 4;
        if (PowerStrip.Columns == columns && PowerStrip.Tag is not null) return;
        PowerStrip.Columns = columns;
        PowerStrip.Tag = columns;
        for (var i = 0; i < PowerStrip.Children.Count; i++)
        {
            if (PowerStrip.Children[i] is not Border cell) continue;
            var first = i % columns == 0;
            cell.BorderThickness = new Thickness(first ? 0 : 1, 0, 0, 0);
            cell.Padding = new Thickness(first ? 0 : 22, i >= columns ? 14 : 0, 16, 0);
        }
    }

    private bool? _heroStacked;

    private void LayoutHero(double width)
    {
        var stack = width < 640;
        if (stack == _heroStacked) return;
        _heroStacked = stack;

        // Wide: Health | Charge | Cycles in one row. Narrow: Health across the top, then Charge and
        // Cycles side by side beneath it, each column wide enough for "Plugged in, not charging".
        Grid.SetColumnSpan(HeroHealth, stack ? 5 : 1);
        HeroHealth.Margin = new Thickness(0, 0, stack ? 0 : 28, stack ? 22 : 0);
        foreach (var (panel, column, span) in new[] { (HeroCharge, stack ? 0 : 2, stack ? 2 : 1), (HeroCycles, stack ? 2 : 4, stack ? 3 : 1) })
        {
            Grid.SetRow(panel, stack ? 1 : 0);
            Grid.SetColumn(panel, column);
            Grid.SetColumnSpan(panel, span);
        }
        HeroCharge.Margin = new Thickness(0, 0, 28, 0);
        HeroCycles.Margin = new Thickness(stack ? 0 : 28, 0, 0, 0);
        HeroRule1.Visibility = stack ? Visibility.Collapsed : Visibility.Visible;
        HeroRule2.Visibility = stack ? Visibility.Collapsed : Visibility.Visible;
        if (!stack) HeroCharge.Margin = new Thickness(28, 0, 28, 0);

        DockPanel.SetDock(SerialBlock, stack ? Dock.Bottom : Dock.Right);
        SerialBlock.Margin = stack ? new Thickness(0, 12, 0, 0) : new Thickness(16, 0, 0, 0);
        SerialBlock.HorizontalAlignment = stack ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
    }

    private void OnPopupOpened(object? sender, EventArgs e)
    {
        // While open, a click on the toggle must only close the popup, not reopen it.
        if (sender is not Popup { Tag: ToggleButton toggle } popup) return;
        toggle.IsHitTestVisible = false;
        // Keyboard users land inside the popup; Escape brings them back (OnPopupKeyDown).
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            popup.Child?.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));
    }

    private void OnPopupKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || sender is not Popup { Tag: ToggleButton toggle }) return;
        toggle.IsChecked = false;
        toggle.Focus();
        e.Handled = true;
    }

    private void OnPopupClosed(object? sender, EventArgs e)
    {
        if (sender is Popup { Tag: ToggleButton toggle }) toggle.IsHitTestVisible = true;
    }

    private (string Path, ReportFormat Format)? AskReportPath()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save battery report",
            FileName = $"BatteryLens report {DateTime.Now:yyyy-MM-dd HHmm}",
            Filter = "Text report (*.txt)|*.txt|CSV for spreadsheets (*.csv)|*.csv|Web page (*.html)|*.html",
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != true) return null;
        // A typed extension wins over the selected filter: "report.html" with the text filter is HTML.
        var format = System.IO.Path.GetExtension(dialog.FileName).ToLowerInvariant() switch
        {
            ".csv" => ReportFormat.Csv,
            ".html" or ".htm" => ReportFormat.Html,
            ".txt" => ReportFormat.Text,
            _ => dialog.FilterIndex switch { 2 => ReportFormat.Csv, 3 => ReportFormat.Html, _ => ReportFormat.Text },
        };
        return (dialog.FileName, format);
    }

    private ResourceDictionary? _nord;
    private AppTheme _theme;

    private void ApplyTheme(AppTheme theme)
    {
        _theme = theme;
        var light = theme switch
        {
            AppTheme.Light => true,
            AppTheme.Dark => false,
            _ => WindowsUsesLightTheme(),
        };
        // Standard controls (combo boxes, scroll bars, check boxes) come from the Fluent theme;
        // the Nord dictionary on this window overrides its colour keys and adds the app's own.
        Application.Current.ThemeMode = light ? ThemeMode.Light : ThemeMode.Dark;
        var next = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/BatteryLens;component/Themes/{(light ? "NordLight" : "NordDark")}.xaml", UriKind.Absolute),
        };
        if (SystemParameters.HighContrast) ApplyHighContrast(next);
        if (_nord is not null) Resources.MergedDictionaries.Remove(_nord);
        Resources.MergedDictionaries.Add(next);
        _nord = next;
        _lightTitleBar = light;
        ColourTitleBar();
    }

    private bool _lightTitleBar;

    /// <summary>
    /// Windows high contrast: every Nord colour is replaced by the user's high-contrast system
    /// colours, so text, rules, selection and state follow the chosen contrast theme.
    /// </summary>
    private static void ApplyHighContrast(ResourceDictionary d)
    {
        var text = SystemColors.WindowTextBrush;
        var back = SystemColors.WindowBrush;
        var highlight = SystemColors.HighlightBrush;
        var hot = SystemColors.HotTrackBrush;
        var gray = SystemColors.GrayTextBrush;
        foreach (var key in d.Keys.OfType<string>().ToList())
        {
            d[key] = key switch
            {
                // Selected and differing rows keep the window background, so their text stays
                // WindowText on Window. Selection shows as the Highlight bar beside the row, and
                // a differing Compare row by its Highlight "≠" mark.
                "Nord.WindowBackground" or "Nord.Panel" or "Nord.Well" or "Nord.Button" or "Nord.OnAccent" or "Nord.CautionBack"
                    or "Nord.RulerTrack" or "Nord.Selected" or "Nord.DiffBack" or "SolidBackgroundFillColorBaseBrush"
                    or "SolidBackgroundFillColorSecondaryBrush" or "ControlFillColorDefaultBrush"
                    or "ControlFillColorInputActiveBrush" or "FocusStrokeColorInnerBrush" => back,
                "Nord.Accent" or "Nord.RulerNow" or "AccentFillColorDefaultBrush" => highlight,
                "Nord.Hover" or "Nord.ButtonHover" => SystemColors.ControlBrush,
                "Nord.Faint" or "TextFillColorDisabledBrush" => gray,
                // Distinct system colours, so the three health bands and the ruler's parts stay
                // apart: lost capacity is hatched in text colour over the full-charge fill.
                "Nord.RulerFull" or "Nord.RampFair" => hot,
                "Nord.RampGood" => highlight,
                "Nord.RampWorn" => gray,
                _ => text,
            };
        }
    }

    /// <summary>
    /// Paints the title bar in the Nord ground colour, so it does not take the Windows accent
    /// colour. Windows 11 only; older versions ignore the attributes.
    /// </summary>
    private void ColourTitleBar()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        int caption = _lightTitleBar ? 0xF4EFEC : 0x40342E;   // COLORREF is 0x00BBGGRR: #ECEFF4 / #2E3440
        int text = _lightTitleBar ? 0x40342E : 0xF4EFEC;
        int dark = _lightTitleBar ? 0 : 1;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref text, sizeof(int));
    }

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_TEXT_COLOR = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private static bool WindowsUsesLightTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return false;
        }
    }

    // ---- Battery attach / detach notifications from Windows --------------------------------

    // ---- Zoom ----------------------------------------------------------------------------

    private const double DesignWidth = 1240, DesignHeight = 880, DesignMinWidth = 780, DesignMinHeight = 480;
    private const double MinZoom = 0.6, MaxZoom = 1.5, ZoomStep = 0.1;
    private double _autoZoom = 1.0, _zoom = 1.0;

    /// <summary>The largest scale, at most 100 %, at which the full layout fits comfortably
    /// in the working area. Rounded down to 5 % steps.</summary>
    internal static double AutoZoomFor(Rect workArea)
    {
        var fit = Math.Min(workArea.Height / 1000.0, workArea.Width / 1360.0);
        return Math.Clamp(Math.Floor(fit * 20) / 20, 0.7, 1.0);
    }

    private void ApplyZoom(double zoom, bool resizeWindow, bool announce)
    {
        _zoom = Math.Clamp(Math.Round(zoom, 2), MinZoom, MaxZoom);
        var scaled = Math.Abs(_zoom - 1.0) > 0.001;
        Root.LayoutTransform = scaled ? new ScaleTransform(_zoom, _zoom) : Transform.Identity;
        // Pixel-snapped "Display" text blurs under a scale; "Ideal" stays sharp at any size.
        TextOptions.SetTextFormattingMode(Root, scaled ? TextFormattingMode.Ideal : TextFormattingMode.Display);

        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(DesignMinWidth * _zoom, area.Width);
        MinHeight = Math.Min(DesignMinHeight * _zoom, area.Height);
        if (resizeWindow)
        {
            Width = Math.Min(DesignWidth * _zoom, area.Width * 0.94);
            Height = Math.Min(DesignHeight * _zoom, area.Height * 0.94);
        }
        if (announce)
            _viewModel?.ShowStatus($"Zoom {Math.Round(_zoom * 100)} %. Ctrl+0 fits it to the screen again.");
    }

    private void OnZoomKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (e.Key)
        {
            case Key.OemPlus: case Key.Add: ApplyZoom(_zoom + ZoomStep, false, true); e.Handled = true; break;
            case Key.OemMinus: case Key.Subtract: ApplyZoom(_zoom - ZoomStep, false, true); e.Handled = true; break;
            case Key.D0: case Key.NumPad0: ApplyZoom(_autoZoom, false, true); e.Handled = true; break;
        }
    }

    private void OnZoomWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        ApplyZoom(_zoom + (e.Delta > 0 ? ZoomStep : -ZoomStep), false, true);
        e.Handled = true;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        ColourTitleBar();

        var filter = new DEV_BROADCAST_DEVICEINTERFACE
        {
            dbcc_size = Marshal.SizeOf<DEV_BROADCAST_DEVICEINTERFACE>(),
            dbcc_devicetype = DBT_DEVTYP_DEVICEINTERFACE,
            dbcc_classguid = new Guid("72631e54-78a4-11d0-bcf7-00aa00b7b32a"), // battery devices
        };
        _notificationHandle = RegisterDeviceNotificationW(hwnd, ref filter, DEVICE_NOTIFY_WINDOW_HANDLE);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        var presence = msg switch
        {
            WM_DEVICECHANGE => wParam.ToInt64() is DBT_DEVICEARRIVAL or DBT_DEVICEREMOVECOMPLETE or DBT_DEVNODES_CHANGED,
            WM_POWERBROADCAST => wParam.ToInt64() is PBT_APMRESUMEAUTOMATIC or PBT_APMRESUMESUSPEND,
            _ => false,
        };
        var changed = presence || (msg == WM_POWERBROADCAST && wParam.ToInt64() == PBT_APMPOWERSTATUSCHANGE);

        // "Follow Windows": a change of the Windows app mode (light/dark) applies at once.
        if (msg == WM_SETTINGCHANGE && _theme == AppTheme.System && lParam != IntPtr.Zero
            && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet")
            Dispatcher.BeginInvoke(() => ApplyTheme(AppTheme.System));

        if (presence) _batteryAddedOrRemoved = true;
        if (changed)
        {
            // Windows sends several messages for one dock/undock; read once when they settle.
            _deviceChangeDebounce.Stop();
            _deviceChangeDebounce.Start();
        }
        return IntPtr.Zero;
    }

    private void OnSystemParameterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast)) Dispatcher.BeginInvoke(() => ApplyTheme(_theme));
    }

    /// <summary>
    /// Follows Windows Settings, Accessibility, Text size (100 to 225 %), which WPF does not apply
    /// on its own: the whole window content is scaled, so layout stays proportional.
    /// </summary>
    private void ApplyTextScale()
    {
        double factor = 1;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
            if (key?.GetValue("TextScaleFactor") is int percent and > 100 and <= 225) factor = percent / 100.0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { }
        if (factor > 1)
        {
            Root.LayoutTransform = new System.Windows.Media.ScaleTransform(factor, factor);
            // Never require more room than the screen has, or the window cannot be kept on screen.
            MinWidth = Math.Min(MinWidth * factor, SystemParameters.WorkArea.Width);
            MinHeight = Math.Min(MinHeight * factor, SystemParameters.WorkArea.Height);
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
        _deviceChangeDebounce.Stop();
        if (_notificationHandle != IntPtr.Zero)
        {
            UnregisterDeviceNotification(_notificationHandle);
            _notificationHandle = IntPtr.Zero;
        }
        _viewModel.Dispose();
    }

    private const int WM_SETTINGCHANGE = 0x001A;
    private const int WM_POWERBROADCAST = 0x0218;
    private const int WM_DEVICECHANGE = 0x0219;
    private const long DBT_DEVNODES_CHANGED = 0x0007;
    private const long DBT_DEVICEARRIVAL = 0x8000;
    private const long DBT_DEVICEREMOVECOMPLETE = 0x8004;
    private const long PBT_APMRESUMESUSPEND = 0x0007;
    private const long PBT_APMPOWERSTATUSCHANGE = 0x000A;
    private const long PBT_APMRESUMEAUTOMATIC = 0x0012;
    private const int DBT_DEVTYP_DEVICEINTERFACE = 5;
    private const int DEVICE_NOTIFY_WINDOW_HANDLE = 0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEV_BROADCAST_DEVICEINTERFACE
    {
        public int dbcc_size;
        public int dbcc_devicetype;
        public int dbcc_reserved;
        public Guid dbcc_classguid;
        public char dbcc_name;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr RegisterDeviceNotificationW(IntPtr recipient, ref DEV_BROADCAST_DEVICEINTERFACE filter, int flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterDeviceNotification(IntPtr handle);

    private sealed class WpfClipboardService : IClipboardService
    {
        public bool SetText(string text)
        {
            // Another app can hold the clipboard for a moment; try a few times before giving up.
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    Clipboard.SetDataObject(text, true);
                    return true;
                }
                catch (COMException)
                {
                    Thread.Sleep(40);
                }
                catch (Win32Exception)
                {
                    Thread.Sleep(40);
                }
            }
            return false;
        }
    }
}

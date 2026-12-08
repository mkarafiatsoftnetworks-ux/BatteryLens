# BatteryLens

BatteryLens is a small open-source Windows app that shows every internal battery in your PC, one at a time: its identity, health, capacity and live readings in one compact panel.

It is built for laptops with more than one battery. On a Surface Book 3, for example, the battery in the screen and the battery in the keyboard base appear as two separate entries, even though both report the same model name.

![BatteryLens showing two batteries with the same model name](docs/screenshot.png)

*The screenshot and the animations below show demonstration data (two made-up packs of the same model), recorded from a developer build, because the PC they were made on has no battery. The released app has no demonstration mode: it only shows the batteries Windows reports.*

**Switching between two packs of the same model.** The health marker and the capacity fills travel to the other battery's values; the serial number tells the packs apart.

![Selecting Battery 2 and then Battery 1](docs/switch.gif)

**Detaching and re-attaching a battery.** The detached battery's entry disappears, the other battery is selected, and the status bar says what happened. Re-attached, it returns with the same label and a brief outline.

![Battery 2 is detached, then attached again](docs/detach.gif)

**Comparing both batteries.** One column per battery; identity and condition fields that differ are tinted and marked ≠.

![Compare turned on and off](docs/compare.gif)

**Opening Advanced diagnostics.** The everyday readings stay in view; the device ID, exact health and cycle rows, live readings, thresholds and time estimates open in a drawer below them, grouped as before.

![The Advanced diagnostics drawer opened and closed](docs/drawer.gif)

**Unplugging and plugging in the charger.** On unplug, a shadow ebbs from the terminal back to the base, the outline flashes amber and the rate turns into a negative discharge rate. On plug-in, a light rises from the base to the terminal and the outline glows green. Chevrons in the charge fill keep drifting toward the terminal while charging and away from it while discharging. With Windows animations turned off, nothing moves: the chevrons stay still but point the right way, and the outline still changes colour.

![The charger is unplugged, then plugged in again](docs/power.gif)

BatteryLens is an independent project. Its workflow and field list are inspired by NirSoft's BatteryInfoView, and its plain-language health assessment and "time to low-battery warning" estimate by KC Softwares' BATExpert. It shares no code, text or artwork with either.

## Use it

1. Download `BatteryLens-<version>-win-x64.zip` and extract it anywhere, for example to your Desktop or a USB stick.
2. Open the extracted folder and run `BatteryLens.exe`.

Nothing is installed, no administrator rights are needed, and the app writes no files or registry settings. To remove it, delete the folder.

**Supported Windows versions:** Windows 11 and Windows 10 (version 1809 or later), 64-bit (x64). BatteryLens uses its own dark slate colour scheme, based on the open Nord palette, with a matching light version. Standard controls such as drop-down lists come from the Fluent theme built into .NET, recoloured to match. The Nord-coloured title bar needs Windows 11; Windows 10 keeps its normal title bar. ARM64 PCs are not a build target.

## What it shows

Pick a battery in the list on the left. The right-hand panel shows, from the top:

- **The battery's name and serial number**, with a Copy button for the serial.
- **Three large figures:** battery health with its verdict (Good, Fair or Replace) and a scale marked at 75 % and 80 %, the charge now with its state, and the cycle count.
- **A row of live readings:** charge or discharge rate, voltage, power source and temperature, for example "+6.40 W", "7.91 V", "Charger connected" and "33.1 °C". Discharging shows in amber with a minus sign, for example "−9.80 W", and the power figure says "On battery". In a narrow window the row becomes two by two.
- **A capacity ruler:** one scale from zero to the design capacity, with the charge now and the full-charge capacity marked on it and the lost capacity hatched. Beside it, "Lost to wear" gives the lost capacity, for example "2,675 mWh · 11.8 %". Hover over Now, Full charge or Design to highlight the stretch of the bar that figure covers; hovering the bar works the other way round.
- **Two short tables** with the readings people check most:
  - **Identity:** manufacturer, serial number, chemistry and manufacture date.
  - **Condition:** wear, a plain-language assessment (including when to consider a replacement), design capacity and full-charge capacity.
- **Advanced diagnostics**, a drawer that is closed at first. Click its header to open it. It holds the Windows device ID, the exact health and cycle-count rows, the live readings (current charge, remaining capacity, state, voltage, rate and temperature), the estimates (time to empty, time to the low-battery warning, time to full) and the manufacturer's low and critical capacity thresholds.

Every row in the tables and the drawer can be copied the same way. Copied and saved text always contains every row, whether the drawer is open or not.

Each battery card in the list shows the label, model and serial number, charge and health, a Good, Fair or Replace badge, the state, and the rate and voltage, so two packs of the same model can be told apart. State and health are always written out in words, and state has a battery icon, so neither depends on colour.

The top-right corner shows whether the readings are live or paused and when they were last updated. At the foot of the battery list, kept apart from the per-battery figures, is **Windows overall charge, all batteries**. That is the single figure Windows shows in the taskbar. It is not a health reading and it is not any one battery's charge.

### Everyday actions

- **Refresh:** readings refresh automatically (every 5 seconds by default; 2, 5, 10 or 30 seconds can be chosen). Press **F5** or the Refresh button to read now.
- **Copy one value:** select a row and press **Ctrl+C**, use the Copy button on the row, or right-click the row.
- **Copy everything for one battery:** press **Ctrl+Shift+C** or the "Copy details" button. The text starts with the battery label, for example `Battery 2 of 2: X910 Pack`, so two packs can be told apart after pasting.
- **Compare:** with two or more batteries, the Compare button shows every battery side by side, one column each. Identity and condition rows whose values differ are tinted and marked ≠ (live readings change all the time, so they are never marked).
- **Size:** the window scales itself to fit the screen, so a 1080p laptop at 125 % or 150 % Windows scaling gets the whole layout at a comfortable size. Press **Ctrl+minus** or **Ctrl+plus** (or Ctrl+mouse wheel) to make everything smaller or larger, and **Ctrl+0** to fit it to the screen again. `--zoom 80` starts at 80 %.
- **Save report (Ctrl+S):** saves every battery's readings as a text file, a CSV for spreadsheets or a web page, for example to attach to a repair ticket.
- **Pause:** stops automatic refresh so values hold still while you read or type them. Windows' charge-level notifications are ignored while paused, but a battery being attached or removed is still picked up. F5 still reads once.
- **Explanations:** rows marked with an (i) icon explain the field when you hover over the label. The **?** button explains health, the Good / Fair / Replace limits, design capacity, wear and the capacity ruler, and lists the shortcuts.
- **Settings (gear button):** theme (Dark by default, Light, or Follow Windows) and data source.

### Battery labels

Batteries are labelled **Battery 1**, **Battery 2**, … in the order Windows lists their devices. A battery keeps its label while the app is open, so a battery that is detached and attached again gets the same label back. Numbers are never reused while the app runs: if a different pack is fitted in place of one, it gets the next number, and the copied text then reads, for example, `Battery 3 (2 connected)`.

BatteryLens does not call them "Screen" and "Keyboard Base". Windows offers no documented field that says where a battery physically sits, and guessing from the name or capacity would be wrong on some machines. To find out which is which, detach the base and see which entry disappears. The serial number and the Device ID row (under Advanced diagnostics) also identify each pack.

## How battery health is calculated

```
health (%) = full-charge capacity ÷ design capacity × 100
wear (%)   = 100 − health        (never shown below 0)
```

- **Design capacity** is what the battery could hold when it was new.
- **Full-charge capacity** is what it can hold now when fully charged.

Example: a pack designed for 62,186 mWh that now charges to 44,150 mWh has 44,150 ÷ 62,186 × 100 = 70.99…, shown as **70.9 % health** and 29.1 % wear.

Health is **rounded down**, to one decimal in the table and to a whole number in the large figure and on the battery card. That way the figure and its verdict always agree: a pack at 79.98 % shows as 79.9 % and 79 % (Fair), never as "80 % Fair".

Health says how much the battery has aged. It is separate from the **current charge**, which is `remaining capacity ÷ full-charge capacity × 100` and says how full the battery is right now. A worn battery can be 100 % charged.

Health is shown as **Unavailable** when the design capacity is missing or zero, or the full-charge capacity is missing. A full-charge capacity of 0 is a real reading, a dead pack, and gives 0 % health (Replace).

Health and wear are two views of the same thing, and the table spells out which is which: 70.9 % health is shown next to "29.1 % of the original capacity lost".

The **Assessment** row turns the figure into a recommendation. The limits are this project's rule, not a manufacturer standard:

- **Good** (80 % or more): no action needed.
- **Fair** (75 % to under 80 %): runtime is shorter than when new; plan a replacement.
- **Replace** (under 75 %): the battery needs to be replaced.

### Other rules the app follows

- A reading the battery does not report, reports as "unknown", or does not support is shown as **Unavailable**. A real zero is kept: 0 mWh remaining or a rate of 0 mW are valid readings.
- **Cycle count:** Windows defines a reported value of 0 as "this battery has no cycle counter", so 0 is shown as Unavailable with that reason.
- **Units:** capacities are in mWh and rates in mW. Some batteries report relative units instead; those values are labelled "relative units" and "relative units/h".
- **Time to low-battery warning:** while discharging, (remaining capacity − low capacity threshold) ÷ discharge rate. It tells you how long until the level at which the manufacturer suggests warning you, which comes before empty. It is Unavailable when the battery reports no low threshold.
- **Estimates:** "Time to empty" uses the battery's own estimate when it gives one (marked "estimate reported by the battery"); otherwise it is remaining capacity ÷ discharge rate (marked "estimate calculated from the current rate"). "Time to full" is (full-charge − remaining) ÷ charge rate. No estimate is shown when the rate is unknown or zero.
- **Stale readings:** if a battery does not answer a refresh, its last reading stays on screen marked **Stale**, with the time it was read. If a battery is removed, its entry disappears. A battery that answers "not ready" (common for a moment after waking from sleep) is kept, marked Stale, for one refresh; if it still is not ready on the next one, its entry is removed.
- **CSV reports:** a value that starts with `-`, `+`, `=` or `@`, such as a discharge rate of `-9,800 mW`, is written with a leading apostrophe (`'-9,800 mW`), so spreadsheet apps treat it as text instead of a formula.

## Testing two batteries on a Surface Book 3

These steps check the real hardware. They have not been run by the author of this version, because no Surface Book 3 was available; please report results.

**With the keyboard base attached**

1. Attach the screen to the base and start `BatteryLens.exe`.
2. Expect two entries, **Battery 1** and **Battery 2**. They may show the same battery name; the serial numbers, design capacities and Device IDs should differ.
3. Select each entry in turn. The table should change to that battery's values. Check that health equals full-charge ÷ design × 100 for each.
4. Optional cross-check: run `powercfg /batteryreport` in a terminal and compare the design capacity, full-charge capacity, serial number and cycle count of both batteries with the report.
5. Plug in the charger and watch the State and rate rows. The two batteries normally do not charge at the same rate or at the same time.

**Detaching the base**

6. Select the battery you believe is in the base, then press the detach key and lift the screen off.
7. Within a few seconds that entry should disappear, the other battery should become selected, and the status bar should say, for example, "Battery 2 was disconnected. Showing Battery 1." The entry that disappears is the base battery.
8. The app must stay usable: press F5, copy a value, switch the theme.
9. "Windows overall charge (all batteries)" should now equal the remaining battery's charge.

**Attaching the base again**

10. Re-attach the screen. The second entry should come back with the **same label** as before and the status bar should say that it connected. The battery you are looking at should stay selected.
11. Try detaching while a refresh is running (press F5 and detach straight away) and with the screen attached reversed. The app should behave the same.

If a battery shows as **Stale** for a moment during detaching or attaching, that is expected: the device was still listed but did not answer. It should clear or disappear on the next refresh.

## Developer builds: simulated batteries

The released app reads real hardware only. Debug builds (and builds made with `-p:EnableSimulation=true`) add simulated batteries, so the app can be developed and tested on any PC, including a desktop. In those builds a **Data source** box appears in Settings (gear button), and a yellow **Simulated data** banner stays visible whenever the data is not real.

| Scenario | Command-line key | What it shows |
| --- | --- | --- |
| One battery | `single` | A normal single-battery laptop |
| Two batteries, same model | `dual-same-model` | Two packs with one name and different serials and capacities |
| No battery | `no-battery` | The empty state |
| Missing data | `missing-data` | No design capacity, cycle count, temperature, serial or date; zero remaining capacity |
| Relative units | `relative-units` | A battery that does not report mWh |
| Two batteries, one flaky | `flaky` | One battery fails every second read and is marked Stale |

The banner has **Detach / Attach** buttons for each simulated battery, and a **Slow reads (4 s)** box that makes every refresh take four seconds, so a battery can be detached while a refresh is in progress.

In a developer build, a scenario can also be chosen at start-up:

```
BatteryLens.exe --simulate dual-same-model
BatteryLens.exe --simulate missing-data --theme light
```

`--theme` accepts `dark` (the default), `light` or `system` (follow Windows), in every build. `--record`, developer builds only, hides the banner and the Data source box; it was used for the demonstration footage above.

## Build

**Requirements:** Windows 10 or 11 x64 and the .NET 10 SDK. No other tools or libraries are needed.

Install the SDK from https://dotnet.microsoft.com/download/dotnet/10.0, or for the current user only, without administrator rights, in PowerShell:

```powershell
Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile dotnet-install.ps1
./dotnet-install.ps1 -Channel 10.0 -InstallDir "$env:LOCALAPPDATA\Microsoft\dotnet"
```

With that second method, `dotnet` is not on your PATH; use `& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"` in place of `dotnet` below. The publish script finds it on its own.

In PowerShell, from the repository root:

```powershell
dotnet build BatteryLens.sln          # build everything (Debug, with simulation)
dotnet test BatteryLens.sln           # run the automated tests (Debug only: they use simulation)
dotnet run --project src/BatteryLens.App -- --simulate dual-same-model   # run from source
./build/publish.ps1                   # create dist/BatteryLens-1.3.0-win-x64.zip
```

`build/make-icon.ps1` regenerates the app icon; it only needs to be run if the icon design changes.

## How it is put together

**Stack: C#, WPF on .NET 10, published self-contained for win-x64.** The release folder carries its own .NET runtime, so it runs on any Windows 10/11 x64 PC with nothing installed first. WPF's built-in Fluent theme supplies the standard controls, which BatteryLens recolours with its own Nord palette, and its standard controls bring keyboard navigation, screen-reader support and per-monitor display scaling. The cost is size: about 54 MB zipped. No third-party libraries are used in the app.

**Font:** the large figures, battery labels and headings use BatteryLens Figures, a modified copy of Saira Semi Condensed by the Saira Project Authors (Omnibus-Type). The digits were made equal in width so live values do not shift sideways as they change, and the font was renamed, as its licence requires for a changed copy. It is used under the SIL Open Font License 1.1; see `src/BatteryLens.App/Assets/Fonts/OFL-BatteryLensFigures.txt`. Other text uses Segoe UI Variable (or Segoe UI) from Windows.

```
src/BatteryLens.Core/    battery discovery, reading, calculations, text formatting (no UI)
src/BatteryLens.App/     the WPF window and its view-models
tests/BatteryLens.Tests/ automated tests, run against the simulated data source
build/                   publish and icon scripts
```

Battery discovery and data collection are separate from the interface. Both data sources implement one interface, `IBatteryDataSource`:

- `WindowsBatteryDataSource` uses only documented Windows interfaces: it lists battery devices with SetupAPI (`SetupDiGetClassDevs` and friends for the battery device interface class) and reads each one with `IOCTL_BATTERY_QUERY_TAG`, `IOCTL_BATTERY_QUERY_INFORMATION` and `IOCTL_BATTERY_QUERY_STATUS`. The overall charge comes from `GetSystemPowerStatus`. Each device is read on its own, so one failing battery does not stop the others.
- `SimulatedBatteryDataSource` provides the scenarios listed above. It is compiled only into developer builds (see `Directory.Build.props`).

`BatteryMonitor` polls the data source on a background thread, tracks which batteries exist, assigns the labels, and reports additions, removals and failed reads. The window also listens for Windows device and power notifications and refreshes immediately when a battery arrives or leaves.

## Not included

BatteryLens does not have BatteryInfoView's log window, tray icon, command-line export or mAh display, and it is in English only (BATExpert offers several languages).

## License

MIT. See [LICENSE](LICENSE).

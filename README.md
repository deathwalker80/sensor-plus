# Sensor Plus

Windows program that reads temperatures, fans, voltages, loads and disks, and hands them to Rainmeter. Skins made for
SpeedFan keep working: Sensor Plus publishes the same shared memory. By DeathWalkeR.

**Status: 0.1.0, first public version, tried on one PC** (Ryzen 9 9900X, RTX 4090, ROG Crosshair X870E Hero). There it
reads CPU, motherboard, graphics cards and disks, a SpeedFan skin (SysDash) shows its data and the plugin works in Rainmeter.
Voltages have not been compared with another program yet. Fan control is off until you turn it on, and has not been tried on
a real motherboard yet.

Download: [Releases](https://github.com/deathwalker80/sensor-plus/releases), as an installer (`.msi`) or as a zip that runs
without installing. 64-bit Windows 10 or 11, plus the PawnIO driver. The files are not signed, so Windows SmartScreen warns
the first time.

## Use

1. Close SpeedFan (only one program at a time can publish that data).
2. Install the `.msi` and open Sensor Plus from the Start menu, or unzip and run `Sensor-Plus.exe`. It asks for administrator rights: the driver needs them.
3. If Settings says that PawnIO is missing, press "Install PawnIO": the sensors appear by themselves.
4. Settings > Import from SpeedFan: names and offsets; numbers in use move only if you say so.
5. Rainmeter page: "Install the plugin" for new skins. Skins made for SpeedFan need nothing.

## Rainmeter

| | SpeedFan format | Plugin |
|---|---|---|
| Measure | `Plugin=SpeedFanPlugin` | `Plugin=SensorPlus` |
| Sensor chosen by | number (`SpeedFanNumber`) | id or name (`Sensor`) |
| Kinds | temperatures, fans, voltages | everything |
| Limit | 32 per kind | 1024 |

```ini
[MeasureCPU]
Measure=Plugin
Plugin=SensorPlus
Sensor=/amdcpu/0/temperature/2
Value=Current
```

`Value`: `Current`, `Min`, `Max`, `Alarm` (1 or 0), `Name`, `Hardware`, `Unit`. `Hardware` as an option tells apart two
sensors with the same name. When Sensor Plus is closed the plugin gives 0.

## Dashboard

Dashboard page > "Install the dashboard": a planet with CPU, graphics card, memory and disks around it, fans whose blades turn
at the pace of the real ones, network, music and volume. 1920x480 points. The layout of now is saved first, and one button
loads it again. The skins are written for the sensors of your PC; `tools/dashboard` draws the pictures.

## Alarms and history

A sensor above its alarm value for 30 seconds, or a fan below its minimum for 5, opens a small window (and can make a
sound). A pump that turns gets a minimum of 500 RPM by itself. The history keeps a line a minute for 30 days in
`%LOCALAPPDATA%\Sensor-Plus\history`, as plain text, and can be exported as CSV.

## Fans

Every fan belongs to the BIOS until you choose it and its curve. Outputs with "Pump" in their name cannot be chosen. A process
of its own (`Sensor-Plus.exe --fans`) is the only one that writes to the fans:

| What happens | The fans |
|---|---|
| Sensor Plus closes, crashes, is killed or hangs | go back to the BIOS |
| The temperature they follow cannot be read any more | go back to the BIOS |
| That process is killed | 100% until the PC is restarted |
| Both processes are killed together | stay at the last speed until Sensor Plus is opened (then 100%) or the PC is restarted |
| 90 degrees or more | 100% |

Never below 25%. Other programs that drive the fans must be closed.

## Good to know

- Sensors are read with [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 0.9.7-pre785:
  the stable 0.9.6 lacks later fixes for the Nuvoton NCT6701D and for NVMe temperatures. PawnIO is the only driver used.
- A disk is recognised by its model, not by its Windows number, so plugging in another disk does not mix names up.
- RAM modules, USB controllers, network cards and power supplies are not read. RAM modules can be turned on in Settings.
- Once a day it asks GitHub if there is a newer version. Nothing is installed until you press "Update", and the file is
  checked against the SHA-256 GitHub gives for it. The check can be turned off in Settings.
- Settings: `%LOCALAPPDATA%\Sensor-Plus\settings.json`. The hardware report saved from Settings holds serial numbers: do
  not publish it.

## Build

`./build.sh` on Linux or WSL (`dotnet-sdk-10.0`, `gcc-mingw-w64`, `wixl`, `zip`) makes the program, the plugin, the
installer and the zip. `tools/Shots` draws every page at the size of common
screens and looks for cut texts; `tests/plugin` runs the plugin's code on Linux against a block written by the tests.

## License

[MIT](LICENSE): free for everyone to use, change and share, also in commercial work, keeping the copyright line. The
components inside the program keep their own licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and `licenses/`.

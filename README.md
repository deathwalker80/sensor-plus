# Sensor Plus

Windows program that reads temperatures, fans, voltages, loads and disks, and hands them to Rainmeter. Skins made for
SpeedFan keep working: Sensor Plus publishes the same shared memory. By DeathWalkeR.

**Status: 0.1.0, first public version, tried on one PC** (Ryzen 9 9900X, RTX 4090, ROG Crosshair X870E Hero). There it
reads CPU, motherboard, graphics cards and disks, a SpeedFan skin (SysDash) shows its data and the plugin works in Rainmeter.
Voltages have not been compared with another program yet. Read only: it never sets a fan or any other control.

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

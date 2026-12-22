# Sensor Plus

Windows program that reads temperatures, fans, voltages, loads and disks, and hands them to Rainmeter. Skins made for
SpeedFan keep working: Sensor Plus publishes the same shared memory. By DeathWalkeR.

**Status: 0.1.0, first build, never run on a real PC yet.** Read only: it never sets a fan or any other control. There is
no download until it has been tried: for now it has to be built from the sources (see Build).

## Use

1. Close SpeedFan (only one program at a time can publish that data).
2. Run `Sensor-Plus.exe`. It asks for administrator rights: the driver needs them.
3. If Settings says that PawnIO is missing, press "Install PawnIO" and restart Sensor Plus.
4. Settings > Import from SpeedFan: names, offsets and numbers come back as they were.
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
- Settings: `%LOCALAPPDATA%\Sensor-Plus\settings.json`. The hardware report saved from Settings holds serial numbers: do
  not publish it.

## Build

`./build.sh` on Linux or WSL (`dotnet-sdk-10.0`, `gcc-mingw-w64`). `tools/Shots` draws every page at the size of common
screens and looks for cut texts; `tests/plugin` runs the plugin's code on Linux against a block written by the tests.

## License

[MIT](LICENSE): free for everyone to use, change and share, also in commercial work, keeping the copyright line. The
components inside the program keep their own licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and `licenses/`.

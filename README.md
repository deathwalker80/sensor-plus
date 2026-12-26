# Sensor Plus

Windows program that reads temperatures, fans, voltages, loads and disks, and hands them to Rainmeter. Skins made for
SpeedFan keep working: Sensor Plus publishes the same shared memory. By DeathWalkeR.

It also has a dashboard of its own, for the desktop or for a small screen of any size, with an editor, and a web page that shows the
health of the PC to the browsers of the local network.

**Status: 0.1.9. The sensors were tried on one PC** (Ryzen 9 9900X, RTX 4090, ROG Crosshair X870E Hero). There it
reads CPU, motherboard, graphics cards and disks, a SpeedFan skin (SysDash) shows its data and the plugin works in Rainmeter.
Voltages have not been compared with another program yet. Fan control is off until you turn it on, and has not been tried on
a real motherboard yet. The dashboard and the setup of Rainmeter were tried on a test Windows with one screen; the comparison with
AIDA64 only with invented values.

Download: [Releases](https://github.com/deathwalker80/sensor-plus/releases), as an installer (`.msi`) or as a zip that runs
without installing. 64-bit Windows 10 or 11, plus the PawnIO driver. The files are not signed, so Windows SmartScreen warns
the first time.

## Use

1. Close SpeedFan (only one program at a time can publish that data).
2. Install the `.msi` and open Sensor Plus from the Start menu, or unzip and run `Sensor-Plus.exe`. It asks for administrator rights: the driver needs them.
3. If Settings says that PawnIO is missing, press "Install PawnIO": the sensors appear by themselves.
   "Start with Windows" from the zip starts a copy kept in Program Files, where only an administrator can change it.
4. Settings > Import from SpeedFan: names and offsets; numbers in use move only if you say so.
5. Dashboard page: choose the screen and press "Show here". Nothing else has to be installed.
6. Rainmeter is optional. If you want its skins, the Rainmeter page installs it, and manages skins and layouts. Skins made for SpeedFan need nothing.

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

It asks which screen it is for, shows the preview in the shape of that screen, and adapts the drawing to it: wide strips, 16:9, square,
portrait, tall strips, any size from 320x200. A screen that is not connected can be prepared by its size. "Show here" puts the
dashboard on it, drawn by Sensor Plus itself; "Use Rainmeter" does the same with Rainmeter. From then on every change shows there at
once, so a small screen inside the case is set up from the window of the program.

- The panel stays on the desktop, under the other windows, or in front of them; over the wallpaper or a dark background. Clicks go
  through it, except on the volume. It goes away with its screen and comes back with it. It lasts as long as Sensor Plus is open: "Start with
  Windows" in Settings keeps it there.
- The size can be the whole screen or a part of it.
- Pieces: planet, gauge, ring, number, bar, graph, fan, network, music, volume, clock, text, panel. Up to 48.
- Drag to move (they snap to each other; Alt to stay free), the dot in the corner to resize, arrows, Del, Ctrl+D, Ctrl+Z, Ctrl+Y.
- To add: press a piece in the list, or drag it onto the picture. To remove: the cross on the piece, the right button, Del, or the list of all
  the pieces. The same sensor can change look (gauge, ring, number, bar, graph) in one step.
- Other Rainmeter skins open on the same screen are in the list too: taken off and put back from there.
- Each piece has its sensor, its text and its scale. In the Sensors page, "Put on the dashboard" adds the chosen sensor.
- Four templates, six themes and one with a colour of your own. Changing screen, a dashboard changed by hand is resized or rearranged.
- "Move from the desktop too" lets you drag the pieces in Rainmeter: the editor follows.
- File: saves a dashboard as `.splus`, to pass to somebody else. On another PC the sensors are changed with the same ones there.

If Rainmeter is open, the layout you had is saved first, and one button loads it again. Only the skins under the dashboard are closed.

## Accuracy

CPU, graphics card and motherboard are read every second, disks every 20 seconds, RAM modules every 10. A part that is slow to answer is read less often, so that it never takes more than 2% of one core. The Accuracy page puts Sensor Plus and AIDA64
side by side (AIDA64 has to share its values: Preferences > Hardware Monitoring > External Applications, shared memory),
averages the readings of both and shows the differences. "Align" turns a steady one into the offset of the sensor.

## While you play

When a program takes the whole screen, Sensor Plus steps aside: a reading every 10 seconds (2 to 15, as you like), disks every 5 minutes,
RAM modules every 2, lowest priority, dashboard still and music bars off, also in Rainmeter. Programs in a window can be added to a list. All of
it can be turned off in Settings. An alarm brings the usual readings back for a minute, and with the fans driven by Sensor Plus the temperatures
never wait more than 2 seconds.

Sensor Plus does not use the graphics card to draw itself, and with its window closed it draws nothing. Settings shows how much of the processor
and memory it takes, and which part of the PC is slow to answer.

## The health of the PC from the network

Settings > "Show it in a web page of the local network". It is off until you turn it on. Then `http://PC-NAME:8085/` opens from any PC or
phone of the network, in English or Italian as the browser asks: a verdict (all good, needs a look, alarm) with its reasons, processor,
graphics card, RAM, disks, fans, last alarms and the temperatures of 3 hours, 24 hours or 7 days.

- It can only be looked at. Nothing of the PC can be changed from there, and there are no serial numbers.
- It answers only to private networks. The opening in the firewall of Windows is made when you turn it on, for private and domain networks, and
  removed when you turn it off. Do not forward the port on the router.
- A password is optional. The connection is not encrypted: choose one you do not use elsewhere. The user name is ignored.
- It shows the readings already made for the program: a page open asks the sensors for nothing more, and a page hidden asks for nothing at all.

Settings > "All the PCs together" puts more of them in one page, `http://PC-NAME:8085/pcs`: each PC with its verdict, its reasons and its main values, and
its own page a press away. Each needs Sensor Plus with its web page on. Add them by name or address, or let the program look for them in the network (it knocks at
the port of Sensor Plus on the 254 addresses around yours, only when you ask). A PC turned off is grey, not red. The others are asked only while somebody looks at that
page. Their passwords are kept sealed by Windows for your user; whoever opens the page of all sees the summary of all, so give a password to the PC that
shows it if you gave one to the others.

For the page of an intranet: put it in an `iframe`, or read the data from the server of the intranet.

| Address | |
|---|---|
| `/api/health` | `state` (`good`, `warning`, `alarm`, `starting`), `findings` with a `code` each, `cpu`, `gpu`, `memory`, `disks`, `fans`, `alarms`, `uptimeSeconds` |
| `/api/pcs` | this PC and the others of the list: `answer` (`ok`, `lost`, `password`, `stranger`), `health` as above but shorter, `link`, `seen` |
| `/api/sensors` | every sensor that is not hidden: value, lowest, highest |
| `/api/history?hours=3` | 3, 24 or 168: seconds since 1970, average, highest |

What makes it say "needs a look": your alarm values always; besides, for more than a minute, processor from 96 °C, graphics card from 88, disks from 72 (when
you set no value of your own), RAM from 95%; a disk that reports trouble, or nearly full with less than 50 GB left.

The time the PC has been on is counted from when it was last turned on, fast startup of Windows included.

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
  checked against the SHA-256 GitHub gives for it. The list of the SHA-256 is signed with a key that is not on GitHub: a release without
  that signature is not offered. By hand: `ssh-keygen -Y verify -f allowed_signers -I sensor-plus -n sensor-plus-release -s SHA256SUMS.txt.sig < SHA256SUMS.txt`.
  The check can be turned off in Settings.
- Once a minute each disk is compared with how it was: damaged blocks, spare, life left. `history\disks.csv` gets a line only when one of them changes.
- Hardware errors written by Windows (WHEA) are shown in the History page and told in the corner. Windows calls the program when there is one: nothing is
  asked in the meantime.
- Settings can turn the PC off when the pump of the liquid cooling stops and the processor heats up. It is off until you turn it on, counts 60
  seconds with a button to stop it, and then closes every program, saved or not. It has not been tried with a real pump that stops.
- Settings: `%LOCALAPPDATA%\Sensor-Plus\settings.json`. The hardware report saved from Settings holds serial numbers: do
  not publish it.

## Build

`./build.sh` on Linux or WSL (`dotnet-sdk-10.0`, `gcc-mingw-w64`, `wixl`, `msitools`, `zip`) makes the program, the plugin, the
installer and the zip. `tools/Shots` draws every page at the size of common
screens and looks for cut texts; `tests/plugin` runs the plugin's code on Linux against a block written by the tests.

## License

[MIT](LICENSE): free for everyone to use, change and share, also in commercial work, keeping the copyright line. The
components inside the program keep their own licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and `licenses/`.

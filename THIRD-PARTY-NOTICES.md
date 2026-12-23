# Third-party components

Sensor Plus is a new program. It contains no code, text or image of SpeedFan; "SpeedFan" is the name of the program by
Alfredo Milani Comparetti and is used here only to say which skins and which configuration file are supported.

| Component | Version | License | Source |
|---|---|---|---|
| LibreHardwareMonitorLib | 0.9.7-pre785 | MPL-2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor (commit 9e2d677) |
| PawnIO modules (inside LibreHardwareMonitorLib) | | LGPL-2.1 | https://github.com/namazso/PawnIO.Modules |
| DiskInfoToolkit | 2.2.2 | MPL-2.0 | https://github.com/Blacktempel/DiskInfoToolkit |
| RAMSPDToolkit-NDD | 1.6.4 | MPL-2.0 | https://github.com/Blacktempel/RAMSPDToolkit |
| BlackSharp.Core | 1.2.5 | MPL-2.0 | https://github.com/Blacktempel/BlackSharp |
| HidSharp | 2.6.4 | Apache-2.0 | https://software.seekye.com/hidsharp |
| Avalonia | 11.3.24 | MIT | https://github.com/AvaloniaUI/Avalonia |
| SkiaSharp / HarfBuzzSharp | 2.88.9 / 8.3.1.1 | MIT | https://github.com/mono/SkiaSharp |
| MicroCom.Runtime | 0.11.0 | MIT | https://github.com/kekekeks/MicroCom |
| NAudio.Core / NAudio.Wasapi | 2.2.1 | MIT | https://github.com/naudio/NAudio |
| ANGLE | 2.1.25547 | BSD-3-Clause | https://chromium.googlesource.com/angle/angle |
| .NET runtime and libraries | 10.0 | MIT | https://github.com/dotnet/runtime |
| Inter font | | OFL-1.1 | https://github.com/rsms/inter |

The components are used unmodified, as published on nuget.org. The PawnIO driver is not included: it is installed from its
own package (`namazso.PawnIO` on winget).

Sensor Plus itself is under the MIT license (`LICENSE`). The full license texts of the components are in `licenses/`.

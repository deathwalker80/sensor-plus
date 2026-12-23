# On a Windows without Rainmeter: the program asks for the screen, shows the panel by itself, then installs Rainmeter and works with it.
param([string]$Packages, [string]$Shots)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Win {
    [StructLayout(LayoutKind.Sequential)] public struct P { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential)] public struct R { public int L; public int T; public int Right; public int B; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string c, string t);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(P p);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr w, out R r);
}
"@
New-Item -ItemType Directory -Force $Shots | Out-Null
$settings = "$env:LOCALAPPDATA\Sensor-Plus"
$data = "$env:APPDATA\Rainmeter"

function Check($what, $ok) {
    if (-not $ok) { Shot "panel-failed"; throw "FAIL  $what" }
    Write-Host "ok    $what"
}
function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save((Join-Path $Shots "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
}
function Panel { [Win]::FindWindowW([NullString]::Value, "Sensor Plus - Panel") }
function Find($name) {
    $by = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), $name
    $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $by)
}
function Press($name) {
    foreach ($e in (Find $name)) {
        foreach ($kind in [System.Windows.Automation.InvokePattern]::Pattern, [System.Windows.Automation.TogglePattern]::Pattern) {
            $at = $e; $pattern = $null
            while ($at -and -not $at.TryGetCurrentPattern($kind, [ref]$pattern)) { $at = [System.Windows.Automation.TreeWalker]::RawViewWalker.GetParent($at) }
            if ($pattern) {
                if ($pattern -is [System.Windows.Automation.InvokePattern]) { $pattern.Invoke() } else { $pattern.Toggle() }
                Start-Sleep 3
                return
            }
        }
    }
    Shot "panel-lost"
    throw "no button '$name'"
}

Check "no Rainmeter here" (-not (Test-Path "$env:ProgramFiles\Rainmeter"))
Remove-Item $settings -Recurse -Force -ErrorAction SilentlyContinue
Expand-Archive (Get-Item "$Packages\Sensor-Plus-*.zip").FullName panel -Force
$exe = (Get-ChildItem panel -Recurse -Filter Sensor-Plus.exe).FullName
$program = Start-Process $exe -PassThru
Start-Sleep 25
$program.Refresh()
$window = [System.Windows.Automation.AutomationElement]::FromHandle($program.MainWindowHandle)
Press "Dashboard"
Shot "panel-1-question"
Press "Show here"
Start-Sleep 3
Shot "panel-2-live"
$p = Panel
Check "the panel is there" ($p -ne [IntPtr]::Zero -and [Win]::IsWindowVisible($p))
$r = New-Object Win+R
[Win]::GetWindowRect($p, [ref]$r) | Out-Null
Write-Host "      $($r.L),$($r.T) $($r.Right),$($r.B)"
$desk = New-Object -ComObject Shell.Application
$desk.ToggleDesktop()
Start-Sleep 3
Shot "panel-3-show-desktop"
Check "it stays when Windows shows the desktop" ([Win]::IsWindowVisible((Panel)))
$m = New-Object Win+P
$m.X = [int](($r.L + $r.Right) / 2); $m.Y = [int](($r.T + $r.B) / 2)
Check "clicks go through it" ([Win]::WindowFromPoint($m) -ne $p)
$desk.ToggleDesktop()
Start-Sleep 2

# closed and started again near the clock, as at the start of Windows
$t = $program.TotalProcessorTime; $w = [System.Diagnostics.Stopwatch]::StartNew()
Start-Sleep 10
$program.Refresh()
Write-Host ("      processor: {0:N1}% of one core" -f (($program.TotalProcessorTime - $t).TotalSeconds / $w.Elapsed.TotalSeconds * 100))
Stop-Process -Id $program.Id -Force
Start-Sleep 2
$program = Start-Process $exe -ArgumentList "--hidden" -PassThru
Start-Sleep 20
Check "it comes back with the program, without its window" ([Win]::IsWindowVisible((Panel)))
Shot "panel-4-hidden"
# a second start brings the window of the first
Start-Process $exe
Start-Sleep 5
$program.Refresh()
$window = [System.Windows.Automation.AutomationElement]::FromHandle([Win]::FindWindowW([NullString]::Value, "Sensor Plus"))

Press "Rainmeter"
Shot "panel-5-no-rainmeter"
Press "Install Rainmeter"
for ($i = 0; $i -lt 60 -and -not (Test-Path "$data\Plugins\SensorPlus.dll"); $i++) { Start-Sleep 2 }
Start-Sleep 5
Shot "panel-6-installed"
Check "Rainmeter installed and open" (@(Get-Process Rainmeter -ErrorAction SilentlyContinue).Count -eq 1)
Check "with the plugin" (Test-Path "$data\Plugins\SensorPlus.dll")
Check "it starts with Windows, as its installer does" ((Get-ItemProperty "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run").PSObject.Properties["Rainmeter"] -ne $null)
Press "Start Rainmeter with Windows"
Check "and no more, from the page" ((Get-ItemProperty "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run").PSObject.Properties["Rainmeter"] -eq $null)
function Active($config) { $m = [regex]::Match((Get-Content "$data\Rainmeter.ini" -Raw), "\[$([regex]::Escape($config))\][^\[]*?Active=(\d+)"); if ($m.Success) { [int]$m.Groups[1].Value } else { 0 } }
$before = Active "illustro\Clock"
Press "illustro\Clock\Clock.ini"
Start-Sleep 12
Check "a skin turned on or off from the page ($before, $(Active 'illustro\Clock'))" (($before -gt 0) -ne ((Active "illustro\Clock") -gt 0))
Press "Dashboard"
Press "Use Rainmeter"
Start-Sleep 12
Shot "panel-7-rainmeter"
Check "the dashboard moved to Rainmeter" ((Active "SensorPlus\Pieces\01") -gt 0 -and (Panel) -eq [IntPtr]::Zero)
Press "Show on the screen"
Start-Sleep 12
Shot "panel-8-back"
Check "and back to the panel" ((Active "SensorPlus\Pieces\01") -eq 0 -and [Win]::IsWindowVisible((Panel)))
Press "Take off the screen"
Check "taken off" ((Panel) -eq [IntPtr]::Zero)
Press "Rainmeter"
Press "Close Rainmeter"
Check "Rainmeter closed" (@(Get-Process Rainmeter -ErrorAction SilentlyContinue).Count -eq 0)
$crash = "$settings\crash.log"
if (Test-Path $crash) { Get-Content $crash; throw "crash" }
Stop-Process -Id $program.Id -Force

# as it was, for the next trials
Remove-Item HKLM:\SOFTWARE\Rainmeter, HKLM:\SOFTWARE\WOW6432Node\Rainmeter, HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Rainmeter, HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Rainmeter -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $data, "$([Environment]::GetFolderPath('MyDocuments'))\Rainmeter", $settings, "$env:ProgramFiles\Rainmeter" -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "ok    panel and Rainmeter from the program"

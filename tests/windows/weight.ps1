# How much of the processor the program takes, beside the last public version; and what it does while a full-screen program runs.
param([string]$Packages, [string]$Tests, [string]$Shots, [string]$Before = "0.1.8")
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Front { [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string c, string t); [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow(); }
"@
$settings = "$env:LOCALAPPDATA\Sensor-Plus"
$old = "Sensor-Plus-$Before.zip"
Invoke-WebRequest "https://github.com/deathwalker80/sensor-plus/releases/download/v$Before/Sensor-Plus-$Before.zip" -OutFile $old
Expand-Archive $old weight-old -Force
Expand-Archive (Get-Item "$Packages\Sensor-Plus-*.zip").FullName weight-new -Force
$programs = [ordered]@{ "before ($Before)" = "weight-old"; "now" = "weight-new" }

function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save((Join-Path $Shots "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
}
$screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
(New-Object -ComObject Shell.Application).MinimizeAll()
function Fresh($panel) {
    Remove-Item $settings -Recurse -Force -ErrorAction SilentlyContinue
    if ($panel) {
        New-Item -ItemType Directory -Force $settings | Out-Null
        & "$Tests\SensorPlus.Tests.exe" --settings "$settings\settings.json" $screen.Width $screen.Height
    }
}
function Weigh($program, $what) {
    $program.Refresh(); $t = $program.TotalProcessorTime; $w = [System.Diagnostics.Stopwatch]::StartNew()
    Start-Sleep 30
    $program.Refresh()
    $part = ($program.TotalProcessorTime - $t).TotalSeconds / $w.Elapsed.TotalSeconds * 100
    Write-Host ("weight {0}: {1:N2}% of one core, {2:N0} MB" -f $what, $part, ($program.PrivateMemorySize64 / 1MB))
    $part
}
foreach ($panel in $false, $true) {
    foreach ($name in $programs.Keys) {
        Fresh $panel
        $p = Start-Process (Get-ChildItem $programs[$name] -Recurse -Filter Sensor-Plus.exe).FullName -ArgumentList "--hidden" -PassThru
        Start-Sleep 30
        Weigh $p "$name, $(if ($panel) { 'with the panel' } else { 'near the clock' })" | Out-Null
        if ($panel) {
            Shot "weight-$($programs[$name])"
            if ([Front]::FindWindowW([NullString]::Value, "Sensor Plus - Panel") -eq [IntPtr]::Zero) { throw "no panel to weigh" }
        }
        if ($panel -and $name -eq "now") { $program = $p } else { Stop-Process -Id $p.Id -Force; Start-Sleep 2 }
    }
}

& "$Tests\SensorPlus.Tests.exe" --reopen
if ($LASTEXITCODE -ne 0) { throw "the motherboard was not opened again" }

# a second start brings the window of the first
Start-Process (Get-ChildItem weight-new -Recurse -Filter Sensor-Plus.exe).FullName
Start-Sleep 5
$window = [System.Windows.Automation.AutomationElement]::FromHandle([Front]::FindWindowW([NullString]::Value, "Sensor Plus"))
function Press($name) {
    $by = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), $name
    foreach ($e in $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $by)) {
        $pattern = $null
        while ($e -and -not $e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) { $e = [System.Windows.Automation.TreeWalker]::RawViewWalker.GetParent($e) }
        if ($pattern) { $pattern.Invoke(); Start-Sleep 3; return }
    }
    throw "no button '$name'"
}
function Now {
    $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -like "Now:*" } | Select-Object -First 1
}
function Check($what, $ok) { if (-not $ok) { Shot "weight-failed"; throw "FAIL  $what" }; Write-Host "ok    $what" }
Press "Settings"
Start-Sleep 6
Shot "weight-settings"
$text = Now
Check "no game seen with the usual windows ($text)" ($text -like "*no game*")

# a window without frame over the whole screen, as games have
$game = Start-Process powershell -PassThru -ArgumentList '-NoProfile', '-WindowStyle', 'Hidden', '-Command', 'Add-Type -AssemblyName System.Windows.Forms; $f = New-Object System.Windows.Forms.Form; $f.FormBorderStyle = 0; $f.StartPosition = 0; $f.Bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $f.BackColor = [System.Drawing.Color]::Black; $f.TopMost = $true; $f.Add_Shown({ $f.Activate() }); $f.ShowDialog()'
$text = ""
for ($i = 0; $i -lt 30 -and $text -notlike "*every 10*"; $i++) { Start-Sleep 1; $text = Now }
Check "a full-screen program is seen ($text)" ($text -like "Now: powershell.exe, readings every 10 seconds*")
$program.Refresh()
Check "the program steps behind ($($program.PriorityClass))" ($program.PriorityClass -eq "BelowNormal")
Weigh $program "now, while a game runs (window of the program open behind)" | Out-Null
Stop-Process -Id $game.Id -Force
for ($i = 0; $i -lt 20 -and $text -notlike "*no game*"; $i++) { Start-Sleep 1; $text = Now }
$program.Refresh()
Check "and back to the usual readings when it ends ($text)" ($text -like "*no game*" -and $program.PriorityClass -eq "Normal")
# a maximized window is not a game
$note = Start-Process notepad -WindowStyle Maximized -PassThru
Start-Sleep 6
$text = Now
Check "a maximized window is not a game ($text)" ($text -like "*no game*")
Stop-Process -Name notepad -Force -ErrorAction SilentlyContinue
$crash = "$settings\crash.log"
if (Test-Path $crash) { Get-Content $crash; throw "crash" }
Stop-Process -Id $program.Id -Force
Remove-Item $settings -Recurse -Force -ErrorAction SilentlyContinue

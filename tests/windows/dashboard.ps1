# Installs Rainmeter, then the dashboard with invented sensors, and takes pictures of it: at rest, and with the pump stopped.
param([string]$Tests, [string]$Packages, [string]$Shots)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { Write-Host "resolution not changed: $_" }

function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save((Join-Path $Shots "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
}

choco install rainmeter -y --no-progress | Select-Object -Last 5
$exe = "$env:ProgramFiles\Rainmeter\Rainmeter.exe"
if (-not (Test-Path $exe)) { throw "Rainmeter not installed" }
$data = "$env:APPDATA\Rainmeter"
Start-Process $exe
for ($i = 0; $i -lt 30 -and -not (Test-Path "$data\Rainmeter.ini"); $i++) { Start-Sleep 1 }
Start-Sleep 5
Write-Host "Rainmeter $((Get-Process Rainmeter).Path | ForEach-Object { (Get-Item $_).VersionInfo.FileVersion })"
$skins = ((Get-Content "$data\Rainmeter.ini") -match '^SkinPath=')[0].Substring(9).TrimEnd('\')
Write-Host "skins: $skins"
New-Item -ItemType Directory -Force "$data\Plugins" | Out-Null
Copy-Item "$Tests\plugin\x64\SensorPlus.dll" "$data\Plugins\"

$info = New-Object System.Diagnostics.ProcessStartInfo (Resolve-Path "$Tests\SensorPlus.Tests.exe").Path
$info.Arguments = "--dashboard `"$data`" `"$($skins.TrimEnd('\'))`""
$info.UseShellExecute = $false
$info.RedirectStandardInput = $true
$info.RedirectStandardOutput = $true
$p = [System.Diagnostics.Process]::Start($info)
function Say($word) {
    $p.StandardInput.WriteLine($word)
    $answer = $p.StandardOutput.ReadLine()
    Write-Host "${word}: $answer"
    $answer
}
$saved = $p.StandardOutput.ReadLine()
Write-Host $saved
if ($saved -notlike "saved: Before Sensor Plus*") { throw "layout not saved" }
# runner programs on the screen would hide the skins, which stay on the desktop
(New-Object -ComObject Shell.Application).MinimizeAll()
# PowerShell puts an encoding mark before the first word: it goes with a word that means nothing
Say "ready" | Out-Null
if ((Say "open") -ne "True") { throw "Rainmeter does not answer" }
Start-Sleep 12
Shot "dashboard"
function Weigh($what) {
    $r = Get-Process Rainmeter; $t = $r.TotalProcessorTime; $w = [System.Diagnostics.Stopwatch]::StartNew()
    Start-Sleep 20
    $r.Refresh()
    Write-Host ("weight Rainmeter, {0}: {1:N1}% of one core" -f $what, (($r.TotalProcessorTime - $t).TotalSeconds / $w.Elapsed.TotalSeconds * 100))
}
Weigh "dashboard"
if ((Say "calm") -ne "True") { throw "calm not taken" }
Start-Sleep 2
Weigh "while a game runs"
Shot "dashboard-calm"
if ((Say "awake") -ne "True") { throw "awake not taken" }
Start-Sleep 3
# every step is done by the program on the Rainmeter that is open, and must be found in its settings
foreach ($step in "alarm", "move", "theme", "gauges", "minimal") {
    $w = [System.Diagnostics.Stopwatch]::StartNew()
    $a = (Say $step).Split(' ')
    Write-Host "  $($w.ElapsedMilliseconds) ms"
    if ($a[0] -ne "done") { throw "$step failed" }
    Start-Sleep 4
    Shot "dashboard-$step"
    # Rainmeter 5 writes the places it is told up to ten seconds later
    Start-Sleep 9
    $now = Get-Content "$data\Rainmeter.ini" -Raw
    $slot = '{0:00}' -f [int]$a[1]
    if ($now -notmatch "\[SensorPlus\\Pieces\\$slot\]([^\[]*)") { throw "piece $slot not found" }
    $piece = $Matches[1]
    if ($piece -notmatch "WindowX=$($a[2])\s" -or $piece -notmatch "WindowY=$($a[3])\s" -or $piece -notmatch "Active=1") { Write-Host $now; throw "piece $slot is not where the editor put it" }
    $open = [regex]::Matches($now, '\[SensorPlus\\Pieces\\\d\d\]\s+Active=1').Count
    if ($open -ne [int]$a[4]) { throw "$open pieces open instead of $($a[4])" }
}
$layout = Get-Content "$data\Layouts\Sensor Plus\Rainmeter.ini" -Raw
if ([regex]::Matches($layout, '\[SensorPlus\\Pieces\\\d\d\]\s+Active=1').Count -ne [int]$a[4]) { throw "the layout did not follow" }
$p.StandardInput.WriteLine("")
$p.WaitForExit(15000) | Out-Null
Start-Process $exe -ArgumentList ('!LoadLayout "' + $saved.Substring(7) + '"')
Start-Sleep 5
if ((Get-Content "$data\Rainmeter.ini" -Raw) -match '\[SensorPlus\\Pieces\\\d\d\]\s+Active=1') { throw "layout of before not loaded" }
Get-Content "$data\Rainmeter.log" -ErrorAction SilentlyContinue | Select-Object -Last 40
Write-Host "ok    dashboard loaded, changed live, and the layout of before loaded again"

# the program itself, with its buttons pressed as a person does
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Expand-Archive (Get-Item "$Packages\Sensor-Plus-*.zip").FullName editor -Force
$program = Start-Process (Get-ChildItem editor -Recurse -Filter Sensor-Plus.exe).FullName -PassThru
Start-Sleep 25
$program.Refresh()
$window = [System.Windows.Automation.AutomationElement]::FromHandle($program.MainWindowHandle)
function Press($name) {
    $by = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), $name
    foreach ($e in $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $by)) {
        $pattern = $null
        while ($e -and -not $e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) {
            $e = [System.Windows.Automation.TreeWalker]::RawViewWalker.GetParent($e)
        }
        if ($pattern) { $pattern.Invoke(); Start-Sleep 3; return }
    }
    Shot "editor-lost"
    throw "no button '$name'"
}
Press "Dashboard"
Shot "editor"
Press "Use Rainmeter"
Start-Sleep 5
Press "+ Clock"
Start-Sleep 12
Shot "editor-live"
$program.Refresh()
if ($program.HasExited) { throw "the program closed" }
$now = Get-Content "$data\Rainmeter.ini" -Raw
$open = [regex]::Matches($now, '\[SensorPlus\\Pieces\\\d\d\]\s+Active=1').Count
$board = (Get-Content "$env:LOCALAPPDATA\Sensor-Plus\settings.json" -Raw | ConvertFrom-Json).Board
Write-Host "editor: $($board.Pieces.Count) pieces, $open open in Rainmeter"
if ($open -lt 2 -or $open -ne $board.Pieces.Count) { throw "the editor and Rainmeter do not agree" }
Stop-Process -Id $program.Id -Force
(New-Object -ComObject Shell.Application).MinimizeAll()
Start-Sleep 2
Shot "editor-desktop"
Write-Host "ok    the editor puts the dashboard on Rainmeter and adds a piece to it"

# the dashboard of before the editor is on the screen: the program goes straight to its pieces, and removing one is enough to make it theirs
Remove-Item "$env:LOCALAPPDATA\Sensor-Plus\settings.json" -Force
foreach ($old in "Planet", "Network", "Clock beside") {
    $folder = if ($old -eq "Clock beside") { "$skins\Others\Clock" } else { "$skins\SensorPlus\$old" }
    New-Item -ItemType Directory -Force $folder | Out-Null
    "[Rainmeter]`r`nUpdate=1000`r`n[T]`r`nMeter=String`r`nText=$old`r`nFontColor=255,255,255`r`n" | Set-Content "$folder\$($old.Split(' ')[0]).ini" -Encoding ascii
}
New-Item -ItemType Directory -Force "$data\Layouts\Old" | Out-Null
$ini = (Get-Content "$data\Rainmeter.ini" -Raw) -replace '(\[SensorPlus\\Pieces\\\d\d\]\s+Active=)1', '${1}0'
$ini += "`r`n[SensorPlus\Planet]`r`nActive=1`r`nWindowX=657`r`nWindowY=600`r`n[SensorPlus\Network]`r`nActive=1`r`nWindowX=1650`r`nWindowY=822`r`n[Others\Clock]`r`nActive=1`r`nWindowX=40`r`nWindowY=40`r`n"
$ini | Set-Content "$data\Layouts\Old\Rainmeter.ini" -Encoding unicode
Start-Process $exe -ArgumentList '!RefreshApp'
Start-Sleep 5
Start-Process $exe -ArgumentList '!LoadLayout "Old"'
Start-Sleep 12
$program = Start-Process (Get-ChildItem editor -Recurse -Filter Sensor-Plus.exe).FullName -PassThru
Start-Sleep 25
$program.Refresh()
$window = [System.Windows.Automation.AutomationElement]::FromHandle($program.MainWindowHandle)
Press "Dashboard"
Start-Sleep 3
Shot "old-1"
Press "Remove Network"
Start-Sleep 12
Shot "old-2"
Press "Remove Volume"
Press "Remove Others\Clock"
Start-Sleep 12
Shot "old-3"
$now = Get-Content "$data\Rainmeter.ini" -Raw
$open = [regex]::Matches($now, '\[SensorPlus\\Pieces\\\d\d\]\s+Active=1').Count
$board = (Get-Content "$env:LOCALAPPDATA\Sensor-Plus\settings.json" -Raw | ConvertFrom-Json).Board
$names = @($board.Pieces.Kind | ForEach-Object { ("Planet", "Gauge", "Ring", "Fan", "Value", "Bar", "Graph", "Network", "Music", "Volume", "Clock", "Text", "Panel")[[int]$_] })
Write-Host "old dashboard: $($board.Pieces.Count) pieces ($names), $open open in Rainmeter"
if ($now -match '\[SensorPlus\\(Planet|Network)\]\s+Active=1') { throw "the old skins are still open" }
if ($open -lt 2 -or $open -ne $board.Pieces.Count) { throw "the pieces did not take the place of the old dashboard" }
if ($names -contains "Network" -or $names -contains "Volume") { throw "the removed pieces are still there" }
if ($now -match '\[Others\\Clock\]\s+Active=1') { throw "the skin of others was not closed" }
Press "Put back Others\Clock"
Start-Sleep 12
if ((Get-Content "$data\Rainmeter.ini" -Raw) -notmatch '\[Others\\Clock\]\s+Active=1') { throw "the skin of others was not put back" }
$crash = "$env:LOCALAPPDATA\Sensor-Plus\crash.log"
if (Test-Path $crash) { Get-Content $crash; throw "crash" }
Stop-Process -Id $program.Id -Force
Write-Host "ok    the dashboard already on the screen is changed piece by piece, and the skins beside it too"
Stop-Process -Name Rainmeter -Force

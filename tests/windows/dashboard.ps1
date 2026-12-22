# Installs Rainmeter, then the dashboard with invented sensors, and takes pictures of it: at rest, and with the pump stopped.
param([string]$Tests, [string]$Shots)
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
Get-Process Rainmeter | Out-Null
$skins = ((Get-Content "$data\Rainmeter.ini") -match '^SkinPath=')[0].Substring(9)
Write-Host "skins: $skins"
New-Item -ItemType Directory -Force "$data\Plugins" | Out-Null
Copy-Item "$Tests\plugin\x64\SensorPlus.dll" "$data\Plugins\"
Start-Process $exe -ArgumentList '!SetVariable x 1'

$info = New-Object System.Diagnostics.ProcessStartInfo (Resolve-Path "$Tests\SensorPlus.Tests.exe").Path
$info.Arguments = "--dashboard `"$data`" `"$($skins.TrimEnd('\'))`" `"$((Resolve-Path src\dashboard).Path)`""
$info.UseShellExecute = $false
$info.RedirectStandardInput = $true
$info.RedirectStandardOutput = $true
$p = [System.Diagnostics.Process]::Start($info)
$saved = $p.StandardOutput.ReadLine()
Write-Host $saved
Get-Content "$data\Rainmeter.ini"
if ($saved -notlike "saved: Before Sensor Plus*") { throw "layout not saved" }
# runner programs on the screen would hide the skins, which stay on the desktop
(New-Object -ComObject Shell.Application).MinimizeAll()
Start-Process $exe -ArgumentList '!LoadLayout "Sensor Plus"'
Start-Sleep 12
Shot "dashboard"
$p.StandardInput.WriteLine("")
Start-Sleep 8
Shot "dashboard-alarm"
$now = Get-Content "$data\Rainmeter.ini" -Raw
$p.StandardInput.WriteLine("")
$p.WaitForExit(15000) | Out-Null
if ($now -notmatch '\[SensorPlus\\Planet\]\s+Active=1') { throw "layout not loaded" }
Start-Process $exe -ArgumentList ('!LoadLayout "' + $saved.Substring(7) + '"')
Start-Sleep 5
if ((Get-Content "$data\Rainmeter.ini" -Raw) -match '\[SensorPlus\\Planet\]\s+Active=1') { throw "layout of before not loaded" }
Write-Host "ok    dashboard loaded, and the layout of before loaded again"
Stop-Process -Name Rainmeter -Force

# Starts the program and the installer on a real Windows. Any step that fails stops the script with an error.
param([string]$Packages, [string]$Shots)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
New-Item -ItemType Directory -Force $Shots | Out-Null
$settings = Join-Path $env:LOCALAPPDATA "Sensor-Plus\settings.json"

function Check($what, $ok) {
    if (-not $ok) { throw "FAIL  $what" }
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

function Try-Program($exe, $name) {
    Remove-Item $settings -ErrorAction SilentlyContinue
    $p = Start-Process $exe -PassThru
    for ($i = 0; $i -lt 60; $i++) {
        Start-Sleep -Seconds 1
        $p.Refresh()
        if ($p.HasExited) { break }
        if ($p.MainWindowTitle -and (Test-Path $settings)) { break }
    }
    Start-Sleep -Seconds 8
    Shot $name
    $crash = Join-Path $env:LOCALAPPDATA "Sensor-Plus\crash.log"
    if (Test-Path $crash) { Get-Content $crash }
    Check "$name stays open" (-not $p.HasExited)
    Check "$name shows its window" ($p.MainWindowTitle -eq "Sensor Plus")
    Check "$name has read sensors" ((Get-Content $settings -Raw | ConvertFrom-Json).Sensors.PSObject.Properties.Count -gt 0)
    Stop-Process $p -Force
    $p.WaitForExit()
}

function Msi($options, $what) {
    $log = Join-Path $Shots ("msi-" + $what + ".log")
    $p = Start-Process msiexec.exe -ArgumentList ($options + " /qn /norestart /l*v `"$log`"") -Wait -PassThru
    if ($p.ExitCode -ne 0) { Get-Content $log -Tail 60 }
    Check "MSI: $what" ($p.ExitCode -eq 0)
}

$zip = (Get-ChildItem $Packages -Filter *.zip).FullName
$msi = (Get-ChildItem $Packages -Filter *.msi).FullName
Expand-Archive $zip unzipped
Try-Program (Get-ChildItem unzipped -Recurse -Filter Sensor-Plus.exe).FullName "zip"

$folder = Join-Path $env:ProgramFiles "Sensor Plus"
$link = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\Sensor Plus.lnk"
function Installed { Get-ItemProperty HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\* | Where-Object { $_.PSObject.Properties["DisplayName"] -and $_.DisplayName -eq "Sensor Plus" } }

# the wizard as a person sees it
$w = Start-Process msiexec.exe -ArgumentList "/i `"$msi`"" -PassThru
Start-Sleep -Seconds 12
Shot "msi-wizard"
Stop-Process $w -Force
Start-Sleep -Seconds 3

# from the first public version to this one
$old = Join-Path $env:TEMP "Sensor-Plus-0.1.0.msi"
curl.exe -sSfL --retry 5 --retry-all-errors -o $old "https://github.com/deathwalker80/sensor-plus/releases/download/v0.1.0/Sensor-Plus-0.1.0.msi"
if ($LASTEXITCODE -ne 0) { throw "0.1.0 not downloaded" }
Msi "/i `"$old`"" "install-old"
Check "0.1.0 installed" ((Installed).DisplayVersion -eq "0.1.0")
Msi "/i `"$msi`"" "install"
$version = [regex]::Match((Split-Path $msi -Leaf), '\d+\.\d+\.\d+').Value
Check "updated to $version, listed once" (@(Installed).Count -eq 1 -and (Installed).DisplayVersion -eq $version)
Check "the program says $version" ((Get-Item "$folder\Sensor-Plus.exe").VersionInfo.ProductVersion -eq $version)
Check "program and shortcut in place" ((Test-Path "$folder\Sensor-Plus.exe") -and (Test-Path $link) -and (Test-Path "$folder\licenses"))
Try-Program "$folder\Sensor-Plus.exe" "installed"
Msi "/i `"$msi`"" "install-again"
Check "the program is still in place" (Test-Path "$folder\Sensor-Plus.exe")
Check "listed once" (@(Installed).Count -eq 1)
schtasks.exe /create /tn "Sensor Plus" /sc once /st 23:59 /tr "notepad.exe" /f | Out-Null
netsh.exe advfirewall firewall add rule "name=Sensor Plus web page" dir=in action=allow protocol=TCP localport=8085 profile=private | Out-Null
Msi "/x `"$msi`"" "remove"
Check "opening in the firewall removed" (@(Get-NetFirewallRule -DisplayName "Sensor Plus web page" -ErrorAction SilentlyContinue).Count -eq 0)
Check "nothing left" (-not (Test-Path $folder) -and -not (Test-Path $link) -and @(Installed).Count -eq 0)
$ErrorActionPreference = "Continue"
schtasks.exe /query /tn "Sensor Plus" 2>$null | Out-Null
$gone = $LASTEXITCODE -ne 0
$ErrorActionPreference = "Stop"
Check "start with Windows removed" $gone
$global:LASTEXITCODE = 0

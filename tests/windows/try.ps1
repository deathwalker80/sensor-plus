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
    # a program with administrator rights must not load anything from a folder that everybody can write
    $strange = @($p.Modules | Where-Object { $_.FileName -like "$env:USERPROFILE\*" -and $_.FileName -ne $exe })
    $strange | ForEach-Object { Write-Host "      $($_.FileName)" }
    Check "$name loads no library from the folders of the user" ($strange.Count -eq 0)
    $skia = @($p.Modules | Where-Object ModuleName -eq "libSkiaSharp.dll")
    Check "$name draws with the library in $($skia[0].FileName)" ($skia.Count -eq 1 -and $skia[0].FileName -like "$env:ProgramFiles\*")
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
Remove-Item "$env:TEMP\.net\Sensor-Plus" -Recurse -Force -ErrorAction SilentlyContinue
$own = Join-Path $env:USERPROFILE "Downloads\sp"
Expand-Archive $zip $own
$loose = (Get-ChildItem $own -Recurse -Filter Sensor-Plus.exe).FullName

# "Start with Windows" as the versions before wrote it: with full rights, a program in a folder of the user
$action = New-ScheduledTaskAction -Execute $loose -Argument "--hidden"
$who = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Highest
Register-ScheduledTask -TaskName "Sensor Plus" -Action $action -Principal $who | Out-Null
Try-Program $loose "zip"
Check "nothing unpacked in the Temp of the user" (-not (Test-Path "$env:TEMP\.net\Sensor-Plus"))
$kept = "$env:ProgramFiles\Sensor Plus Portable\Sensor-Plus.exe"
$task = Get-ScheduledTask -TaskName "Sensor Plus"
Check "start with Windows goes to the copy in Program Files" ($task.Actions[0].Execute -eq $kept -and $task.Principal.RunLevel -eq "Highest" -and $task.Actions[0].Arguments -eq "--hidden")
Check "the copy is the same program" ((Get-FileHash $kept).Hash -eq (Get-FileHash $loose).Hash)
$weak = @((Get-Acl $kept).Access | Where-Object { $_.IdentityReference -match "Users|Everyone|Authenticated" -and $_.FileSystemRights -match "Write|Modify|FullControl" })
Check "only administrators can change it" ($weak.Count -eq 0)
Start-ScheduledTask -TaskName "Sensor Plus"
Start-Sleep -Seconds 15
$started = Get-Process Sensor-Plus -ErrorAction SilentlyContinue | Where-Object Path -eq $kept
Check "Windows starts it" (@($started).Count -ge 1)
$started | Stop-Process -Force
Unregister-ScheduledTask -TaskName "Sensor Plus" -Confirm:$false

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
Check "the program is still in place, with its libraries" ((Test-Path "$folder\Sensor-Plus.exe") -and @(Get-ChildItem $folder -Filter *.dll).Count -eq 5)
Try-Program "$folder\Sensor-Plus.exe" "installed-again"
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

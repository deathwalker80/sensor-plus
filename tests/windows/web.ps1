# The health of the PC from the network: turned on in the settings as a person does, looked at, weighed, turned off.
param([string]$Packages, [string]$Shots)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
New-Item -ItemType Directory -Force $Shots | Out-Null
$settings = "$env:LOCALAPPDATA\Sensor-Plus"

function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save((Join-Path $Shots "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
}
function Check($what, $ok) {
    if (-not $ok) { Shot "web-failed"; throw "FAIL  $what" }
    Write-Host "ok    $what"
}
function Press($name) {
    $by = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), $name
    foreach ($e in $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $by)) {
        foreach ($kind in [System.Windows.Automation.InvokePattern]::Pattern, [System.Windows.Automation.TogglePattern]::Pattern) {
            $at = $e; $pattern = $null
            while ($at -and -not $at.TryGetCurrentPattern($kind, [ref]$pattern)) { $at = [System.Windows.Automation.TreeWalker]::RawViewWalker.GetParent($at) }
            if ($pattern) {
                if ($pattern -is [System.Windows.Automation.InvokePattern]) { $pattern.Invoke() } else { $pattern.Toggle() }
                Start-Sleep 5
                return
            }
        }
    }
    Shot "web-lost"
    throw "no button '$name'"
}
# the number of the answer, 0 for nobody
function Ask($address, $extra = @()) {
    $code = curl.exe -s -o "$env:TEMP\answer.txt" -w "%{http_code}" --noproxy "*" --max-time 8 @extra $address
    $global:LASTEXITCODE = 0
    [int]$code
}
function Answer { Get-Content "$env:TEMP\answer.txt" -Raw -Encoding UTF8 }
function Rule { @(Get-NetFirewallRule -DisplayName "Sensor Plus web page" -ErrorAction SilentlyContinue) }
function Weigh($seconds, $what) {
    $program.Refresh(); $t = $program.TotalProcessorTime; $w = [System.Diagnostics.Stopwatch]::StartNew()
    & $what $seconds
    $program.Refresh()
    ($program.TotalProcessorTime - $t).TotalSeconds / $w.Elapsed.TotalSeconds * 100
}

Remove-Item $settings -Recurse -Force -ErrorAction SilentlyContinue
Expand-Archive (Get-Item "$Packages\Sensor-Plus-*.zip").FullName web -Force
$exe = (Get-ChildItem web -Recurse -Filter Sensor-Plus.exe).FullName
$program = Start-Process $exe -PassThru
Start-Sleep 20
$program.Refresh()
$window = [System.Windows.Automation.AutomationElement]::FromHandle($program.MainWindowHandle)
$own = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -match '^(10|192\.168|172\.(1[6-9]|2\d|3[01]))\.' } | Select-Object -First 1).IPAddress
Check "off until it is asked for" ((Ask "http://localhost:8085/") -eq 0 -and @(Rule).Count -eq 0)

Press "Settings"
Press "Show it in a web page of the local network"
Shot "web-1-settings"
Check "the page answers" ((Ask "http://localhost:8085/") -eq 200 -and (Answer) -match "Sensor Plus")
Check "at the address of the network and by name ($own)" ((Ask "http://${own}:8085/api/health") -eq 200 -and (Ask "http://$($env:COMPUTERNAME):8085/api/health") -eq 200)
$h = Answer | ConvertFrom-Json
Write-Host "      $($h.pc), $($h.windows): $($h.state), RAM $($h.memory.percent)%, disks $(@($h.disks).Count), findings $(@($h.findings | ForEach-Object code) -join ' ')"
Check "it tells about this PC" ($h.pc -eq $env:COMPUTERNAME -and $h.memory.percent -gt 1 -and $h.memory.percent -lt 100 -and $h.windows -match "^Windows 1" -and $h.state -ne "starting")
# a virtual disk can have none, or one of a few digits that any text holds by chance: only true ones are looked for
$answer = Answer
$serials = @(Get-CimInstance Win32_DiskDrive | ForEach-Object { "$($_.SerialNumber)".Trim() })
Write-Host "      serial numbers of the disks, how long: $(@($serials | ForEach-Object Length) -join ' ')"
$told = @($serials | Where-Object { $_.Length -ge 6 -and $answer.Contains($_) })
Check "no serial numbers of the disks" ($told.Count -eq 0 -and $answer -notmatch '"serial')
Check "a name of the internet is refused" ((Ask "http://localhost:8085/api/health" @("-H", "Host: evil.example")) -ge 400)
Check "nothing can be sent" ((Ask "http://localhost:8085/api/health" @("-X", "POST", "-d", "x")) -eq 405)
Check "the page of all the PCs, with this one" ((Ask "http://localhost:8085/pcs") -eq 200 -and (Ask "http://localhost:8085/api/pcs") -eq 200 -and @((Answer | ConvertFrom-Json).pcs)[0].name -eq $env:COMPUTERNAME)
$boot = (New-TimeSpan (Get-CimInstance Win32_OperatingSystem).LastBootUpTime (Get-Date)).TotalSeconds
Write-Host "      on for $($h.uptimeSeconds) s, Windows says $([int]$boot) s"
Check "on for as long as Windows says, after a start from cold" ([math]::Abs($h.uptimeSeconds - $boot) -lt 180)
Press "Search the network"
Start-Sleep 15
Shot "web-3-search"
Check "searching the network leaves the program well" (-not $program.HasExited -and (Ask "http://localhost:8085/api/health") -eq 200)
$rule = @(Rule)
$filter = $rule[0] | Get-NetFirewallAddressFilter
Write-Host "      firewall: $($rule[0].Profile), $(($rule[0] | Get-NetFirewallPortFilter).LocalPort), $($filter.RemoteAddress -join ' ')"
Check "one opening, for private networks only" ($rule.Count -eq 1 -and "$($rule[0].Profile)" -match "Domain" -and "$($rule[0].Profile)" -match "Private" -and "$($rule[0].Profile)" -notmatch "Public|Any" -and ($rule[0] | Get-NetFirewallPortFilter).LocalPort -eq "8085" -and @($filter.RemoteAddress) -notcontains "Any")

$edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
if (Test-Path $edge) {
    Start-Process $edge -ArgumentList "--headless=new --disable-gpu --no-first-run --user-data-dir=$env:TEMP\edge-web --window-size=1366,1100 --virtual-time-budget=6000 --screenshot=`"$((Resolve-Path $Shots).Path)\web-2-page.png`" http://localhost:8085/" -Wait
}

# near the clock, with nobody looking and with a page open that asks every three seconds
Stop-Process -Id $program.Id -Force
Start-Sleep 2
$program = Start-Process $exe -ArgumentList "--hidden" -PassThru
Start-Sleep 45
$alone = Weigh 40 { param($s) Start-Sleep $s }
$seen = Weigh 40 { param($s) for ($i = 0; $i -lt $s; $i += 3) { [void](Ask "http://localhost:8085/api/health"); Start-Sleep -Milliseconds 2900 } }
$program.Refresh()
Write-Host ("      processor, % of one core: {0:N2} nobody looks, {1:N2} a page open; {2:N0} MB" -f $alone, $seen, ($program.PrivateMemorySize64 / 1MB))
Check "it is there again after a restart, with one opening" ((Ask "http://localhost:8085/") -eq 200 -and @(Rule).Count -eq 1)
Check "light" ($alone -lt 3 -and $seen -lt 4)

# turned off from the window
Stop-Process -Id $program.Id -Force
Start-Sleep 2
$program = Start-Process $exe -PassThru
Start-Sleep 20
$program.Refresh()
$window = [System.Windows.Automation.AutomationElement]::FromHandle($program.MainWindowHandle)
Press "Settings"
Press "Show it in a web page of the local network"
Check "turned off: nobody answers and the opening is gone" ((Ask "http://localhost:8085/") -eq 0 -and @(Rule).Count -eq 0)
Check "still open" (-not $program.HasExited -and -not (Test-Path "$settings\crash.log"))
Stop-Process -Id $program.Id -Force
$global:LASTEXITCODE = 0

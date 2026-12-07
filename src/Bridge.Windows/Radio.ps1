# One administrator process owns the USB/IP host and restores the original radio.
param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$Fingerprint,
    [ValidatePattern('^[0-9a-f]{32}$')][string]$Session,
    [int]$Owner, [int]$Port, [switch]$Inspect
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Profiles.ps1')
$serverExe = Join-Path $env:ProgramFiles 'usbipd-win\usbipd.exe'
$clientExe = Join-Path $env:ProgramFiles 'USBip\usbip.exe'
function State {
    $info = & $serverExe state | ConvertFrom-Json
    if ($LASTEXITCODE) { throw 'Server' }
    $info.Devices
}
function Publish([string]$file, [string]$value) {
    [IO.File]::WriteAllText("$dir\$file.tmp", $value)
    [IO.File]::Move("$dir\$file.tmp", "$dir\$file")
}
function Cancelled {
    (Test-Path -LiteralPath "$dir\stop") -or !(Get-Process -Id $Owner -ErrorAction SilentlyContinue)
}
function Check-Host {
    $config = Get-Content (Join-Path $PSScriptRoot 'adapter.local.json') -Raw | ConvertFrom-Json
    if ($config.Hardware -notmatch '^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})$') { throw 'Radio' }
    $script:product = $Matches[1] + $Matches[2]
    $script:hardware = $config.Hardware
    if (!(Test-Path $serverExe) -or !(Test-Path $clientExe)) { throw 'Drivers' }
    if ((Get-Service usbipd).Status -ne 'Stopped') { throw 'Busy' }
    $all = @(State)
    $bt = @($all | Where-Object { $_.InstanceId -like "$hardware\*" })
    if ($bt.Count -ne 1 -or $bt[0].IsForced -or @($all | Where-Object PersistedGuid).Count) { throw 'Busy' }
    $script:bus = $bt[0].BusId
    $script:instance = $bt[0].InstanceId
    if ($bus -notmatch '^[1-9]\d{0,4}-[1-9]\d{0,4}$') { throw 'Radio' }
    $radio = @(Get-PnpDevice -PresentOnly -Class Bluetooth | Where-Object { $_.Service -eq 'BTHUSB' -and $_.Status -eq 'OK' })
    if ($radio.Count -ne 1 -or (Get-PnpDeviceProperty -InstanceId $radio[0].InstanceId -KeyName DEVPKEY_Device_Parent).Data -ne $instance) { throw 'Radio' }
    $script:physicalLocation = (Get-PnpDeviceProperty -InstanceId $instance -KeyName DEVPKEY_Device_LocationInfo).Data
    if (!$physicalLocation) { throw 'Radio' }
    Find-Profiles $Fingerprint
    $ports = @(& $clientExe port)
    if ($LASTEXITCODE -or $ports.Count) { throw 'Busy' }
    if ($Inspect) { return }
    $rule = Get-NetFirewallRule -PolicyStore ActiveStore -Name $config.Firewall
    $blocked = ($rule | Get-NetFirewallPortFilter).LocalPort
    if ($rule.Enabled -ne 'True' -or $rule.Action -ne 'Block' -or $rule.Direction -ne 'Inbound' -or
        ($rule | Get-NetFirewallApplicationFilter).Program -ne $serverExe -or $blocked -notcontains '43240' -or
        (Get-NetFirewallRule -PolicyStore ActiveStore -DisplayName usbipd).Enabled -ne 'False') { throw 'Firewall' }
    if (Get-NetTCPConnection -LocalPort 43240 -ErrorAction SilentlyContinue | Where-Object State -ne TimeWait) { throw 'Busy' }
    $listener = @(Get-NetTCPConnection -State Listen -LocalAddress 127.0.0.1 -LocalPort $Port)
    if ($listener.Count -ne 1 -or $listener[0].OwningProcess -ne $Owner) { throw 'Relay' }
}

if ($Inspect) {
    Check-Host
    "Ready. Established input profiles: $($markers.Count)"
    return
}
if (!$Session -or $Owner -le 0 -or $Port -lt 1025 -or $Port -gt 65535) { throw 'Invalid session' }
$dir = Join-Path $env:LOCALAPPDATA "NS2AudioBridge\Sessions\$Session"
if (!(Test-Path $dir -PathType Container)) { throw 'Session' }
$attached = 0
$bound = $false
$server = $null
$failed = $false
$stage = 'Preflight'
$restored = $true
try {
    Check-Host
    if (Cancelled) { return }
    $stage = 'Server'
    $server = Start-Process -FilePath $serverExe -ArgumentList 'server usbipd:Port=43240' -WindowStyle Hidden -PassThru
    $until = (Get-Date).AddSeconds(25)
    while (!([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners().Port -contains 43240)) {
        if ((Get-Date) -gt $until -or $server.HasExited -or (Cancelled)) { throw 'Server' }
        Start-Sleep -Milliseconds 250
    }
    if ((Get-NetTCPConnection -State Listen -LocalPort 43240 | Select-Object -First 1).OwningProcess -ne $server.Id) { throw 'Server' }
    $client = [Net.Sockets.TcpClient]::new('127.0.0.1',43240)
    try {
        $client.ReceiveTimeout = 10000
        $stream = $client.GetStream()
        $stream.Write([byte[]](1,17,128,5,0,0,0,0),0,8)
        $bytes = [byte[]]::new(12)
        for ($i=0; $i -lt 12;) {
            $got = $stream.Read($bytes,$i,12-$i)
            if (!$got) { throw 'Server' }
            $i += $got
        }
        if ([BitConverter]::ToString($bytes) -ne '01-11-00-05-00-00-00-00-00-00-00-00') { throw 'Busy' }
    } finally { $client.Dispose() }

    $stage = 'Release'
    Publish route "$bus $product"
    $until = (Get-Date).AddSeconds(65)
    while (!(Test-Path "$dir\released")) {
        if ((Cancelled) -or (Get-Date) -gt $until) { throw 'Release' }
        Start-Sleep -Milliseconds 150
    }
    if (Cancelled) { return }
    $stage = 'Profile'
    Start-Source
    Start-Markers
    if (Cancelled) { return }
    $stage = 'Bind'
    & $serverExe bind --busid $bus | Out-Null
    if ($LASTEXITCODE) { throw 'Bind' }
    $bound = $true
    $entry = @(State | Where-Object { $_.BusId -eq $bus -and $_.InstanceId -eq $instance })
    if ($entry.Count -ne 1 -or !$entry[0].PersistedGuid -or $entry[0].IsForced) { throw 'Bind' }
    $binding = $entry[0].PersistedGuid
    if (Cancelled) { return }
    $stage = 'Attach'
    $answer = @(& $clientExe --tcp-port $Port attach -r 127.0.0.1 -b $bus --once --receive-mode low-latency --terse 2>$null)
    if ($LASTEXITCODE -or $answer.Count -ne 1 -or $answer[0] -notmatch '^\s*[1-9]\d{0,2}\s*$') { throw 'Attach' }
    $attached = [int]$answer[0]
    $stage = 'Profile'
    Wait-Source $true
    Stop-Source
    Publish ready 'ok'
    $stage = 'Running'
    while (!(Cancelled)) {
        if ($server.HasExited) { throw 'Server' }
        Start-Sleep -Milliseconds 400
    }
} catch {
    $failed = $true
    if ($_.Exception.Message -in @('Radio','Console','Busy','Firewall','Drivers','Input','Profile','Relay','Server')) {
        $stage = $_.Exception.Message
    }
    Publish error $stage
} finally {
    if ($attached -gt 0) {
        try { if (!$sourceOwned) { Start-Source } } catch { $restored = $false }
        try {
            & $clientExe detach --port $attached | Out-Null
            if ($LASTEXITCODE) { $restored = $false }
            Start-Sleep -Seconds 3
        } catch { $restored = $false }
    }
    if ($bound) {
        try {
            $mine = @(State | Where-Object { $_.InstanceId -eq $instance -and $_.PersistedGuid })
            if ($mine.Count -ne 1 -or ($binding -and $mine[0].PersistedGuid -ne $binding)) { throw 'Binding changed' }
            & $serverExe unbind --guid $mine[0].PersistedGuid | Out-Null
            if ($LASTEXITCODE) { $restored = $false }
        } catch { $restored = $false }
    }
    if ($server) {
        try {
            if (!$server.HasExited) { $server.Kill(); [void]$server.WaitForExit(5000) }
        } catch { $restored = $false }
    }
    if ($bound) {
        try {
            Wait-Source $false
            if (@(State | Where-Object { $_.InstanceId -eq $instance -and $_.PersistedGuid }).Count) { $restored = $false }
        } catch { $restored = $false }
    }
    try { Stop-Source } catch { $restored = $false }
    try { Stop-Markers } catch { $restored = $false }
    if ($restored) { Publish restored 'ok' } else { Publish recovery 'check' }
}
if ($failed -or !$restored) { exit 1 }

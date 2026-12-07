# One administrator process owns the USB/IP host and restores the original radio.
param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$Fingerprint,
    [ValidatePattern('^[0-9a-f]{32}$')][string]$Session,
    [int]$Owner, [int]$Port, [switch]$Inspect
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Profiles.ps1')
. (Join-Path $PSScriptRoot 'Hardware.ps1')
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
    Test-Components
    $all = @(State)
    if (@($all | Where-Object { $_.PersistedGuid -or $_.ClientIPAddress }).Count) { throw 'Busy' }
    $chosen = Resolve-Radio $all
    $script:product = $chosen.Product
    $script:bus = $chosen.Bus
    $script:hardware = $chosen.Hardware
    $script:instance = $chosen.Instance
    $script:mode = $chosen.Mode
    $script:physicalLocation = $chosen.Location
    Find-Profiles $Fingerprint
    $ports = @(& $clientExe port)
    if ($LASTEXITCODE -or $ports.Count) { throw 'Busy' }
    if ($Inspect) { return }
    if (@(Get-NetFirewallProfile -PolicyStore ActiveStore | Where-Object {
        $_.Enabled -eq 'True' -and $_.AllowLocalFirewallRules -ne 'False'
    }).Count -ne 3) { throw 'Firewall' }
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
$restartService = $false
$ruleOwned = $false
$ruleName = "NS2AudioBridge-$Session"
$stage = 'Preflight'
$restored = $true
try {
    Check-Host
    if (Cancelled) { return }
    $stage = 'Firewall'
    New-NetFirewallRule -Name $ruleName -DisplayName 'NS2 Audio Bridge (session)' -Program $serverExe -Direction Inbound -Action Block -Protocol TCP -LocalPort 43240 -Profile Any -Enabled True | Out-Null
    $ruleOwned = $true
    $rule = Get-NetFirewallRule -PolicyStore ActiveStore -Name $ruleName
    if ($rule.Action -ne 'Block' -or $rule.Enabled -ne 'True' -or $rule.Direction -ne 'Inbound' -or
        ($rule | Get-NetFirewallApplicationFilter).Program -ne $serverExe -or
        ($rule | Get-NetFirewallPortFilter).LocalPort -notcontains '43240') { throw 'Firewall' }
    $stage = 'Server'
    if ((Get-Service usbipd).Status -eq 'Running') {
        if (@(State | Where-Object { $_.PersistedGuid -or $_.ClientIPAddress }).Count) { throw 'Busy' }
        $restartService = $true
        Stop-Service usbipd
    }
    if ((Get-Service usbipd).Status -ne 'Stopped') { throw 'Busy' }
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
    Publish route "$bus $product $mode"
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
    if ($_.Exception.Message -in @('Radio','Console','Busy','Firewall','Drivers','Input','Profile','Relay','Server','Version')) {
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
    if ($ruleOwned -and (!$server -or $server.HasExited)) {
        try { Remove-NetFirewallRule -Name $ruleName -ErrorAction Stop } catch { $restored = $false }
    }
    if ($restartService) {
        try { Start-Service usbipd } catch { $restored = $false }
    }
    if ($restored) { Publish restored 'ok' } else { Publish recovery 'check' }
}
if ($failed -or !$restored) { exit 1 }

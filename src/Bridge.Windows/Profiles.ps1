# Session-only compatibility data for established classic HID and Audio Source nodes.
$serviceRoot = 'SYSTEM\CurrentControlSet\Services'
$btRoot = "$serviceRoot\BTHPORT\Parameters\Devices"
$hidRoot = "$serviceRoot\HidBth\Parameters"
$markers = @()
$created = @()
$owned = @()
$sourceOwned = $false
$sourceId = '00010001'
# SDP attributes 0, 1, 4, 9 and 0x0311 for the verified A2DP Source profile.
[byte[]]$sourceRecord = @(
    0x36,0,0x38,9,0,0,10,0,1,0,1,
    9,0,1,0x35,3,0x19,0x11,10,9,0,4,0x35,16,0x35,6,0x19,1,0,9,0,0x19,
    0x35,6,0x19,0,0x19,9,1,3,9,0,9,0x35,8,0x35,6,0x19,0x11,13,9,1,4,9,3,0x11,9,0,0
)

function Find-Profiles([string]$fingerprint) {
    $candidates = @(Get-PnpDevice -PresentOnly -Class Bluetooth | Where-Object {
        $_.FriendlyName -ceq 'Nintendo Switch 2' -and $_.InstanceId -like 'BTHENUM\DEV_*'
    })
    if ($candidates.Count -ne 1 -or $candidates[0].InstanceId -notmatch '^BTHENUM\\DEV_([0-9a-f]{12})\\') { throw 'Console' }
    $script:consoleId = $Matches[1].ToUpperInvariant()
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $digest = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::ASCII.GetBytes($consoleId))).Replace('-','') }
    finally { $sha.Dispose() }
    if ($digest -ne $fingerprint) { throw 'Console' }
    $dev = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey("$btRoot\$consoleId")
    if (!$dev) { throw 'Console' }
    try {
        if ([Text.Encoding]::UTF8.GetString($dev.GetValue('Name')).Trim([char]0) -cne 'Nintendo Switch 2') { throw 'Console' }
        $radios = @($dev.GetSubKeyNames() | Where-Object { $_ -match '^ServicesFor[0-9a-f]{12}$' })
        if ($radios.Count -ne 1) { throw 'Radio' }
        $localId = $radios[0].Substring(11)
    } finally { $dev.Dispose() }
    $script:sourcePath = "$btRoot\$consoleId\DynamicCachedServices"
    if (!(Test-Path -LiteralPath "HKLM:\$sourcePath")) { throw 'Profile' }
    $script:markers = @()
    $inputs = @(Get-PnpDevice -PresentOnly -Class HIDClass | Where-Object {
        $_.Service -eq 'HidBth' -and $_.Status -eq 'OK' -and $_.InstanceId -like 'BTHENUM\{00001124-*'
    })
    foreach ($node in $inputs) {
        if ($node.InstanceId -notmatch '&([0-9a-f]{12})_') { throw 'Input' }
        $remote = $Matches[1]
        $dp = Get-ItemProperty -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Enum\$($node.InstanceId)\Device Parameters"
        if ($dp.VirtuallyCabled -ne 1) { continue }
        if ($dp.ConnectionAuthenticated -ne 1 -or !(Test-Path -LiteralPath "HKLM:\$btRoot\$remote\ServicesFor$localId")) { throw 'Input' }
        $path = "$hidRoot\Devices\$localId$remote"
        if (Test-Path -LiteralPath "HKLM:\$path") { throw 'Input' }
        $script:markers += $path
    }
}

function Start-Markers {
    if (!$markers.Count) { return }
    foreach ($path in (@($hidRoot,"$hidRoot\Devices") + $markers)) {
        if (Test-Path -LiteralPath "HKLM:\$path") {
            if ($markers -contains $path) { throw 'Input' }
            continue
        }
        $key = [Microsoft.Win32.Registry]::LocalMachine.CreateSubKey($path)
        try {
            $script:created = @($path) + $script:created
            if ($markers -notcontains $path) { continue }
            if ($key.ValueCount -or $key.SubKeyCount) { throw 'Input' }
            $key.SetValue('VirtuallyCabled', 1, [Microsoft.Win32.RegistryValueKind]::DWord)
            $script:owned += $path
            if ($key.GetValue('VirtuallyCabled') -ne 1) { throw 'Input' }
        } finally { $key.Dispose() }
    }
}

function Stop-Markers {
    foreach ($path in $script:created) {
        $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($path, $true)
        if (!$key) { continue }
        try {
            if ($owned -contains $path -and $key.GetValue('VirtuallyCabled') -eq 1 -and
                $key.GetValueKind('VirtuallyCabled') -eq 'DWord') { $key.DeleteValue('VirtuallyCabled') }
            $empty = !$key.ValueCount -and !$key.SubKeyCount
        } finally { $key.Dispose() }
        if ($empty) { [Microsoft.Win32.Registry]::LocalMachine.DeleteSubKey($path, $false) }
    }
}

function Start-Source {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($sourcePath, $true)
    if (!$key) { throw 'Profile' }
    try {
        if ($key.ValueCount -or $key.SubKeyCount) { return }
        $key.SetValue($sourceId, $sourceRecord, [Microsoft.Win32.RegistryValueKind]::Binary)
        $script:sourceOwned = $true
        if ([BitConverter]::ToString($key.GetValue($sourceId)) -ne [BitConverter]::ToString($sourceRecord)) { throw 'Profile' }
    } finally { $key.Dispose() }
}

function Stop-Source {
    if (!$sourceOwned) { return }
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($sourcePath, $true)
    if (!$key) { throw 'Profile' }
    try {
        $value = $key.GetValue($sourceId)
        if ($null -ne $value) {
            if ($value -isnot [byte[]] -or [BitConverter]::ToString($value) -ne [BitConverter]::ToString($sourceRecord)) { throw 'Profile' }
            $key.DeleteValue($sourceId)
        }
        $script:sourceOwned = $false
    } finally { $key.Dispose() }
}

function Wait-Source([bool]$virtual) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $restarted = $false
    do {
        Start-Sleep -Milliseconds 650
        $rad = @(Get-PnpDevice -PresentOnly -InstanceId "$hardware\*" -ErrorAction SilentlyContinue | Where-Object Service -eq 'usbccgp')
        if ($rad.Count -ne 1) { continue }
        $location = (Get-PnpDeviceProperty -InstanceId $rad[0].InstanceId -KeyName DEVPKEY_Device_LocationInfo).Data
        if (!$location -or (($location -eq $physicalLocation) -eq $virtual)) { continue }
        $nodes = @(Get-PnpDevice -PresentOnly -InstanceId 'BTHENUM\{0000110a*' -ErrorAction SilentlyContinue | Where-Object {
            $_.InstanceId -like "*$consoleId*" -and $_.Service -eq 'BthA2dp'
        })
        if ($nodes.Count -ne 1) { continue }
        $node = $nodes[0]
        if ($node.Status -eq 'OK') { return }
        if (!$restarted -and $sourceOwned -and [int]$node.ConfigManagerErrorCode -eq 10) {
            & "$env:SystemRoot\System32\pnputil.exe" /restart-device $node.InstanceId | Out-Null
            $restarted = $true
        }
    } while ($timer.Elapsed.TotalSeconds -lt 38)
    throw 'Profile'
}

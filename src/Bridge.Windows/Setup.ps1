# Check is read-only. Only Enable can register a Windows Audio Source.
param(
    [ValidateSet('Check','Enable')][string]$Action = 'Check',
    [ValidatePattern('^[0-9a-f]{64}$')][string]$Fingerprint
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'Hardware.ps1')
. (Join-Path $PSScriptRoot 'Profiles.ps1')
$serverExe = Join-Path $env:ProgramFiles 'usbipd-win\usbipd.exe'
$clientExe = Join-Path $env:ProgramFiles 'USBip\usbip.exe'
$endpoint = Join-Path $PSScriptRoot 'Endpoints.exe'
function Source-Ready {
    $nodes = @(Read-Inventory |
        Where-Object { $_.InstanceId -like 'BTHENUM\{0000110a*' -and $_.InstanceId -like "*$consoleId*" -and $_.Service -eq 'BthA2dp' })
    return ($nodes.Count -eq 1 -and $nodes[0].Status -eq 'OK')
}
try {
    Test-Components
    $all = @((& $serverExe state | ConvertFrom-Json).Devices)
    if ($LASTEXITCODE) { exit 11 }
    if (@($all | Where-Object { $_.PersistedGuid -or $_.ClientIPAddress }).Count) { exit 12 }
    $chosen = Resolve-Radio $all
    if (!$chosen) { exit 13 }
    if (!$Fingerprint) { exit 14 }
    Find-Profiles $Fingerprint -SourceOnly
    if (Source-Ready) { exit 0 }
    if ($Action -eq 'Check') { exit 15 }
    $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { exit 16 }
    $result = 17
    try {
        Start-Source
        $consoleId | & $endpoint source | Out-Null
        if ($LASTEXITCODE -eq 0) {
            $until = (Get-Date).AddSeconds(20)
            do {
                Start-Sleep -Milliseconds 600
                if (Source-Ready) { $result = 0; break }
            } while ((Get-Date) -lt $until)
        }
    } finally { Stop-Source }
    exit $result
} catch {
    switch ($_.Exception.Message) {
        'Drivers' { exit 10 }
        'Version' { exit 11 }
        'Radio' { exit 13 }
        'Console' { exit 14 }
        'Profile' { exit 18 }
        default { exit 19 }
    }
}

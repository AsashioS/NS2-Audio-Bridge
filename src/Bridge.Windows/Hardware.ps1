# Resolve only the active radio itself or its dedicated USB composite parent.
# Return a single USB function. Do not export a hub or unrelated sibling functions.
function Select-UsbRadio($radioId, $parentId, $parentService, $children, $devices) {
    $identity = $radioId
    if ($radioId -match '&MI_[0-9a-f]{2}\\') {
        if ($parentService -ne 'usbccgp' -or @($children).Count -ne 1 -or $children[0] -ne $radioId) { throw 'Radio' }
        $identity = $parentId
    }
    if ($identity -notmatch '^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})\\[^\\]+$') { throw 'Radio' }
    $productId = $Matches[1] + $Matches[2]
    $candidate = @($devices | Where-Object { $_.InstanceId -eq $identity })
    if ($candidate.Count -ne 1 -or $candidate[0].IsForced -or
        $candidate[0].BusId -notmatch '^[1-9]\d{0,4}-[1-9]\d{0,4}$') { throw 'Radio' }
    [pscustomobject]@{
        Bus = $candidate[0].BusId
        Instance = $identity
        Hardware = $identity.Substring(0, $identity.LastIndexOf('\'))
        Product = $productId
    }
}

function Read-Inventory {
    $list = @(& (Join-Path $PSScriptRoot 'Endpoints.exe') inventory)
    if ($LASTEXITCODE -or !$list.Count) { throw 'Radio' }
    foreach ($line in $list) {
        $f = $line.Split('|')
        if ($f.Count -ne 7) { throw 'Radio' }
        [pscustomobject]@{
            InstanceId=$f[0]; Service=$f[1]; ConfigManagerErrorCode=[int]$f[2]
            Parent=$f[3]; Location=$f[4]; Vendor=($f[5] -eq '1')
            Status=$(if ($f[6] -eq '1') { 'OK' } else { 'Error' })
        }
    }
}

function Resolve-Radio($devices) {
    $script:inventory = @(Read-Inventory)
    $radios = @($inventory | Where-Object { $_.Service -eq 'BTHUSB' -and $_.Status -eq 'OK' })
    if ($radios.Count -ne 1) { throw 'Radio' }
    $radioId = $radios[0].InstanceId
    $parentId = $radios[0].Parent
    $parent = @($inventory | Where-Object InstanceId -eq $parentId)
    $children = @($inventory | Where-Object Parent -eq $parentId | ForEach-Object InstanceId)
    $chosen = Select-UsbRadio $radioId $parentId $parent.Service $children $devices
    $peers = @($inventory | Where-Object { $_.InstanceId -like "$($chosen.Hardware)\*" -and $_.Service -in 'usbccgp','BTHUSB' })
    if ($peers.Count -ne 1 -or !$peers[0].Location) { throw 'Radio' }
    $chosen | Add-Member -NotePropertyName Mode -NotePropertyValue $(if ($radios[0].Vendor) { 'vendor' } else { 'standard' })
    $chosen | Add-Member -NotePropertyName Location -NotePropertyValue $peers[0].Location
    return $chosen
}

function Test-Components {
    if (!(Test-Path $serverExe) -or !(Test-Path $clientExe)) { throw 'Drivers' }
    if ((Get-Item $serverExe).VersionInfo.FileVersion -notmatch '^5\.3\.0(\.|$)' -or
        (Get-Item $clientExe).VersionInfo.FileVersion -notmatch '^0\.9\.8\.1(\s|$)') { throw 'Version' }
    if (!(Get-Service -Name usbipd -ErrorAction SilentlyContinue)) { throw 'Drivers' }
}

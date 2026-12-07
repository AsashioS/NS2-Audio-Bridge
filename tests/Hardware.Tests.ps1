# Synthetic PnP inventories. No calls to the Windows device manager.
$ErrorActionPreference = 'Stop'
. (Join-Path (Split-Path $PSScriptRoot) 'src\Bridge.Windows\Hardware.ps1')
$parent = 'USB\VID_ABCD&PID_1234\MOCK'
$radio = 'USB\VID_ABCD&PID_1234&MI_00\MOCK'
$device = [pscustomobject]@{ InstanceId=$parent; BusId='7-9'; IsForced=$false }
$composite = Select-UsbRadio $radio $parent 'usbccgp' @($radio) @($device)
$single = Select-UsbRadio $parent 'USB\ROOT_HUB' 'USBHUB3' @() @($device)
if ($composite.Bus -ne '7-9' -or $single.Instance -ne $parent -or $composite.Product -ne 'ABCD1234') { throw 'Unexpected selection' }
function Reject([scriptblock]$test) {
    try { & $test | Out-Null } catch { if ($_.Exception.Message -eq 'Radio') { return }; throw }
    throw 'Expected unsupported adapter'
}
Reject { Select-UsbRadio $radio $parent 'usbccgp' @($radio,'unrelated') @($device) }
Reject { Select-UsbRadio $radio $parent 'usbccgp' @('other') @($device) }
Reject { Select-UsbRadio $radio $parent 'USBHUB3' @($radio) @($device) }
Reject { Select-UsbRadio $parent '' '' @() @($device,$device) }
Reject { Select-UsbRadio $parent '' '' @() @() }
Reject { Select-UsbRadio 'PCI\MOCK' '' '' @() @($device) }
$device.IsForced=$true
Reject { Select-UsbRadio $parent '' '' @() @($device) }
'PASS: 2 dedicated adapters accepted and 7 unsafe or ambiguous inventories rejected'

# Build the self-contained preview directory first. Package only the listed files.
param([string]$InputFolder = (Join-Path $PSScriptRoot 'out\Preview-0.2.0'))
$ErrorActionPreference = 'Stop'
$destination = Join-Path $PSScriptRoot 'out\NS2-Audio-Bridge-v0.2.0-win-x64.zip'
$base = (Resolve-Path $InputFolder).Path
$root = Join-Path $PSScriptRoot ('out\package-' + [guid]::NewGuid().ToString('N'))
$source = Join-Path $root 'Endpoint-source'
New-Item -ItemType Directory -Path $source -Force | Out-Null
foreach ($name in @('AudioSession.exe','Endpoints.exe','NS2AudioBridge.exe','NS2AudioBridge.dll',
    'NS2AudioBridge.deps.json','NS2AudioBridge.runtimeconfig.json','Bridge.Protocol.dll','Bridge.Transport.dll',
    'Radio.ps1','Profiles.ps1','Hardware.ps1','Setup.ps1','WPods-GPL-3.0.txt')) {
    Copy-Item -LiteralPath (Join-Path $base $name) -Destination $root
}
if (!(Test-Path "$base\runtime\host\fxr\*\hostfxr.dll")) { throw 'Build with -LocalRuntime first' }
Copy-Item -LiteralPath "$base\runtime" -Destination $root -Recurse
Copy-Item -LiteralPath "$PSScriptRoot\README.md","$PSScriptRoot\README.zh-CN.md","$PSScriptRoot\DEVELOPMENT.md" -Destination $root
Copy-Item -LiteralPath "$PSScriptRoot\src\Bridge.Windows\Endpoints.cpp","$PSScriptRoot\out\obj\wp-bt.inc" -Destination $source
@'
Endpoints.exe is distributed under GNU GPL v3. See ../WPods-GPL-3.0.txt.
This folder contains the corresponding source of the endpoint helper.
wp-bt.inc contains the Bluetooth KS portion of WPods by FPNDev and contributors.
https://github.com/FPNDev/wpods/tree/30dc36db1c45aa4dbdfea1dbe67354eba6bac6ef
The extraction and namespace boundary are described in build.ps1.
Endpoints.cpp provides console discovery, endpoint control and setup commands.
Build from this folder in a Visual Studio x64 Native Tools command prompt
using Windows SDK 10.0.26100.0 and the following command.

cl.exe /nologo /std:c++20 /EHsc /W4 /O2 /MT /DNOMINMAX /I. Endpoints.cpp /Fe:Endpoints.exe /link cfgmgr32.lib ole32.lib oleaut32.lib runtimeobject.lib Bthprops.lib

The bundled Microsoft .NET runtime has its own license and third-party notices
in the runtime directory. USB/IP drivers are not included.
'@ | Set-Content -LiteralPath "$source\BUILD.txt" -Encoding ASCII
$unexpected = Get-ChildItem -LiteralPath $root -Recurse -File | Where-Object {
    $_.Name -match '\.local\.(json|config|ini|xml|ps1)$|\.pdb$|\.log$|\.pcap|\.etl$|\.key$|\.pfx$|\.dmp$'
}
if ($unexpected) { throw 'Unexpected artifacts in package' }
foreach ($binary in Get-ChildItem -LiteralPath $root -File | Where-Object { $_.Extension -in '.exe','.dll' }) {
    $bytes = [IO.File]::ReadAllBytes($binary.FullName)
    foreach ($encoding in [Text.Encoding]::UTF8,[Text.Encoding]::Unicode) {
        $text = $encoding.GetString($bytes)
        if ($text.IndexOf($PSScriptRoot,[StringComparison]::OrdinalIgnoreCase) -ge 0 -or
            $text.IndexOf($env:USERPROFILE,[StringComparison]::OrdinalIgnoreCase) -ge 0) {
            throw "Build path found in $($binary.Name)"
        }
    }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (Test-Path $destination) { throw 'Output ZIP already exists. Move the old package before rebuilding.' }
[IO.Compression.ZipFile]::CreateFromDirectory($root, $destination)
$hash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $([IO.Path]::GetFileName($destination))" | Set-Content -Encoding ASCII -LiteralPath "$destination.sha256"
Write-Output "Package created. SHA256 $hash"

param(
    [string]$Dotnet = 'dotnet',
    [string]$WPods = (Join-Path $PSScriptRoot '.local\wp-source'),
    [string]$Destination = (Join-Path $PSScriptRoot 'out\Bridge'),
    [switch]$LocalRuntime,
    [switch]$HelpersOnly
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'src\Bridge.Windows'
$fx = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
$kit = '10.0.26100.0'
$sdk = Join-Path $([Environment]::GetFolderPath('ProgramFilesX86')) "Windows Kits\10\UnionMetadata\$kit\Windows.winmd"
$wpFile = 'native/helper/wpods_native.cpp'
if ((& git -C $WPods rev-parse HEAD) -ne '30dc36db1c45aa4dbdfea1dbe67354eba6bac6ef') { throw 'Expected WPods 0.4.5' }
& git -C $WPods diff --quiet HEAD -- $wpFile native/common.ps1 LICENSE
if ($LASTEXITCODE) { throw 'Modified WPods inputs' }
$work = Join-Path $PSScriptRoot 'out\obj'
New-Item -ItemType Directory -Force -Path $work,$Destination | Out-Null
$Destination = (Resolve-Path $Destination).Path
$lines = Get-Content -LiteralPath (Join-Path $WPods $wpFile)
@($lines[80..87];$lines[123..246];'}') | Set-Content -Encoding UTF8 -LiteralPath "$work\wp-bt.inc"
. "$WPods\native\common.ps1"
Import-Msvc $kit
Copy-Item -LiteralPath "$src\Endpoints.cpp" -Destination "$work\Endpoints.cpp" -Force
Push-Location $work
try {
    & cl.exe /nologo /std:c++20 /EHsc /W4 /O2 /MT /DNOMINMAX /I. Endpoints.cpp "/Fe:$Destination\Endpoints.exe" /link cfgmgr32.lib ole32.lib oleaut32.lib runtimeobject.lib Bthprops.lib
    if ($LASTEXITCODE) { throw 'Endpoint build failed' }
} finally { Pop-Location }
& "$fx\csc.exe" /nologo /target:exe /platform:x64 "/out:$Destination\AudioSession.exe" "/r:$sdk" "/r:$fx\System.Runtime.dll" "/r:$fx\System.Runtime.WindowsRuntime.dll" "/r:$fx\System.Runtime.InteropServices.WindowsRuntime.dll" "$src\AudioSession.cs"
if ($LASTEXITCODE) { throw 'Audio helper build failed' }
Copy-Item -LiteralPath "$WPods\LICENSE" -Destination "$Destination\WPods-GPL-3.0.txt"
Copy-Item -Path "$src\*.ps1" -Destination $Destination
if ($HelpersOnly) { return }
$flags = @()
if ($LocalRuntime) {
    $flags = @('-p:AppHostDotNetSearch=AppRelative','-p:AppHostRelativeDotNet=runtime')
}
& $Dotnet publish "$PSScriptRoot\src\Bridge.Desktop" -c Release --no-self-contained --disable-build-servers -m:1 -p:DebugType=None -p:DebugSymbols=false -p:IncludeSourceRevisionInInformationalVersion=false -o $Destination @flags
if ($LASTEXITCODE) { throw 'Desktop build failed' }
if ($LocalRuntime) {
    $runtime = Split-Path (Get-Command $Dotnet).Source
    $v = Get-ChildItem "$runtime\shared\Microsoft.WindowsDesktop.App" -Directory | Where-Object Name -Like '10.0.*' | Sort-Object {[version]$_.Name} -Descending | Select-Object -First 1 -ExpandProperty Name
    if (!$v) { throw 'A matching x64 .NET 10 desktop runtime is required' }
    foreach ($part in 'host\fxr','shared\Microsoft.NETCore.App','shared\Microsoft.WindowsDesktop.App') {
        $dir = "$Destination\runtime\$part\$v"
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        Copy-Item -Path "$runtime\$part\$v\*" -Destination $dir -Recurse -Force
    }
    Copy-Item -Path "$runtime\LICENSE.txt","$runtime\ThirdPartyNotices.txt" -Destination "$Destination\runtime"
}

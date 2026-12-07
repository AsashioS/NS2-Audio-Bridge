# Building the Windows preview

The two console test projects require only the .NET 10 SDK. Neither test
project starts a listener or accesses a physical radio.

## Desktop build

Use x64 Windows 11 with Git, the .NET 10 SDK with Windows Desktop, the Visual
Studio C++ x64 build tools, Windows SDK 10.0.26100.0 and Windows PowerShell 5.1.
Run the following in PowerShell from the repository root.

```powershell
git clone https://github.com/FPNDev/wpods.git .local/wp-source
git -C .local/wp-source checkout --detach 30dc36db1c45aa4dbdfea1dbe67354eba6bac6ef
./build.ps1
```

The default output is `out/Bridge/NS2AudioBridge.exe`. Keep the entire output
directory together. With a private x64 SDK installation, pass
`-Dotnet <path-to-dotnet.exe> -LocalRuntime` to include its desktop runtime
beside the executable. The normal launch opens an idle window. The optional
`--connect` argument also starts a session.

## Preview package and tests

Build into a fresh output directory. The archive includes the runtime,
documentation, GPL license and corresponding endpoint helper source. The
package script refuses to replace an existing ZIP.

```powershell
./build.ps1 -LocalRuntime -Destination out/Preview-0.2.0
./package.ps1
dotnet run --project tests/Bridge.Protocol.Tests -c Release
dotnet run --project tests/Bridge.Transport.Tests -c Release
./tests/Hardware.Tests.ps1
```

## Live transport requirements

The host expects usbipd-win 5.3.0 and usbip-win2 0.9.8.1 in their default
locations. Install these separately. The Setup window checks the components
and can request General Bonding and the Audio Source profile for a Switch 2.
Only use these actions with a console you recognize. Windows controls pairing
prompts. No device address or radio configuration file ships with the app.

Hardware.ps1 resolves one present BTHUSB device to its USB/IP bus at runtime.
A dedicated USB function or a composite parent with just that function can be
selected. Mixed-function parents and occupied USB/IP sessions are rejected.
The vendor setup correction in AdapterSetup.cs runs only for the matching
driver family and recognized transfers. Standard controllers skip it. Automatic
detection does not prove hardware compatibility.

The host checks Windows Firewall, adds a temporary inbound block for the
session server on TCP 43240 and verifies the rule before sharing the radio.
It can pause an idle usbipd service and resumes it when the session ends.
Do not share other USB devices during a session.

Switching may briefly interrupt every Bluetooth peripheral. Save work and
keep another input method available. Use **Stop** or close the window and let
restoration finish. Forced termination or system sleep can interrupt cleanup.
A failed restoration requires checking the adapter and USB/IP binding state
before retrying.

## Components and session ownership

- **Bridge.Desktop** runs as the interactive user. It selects a paired console,
  remembers active Bluetooth render devices in memory, starts the loopback
  relay, and coordinates start, retry and stop.
- **Bridge.Transport** accepts one loopback import. It checks the bus, device
  and product before forwarding USB requests. **Bridge.Protocol** tracks the
  encrypted AVDTP negotiation and edits one matching media configuration.
- **Radio.ps1** runs once per session with elevation. It temporarily shares
  the radio, attaches it in low-latency mode, then detaches and unbinds its
  own session. **Profiles.ps1** temporarily supplies the console's Audio Source
  record when its cache is empty and mirrors the reconnect flag of established
  classic HID devices. It never copies pairing keys.
- **AudioSession.exe** uses Windows AudioPlaybackConnection. Closing its
  input pipe ends playback. **Endpoints.exe** identifies active Bluetooth
  outputs through device containers and requests disconnect/reconnect.
- The local session directory under `%LOCALAPPDATA%\NS2AudioBridge\Sessions`
  holds transient state and USB routing information. Successful cleanup removes
  it. Avoid sharing local configuration, diagnostic folders or captures.

## Third-party components

The separate endpoint executable combines this repository's
[`Endpoints.cpp`](src/Bridge.Windows/Endpoints.cpp) with the Bluetooth KS
functions extracted at build time from
[WPods 0.4.5](https://github.com/FPNDev/wpods/blob/30dc36db1c45aa4dbdfea1dbe67354eba6bac6ef/native/helper/wpods_native.cpp)
by FPNDev and contributors, under the GNU GPL v3. The build copies the
upstream license into the output. Keep corresponding source and build
instructions available when distributing that executable. No third-party
driver binaries are checked into this repository.

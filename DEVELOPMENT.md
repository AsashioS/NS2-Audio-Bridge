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

## Live transport requirements

The current implementation supports one previously validated composite USB
Bluetooth radio and one paired Switch 2 with a working Windows Audio Source
device node. It does not set up initial pairing or install drivers.
The Windows host expects usbipd-win 5.3.0 and usbip-win2 0.9.8.1 in their
default locations. It checks for a stopped usbipd service, no shared USB
devices, no occupied virtual ports and an existing inbound firewall block for
the server on TCP 43240. The installer allow rule must be disabled. This
preview assumes exclusive use of the local USB/IP tools during a session.

Hardware support is intentionally opt-in. A local, untracked
`adapter.local.json` beside the executable supplies two string fields.
`Hardware` is the validated composite parent's USB hardware ID without a
serial number. `Firewall` names the existing firewall block rule.
The app checks that this device is the active Bluetooth radio's parent.
Do not substitute arbitrary IDs. The control-transfer correction in
`AdapterSetup.cs` depends on the chipset, endpoints and original driver trace.
Inspect those assumptions before enabling a new adapter.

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

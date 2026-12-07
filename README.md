# NS2 Audio Bridge

English · [简体中文](README.zh-CN.md)

Play Nintendo Switch 2 audio through a Windows 11 PC over Bluetooth. The goal is
to hear your game and desktop audio together on the same speakers or headphones,
using the PC's existing Bluetooth adapter.

**Development preview** — The Windows app, local relay, audio helpers and
offline tests are available in source form. Live use requires a prepared
Bluetooth adapter, a paired console with its audio source enabled, and
compatible USB/IP drivers. There is no general-purpose installer yet.
See [development and hardware prerequisites](DEVELOPMENT.md).

## Why a bridge?

In a tested connection, pairing succeeded and the console accepted the audio
codec. The failure came when Windows configured the L2CAP media channel.
The console rejected a request containing a 96 ms Flush Timeout. Replacing that
option with an explicit 672-byte MTU let the channel open and SBC audio flow.
This observation applies to the tested negotiation. Other failures may have
different causes.

| L2CAP option | Bytes on the wire |
| --- | --- |
| Original Flush Timeout | `02 02 60 00` |
| Replacement MTU | `01 02 A0 02` |

[`Ns2MediaPolicy`](src/Bridge.Protocol/Ns2MediaPolicy.cs) follows the selected
console's encrypted connection, AVDTP signaling, codec setup and media channel
IDs. It changes one matching configuration request and preserves its length.
Unrecognized negotiations pass through. The policy does not decode audio,
open a socket, or store device addresses on disk.

## Run the offline checks

With the .NET 10 SDK, run from the repository root.

```sh
dotnet run --project tests/Bridge.Protocol.Tests -c Release
dotnet run --project tests/Bridge.Transport.Tests -c Release
```

The tests generate synthetic HCI traffic in memory. They exercise both connection
directions, split and combined transfers, disconnects, handle reuse and unrelated
traffic. They require no Bluetooth hardware, administrator access or packet captures.

## Windows app

1. Start reception with one paired console. Approve the Windows elevation prompt.
2. Route the existing adapter through a temporary local USB/IP transport.
   Switching can briefly disconnect Bluetooth peripherals.
3. Let Windows receive the audio via `AudioPlaybackConnection` and mix it
   with desktop audio on the current output.
4. Minimize to the tray to keep listening. Stop reception or close the window
   to release the virtual connection and restore the normal adapter path.

The project uses [WPods](https://github.com/FPNDev/wpods),
[usbipd-win](https://github.com/dorssel/usbipd-win) and
[usbip-win2](https://github.com/vadimgrn/usbip-win2).
The offline checks run independently of those projects.

## Reporting problems

Describe the connection stage, expected behavior and result. Remove personal
information, Bluetooth addresses, device names and local paths before posting.
Please keep raw captures and pairing data private.

This is an independent project with no affiliation with Nintendo or Microsoft.

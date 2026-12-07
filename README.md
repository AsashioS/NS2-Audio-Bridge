# NS2 Audio Bridge

English · [简体中文](README.zh-CN.md)

Play Nintendo Switch 2 audio through a Windows 11 PC over Bluetooth. The goal is
to hear your game and desktop audio together on the same speakers or headphones,
using the PC's existing Bluetooth adapter.

**Development status** — The public code currently contains the protocol library
and an offline test suite. A local research prototype has played real game audio
through Windows. The desktop app and the live Bluetooth transport are still in
development. There is no installer yet.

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
```

The tests generate synthetic HCI traffic in memory. They exercise both connection
directions, split and combined transfers, disconnects, handle reuse and unrelated
traffic. They require no Bluetooth hardware, administrator access or packet captures.

## Planned Windows app

1. Select a paired console and start a local bridge session.
2. Route the existing adapter through a temporary local USB/IP transport.
   Switching can briefly disconnect Bluetooth peripherals.
3. Let Windows receive the audio via `AudioPlaybackConnection` and mix it
   with desktop audio on the current output.
4. Release the virtual connection and restore the normal adapter path on exit.

The research prototype builds on [WPods](https://github.com/FPNDev/wpods),
[usbipd-win](https://github.com/dorssel/usbipd-win) and
[usbip-win2](https://github.com/vadimgrn/usbip-win2).
The offline checks run independently of those projects.

## Reporting problems

Describe the connection stage, expected behavior and result. Remove personal
information, Bluetooth addresses, device names and local paths before posting.
Please keep raw captures and pairing data private.

This is an independent project with no affiliation with Nintendo or Microsoft.

# NS2 Audio Bridge

English · [简体中文](README.zh-CN.md) · [Download v0.2.0 for Windows x64](https://github.com/AsashioS/NS2-Audio-Bridge/releases/download/v0.2.0/NS2-Audio-Bridge-v0.2.0-win-x64.zip)

Hear Nintendo Switch 2 game audio and PC audio on the same headphones or speakers. The console sends audio over Bluetooth. Windows mixes it with your desktop audio using the PC's existing Bluetooth adapter.

**v0.2.0 is a hardware-dependent preview.** It includes an English setup window and the .NET desktop runtime. No developer tools, packet captures or machine-specific configuration files are required. The two USB/IP drivers are separate downloads.

## Before you start

- Use Windows 11 x64, an administrator account and **one active USB Bluetooth radio**. Many built-in laptop radios use an internal USB connection.
- The app accepts a dedicated radio or a USB composite device with only a Bluetooth function. It rejects ambiguous matches, mixed devices and existing USB/IP shares. Other adapters and driver combinations remain experimental.
- Switching briefly disconnects Bluetooth peripherals. Save your work, pause playback, end calls and keep a built-in or wired input device available. An interrupted switch may require a restart or re-pairing a peripheral.
- One paired Switch 2 is supported. Long sessions and sleep/resume have limited testing. Stop reception before putting the PC to sleep.

## First run

1. Download the [preview ZIP and SHA-256 checksum](https://github.com/AsashioS/NS2-Audio-Bridge/releases/tag/v0.2.0). Check the file before running it. The preview is unsigned. If Windows marks the scripts as downloaded, use the trusted ZIP's **Properties → Unblock** before extraction. Keep the whole folder together.
2. Install [usbipd-win 5.3.0](https://github.com/dorssel/usbipd-win/releases/tag/v5.3.0) and [usbip-win2 0.9.8.1](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1) using the x64 installers and default locations. Follow any restart prompts from the installers.
3. Open **NS2AudioBridge.exe → Setup**. If the checks pass, select **Done**. Otherwise follow the indicated step.
4. For a new console, open **Windows Settings → Bluetooth & devices → Add device → Bluetooth**. On Switch 2, open **System Settings → Bluetooth Audio**, add a device and select this PC. An initial connection error can occur before setup finishes. Keep the saved entry.
5. In **Setup**, choose **Find console**. While it is looking, select the PC again on Switch 2 if needed. Confirm only the console you just used. Windows may show a pairing prompt. If Windows already paired it, choose **Check again**.
6. If prompted, wait for the console to disconnect, then choose **Enable audio source**. Approve the Windows prompt. This registers the built-in audio profile for this console. Select **Done** once the checks pass.

## Play

Wake the console, click **Start receiving** and approve the administrator prompt. Wait for **Switch 2 connected**. If the app shows **Waiting for Switch 2**, select the saved PC under Bluetooth Audio on the console, then use **Retry** if needed.

Use Windows to pick the output device. Minimize the window to keep listening in the system tray. Select **Stop receiving** or close the window to restore normal Bluetooth. Wait for restoration before relaunching.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| Setup cannot run | Extract the whole ZIP. Windows PowerShell 5.1 must be allowed to run local scripts. Respect any organization policy. |
| Console missing | Keep the Bluetooth Audio page open, select the PC while **Find console** is active, then check again. Windows must see the console by its standard name. |
| Adapter busy | Disconnect other USB/IP clients, release any USB shares and pause Bluetooth audio or calls. |
| Audio connected but silent | Check the default Windows output, game volume and volume mixer. If headphones are offline, reconnect them in Windows. |
| Restoration warning | Check the Bluetooth adapter in Device Manager. Restart Windows if the adapter stays unavailable. |

## What changes on the PC?

The app keeps the Windows Bluetooth stack and routes the radio through a local USB/IP session. It temporarily blocks external traffic to the session server on TCP 43240. An idle running usbipd service is stopped for the session and started again on exit. Pairing, enabled profiles and installed drivers persist.

In the tested A2DP session, Switch 2 rejected a media-channel configuration containing a 96 ms Flush Timeout. [The protocol policy](src/Bridge.Protocol/Ns2MediaPolicy.cs) follows the selected console's encrypted AVDTP negotiation and replaces the matching option `02 02 60 00` with a 672-byte MTU `01 02 A0 02`. Audio decoding and mixing stay in Windows.

The preview was tested with a previously paired console on one PC, including game playback, Bluetooth headphones, keyboard input and normal restoration. The new setup flow has not been verified end to end on a fresh PC.

[Build, test and third-party notices](DEVELOPMENT.md) · [Report an issue](https://github.com/AsashioS/NS2-Audio-Bridge/issues)

Please remove personal names, device addresses and local paths from reports. Keep packet captures and pairing information private. This project is independent of Nintendo and Microsoft.

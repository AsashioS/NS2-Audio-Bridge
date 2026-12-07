# NS2 Audio Bridge

[简体中文](README.zh-CN.md) · [Download v0.2.0 preview for Windows x64](https://github.com/AsashioS/NS2-Audio-Bridge/releases/download/v0.2.0/NS2-Audio-Bridge-v0.2.0-win-x64.zip)

Hear Nintendo Switch 2 and PC audio together through the same headphones or speakers.

## How it works

**Why the original Switch setup falls short.** On the original Switch, an app like Bluetooth Audio Receiver could ask Windows to open the Bluetooth audio connection. Windows handles the A2DP negotiation. Its [audio playback API](https://learn.microsoft.com/en-us/uwp/api/windows.media.audio.audioplaybackconnection) lets an app open the connection but gives it no control over the media-channel settings.

**What the packet trace revealed.** Switch 2 had already paired and accepted 48 kHz SBC audio. Just before streaming began, it rejected the Windows L2CAP media-channel request containing a **96 ms Flush Timeout**. No audio packets arrived.

NS2 Audio Bridge temporarily routes the existing Bluetooth adapter through a local USB/IP connection. It replaces that one option in the matching request with a **672-byte MTU**, keeping the packet length unchanged. In our test on the same hardware, Switch 2 accepted the revised request and began sending game audio. Windows still decodes and mixes the sound. Closing the app restores normal Bluetooth.

## Installation and first connection

You need Windows 11 x64, administrator access and one compatible USB Bluetooth adapter. Built-in adapters connected internally over USB can work. Bluetooth devices disconnect briefly when switching.

1. Install [usbipd-win 5.3.0](https://github.com/dorssel/usbipd-win/releases/tag/v5.3.0) and [usbip-win2 0.9.8.1](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1). Use the x64 installers and default folders. Restart if prompted.
2. Extract the entire ZIP. Run **NS2AudioBridge.exe** and open **Setup**. If the checks pass, skip to step 5.
3. To pair, open **Settings → Bluetooth & devices → Add device → Bluetooth** in Windows. On Switch 2, go to **System Settings → Bluetooth Audio** and select this PC. Keep the entry even if the first connection fails.
4. In **Setup**, select **Find console** and confirm pairing. If already paired, select **Check again**. If prompted, wait for the console to disconnect, then select **Enable audio source**.
5. Select **Done → Start receiving** and approve the administrator prompt. If the app is still waiting, select the saved PC on Switch 2.

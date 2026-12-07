# NS2 Audio Bridge

[简体中文](README.zh-CN.md) · [Download v0.2.0 preview for Windows x64](https://github.com/AsashioS/NS2-Audio-Bridge/releases/download/v0.2.0/NS2-Audio-Bridge-v0.2.0-win-x64.zip)

Hear Nintendo Switch 2 and PC audio together through the same headphones or speakers.

## How it works

The app temporarily routes your PC’s Bluetooth adapter through a local USB/IP connection. When it detects the A2DP configuration that Switch 2 rejected in testing, it replaces the 96 ms Flush Timeout with a 672-byte MTU. Windows receives, decodes and mixes the audio. Closing the app restores normal Bluetooth.

## Installation and first connection

You need Windows 11 x64, administrator access and one compatible USB Bluetooth adapter. Built-in adapters connected internally over USB can work. Bluetooth devices disconnect briefly when switching.

1. Install [usbipd-win 5.3.0](https://github.com/dorssel/usbipd-win/releases/tag/v5.3.0) and [usbip-win2 0.9.8.1](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1). Use the x64 installers and default folders. Restart if prompted.
2. Extract the entire ZIP. Run **NS2AudioBridge.exe** and open **Setup**. If the checks pass, skip to step 5.
3. To pair, open **Settings → Bluetooth & devices → Add device → Bluetooth** in Windows. On Switch 2, go to **System Settings → Bluetooth Audio** and select this PC. Keep the entry even if the first connection fails.
4. In **Setup**, select **Find console** and confirm pairing. If already paired, select **Check again**. If prompted, wait for the console to disconnect, then select **Enable audio source**.
5. Select **Done → Start receiving** and approve the administrator prompt. If the app is still waiting, select the saved PC on Switch 2.

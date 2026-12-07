# NS2 Audio Bridge

[English](README.md) · [下载 Windows x64 预览版 v0.2.0](https://github.com/AsashioS/NS2-Audio-Bridge/releases/download/v0.2.0/NS2-Audio-Bridge-v0.2.0-win-x64.zip)

用同一副耳机或同一组扬声器，同时听到 Nintendo Switch 2 的游戏声和电脑声音。

## 工作原理

**为什么初代 Switch 能用的接收软件解决不了这个问题？** 用初代 Switch 时，在电脑上打开 Bluetooth Audio Receiver 这类软件就能接收游戏声。软件通过 [Windows 音频接收接口](https://learn.microsoft.com/zh-cn/uwp/api/windows.media.audio.audioplaybackconnection)请求建立连接，具体的 A2DP 协商由系统完成。这个接口没有提供修改媒体通道参数的选项。

**抓包显示，连接失败发生在配置音频传输通道时。** 此时 Switch 2 已完成配对，也接受了 48 kHz SBC 编码。随后，Windows 发出的 L2CAP 媒体通道配置请求中包含 **96 毫秒的 Flush Timeout**。Switch 2 拒绝了这条请求，电脑没收到任何音频包。

NS2 Audio Bridge 通过本机 USB/IP 临时接入现有蓝牙适配器。匹配到这条请求时，程序只把上述选项等长替换为 **672 字节的 MTU**。在同一套硬件上复测时，Switch 2 接受了修改后的请求，开始发送游戏音频。解码和混音仍由 Windows 完成，关闭程序后蓝牙恢复正常。

## 安装与首次连接

需要 Windows 11 x64、管理员权限和一个兼容的 USB 蓝牙适配器。通过机内 USB 总线连接的内置蓝牙也可能适用。切换时蓝牙外设会短暂断开。

1. 安装 [usbipd-win 5.3.0](https://github.com/dorssel/usbipd-win/releases/tag/v5.3.0) 和 [usbip-win2 0.9.8.1](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1)。选择 x64 安装程序，保留默认路径，按提示重启。
2. 完整解压 ZIP，运行 **NS2AudioBridge.exe**，打开 **Setup**。如果检查通过，直接跳到第 5 步。
3. 首次配对时，在 Windows 打开「设置 → 蓝牙和设备 → 添加设备 → 蓝牙」。在 Switch 2 的「设置 → 蓝牙音频」中选择这台电脑。即使首次连接失败，也请保留电脑条目。
4. 在 **Setup** 中点击 **Find console** 并确认配对。已配对则点 **Check again**。若提示缺少音源，等主机断开后点击 **Enable audio source**。
5. 依次点击 **Done → Start receiving**，确认管理员提示。若程序仍在等待连接，请在 Switch 2 上选择已保存的电脑。

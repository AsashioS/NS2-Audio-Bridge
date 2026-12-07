# NS2 Audio Bridge

[English](README.md) · 简体中文

让 Windows 11 电脑通过现有蓝牙适配器接收 Nintendo Switch 2 的游戏声音，
用同一副耳机或同一组扬声器同时听到游戏和电脑的声音。

**开发预览版**　现已提供 Windows 桌面应用、本机转发引擎、音频辅助程序及离线测试源码。
实机使用需要预先配置兼容的蓝牙适配器和 USB/IP 驱动，并完成主机配对和音源启用。
目前没有通用安装包。详见[开发与硬件要求](DEVELOPMENT.md)。

## 为什么需要这个工具

在已验证的连接中，配对和音频编码协商都已成功。随后，Windows 配置 L2CAP
媒体通道时发出了包含 96 毫秒 Flush Timeout 的请求，主机拒绝了它。
把这一项等长替换为 672 字节的 MTU 后，通道成功打开，Windows 开始接收 SBC 音频。
这一结果适用于已验证的协商过程，其他连接故障仍需单独判断。

| L2CAP 配置项 | 传输字节 |
| --- | --- |
| 原始 Flush Timeout | `02 02 60 00` |
| 替换后的 MTU | `01 02 A0 02` |

[`Ns2MediaPolicy`](src/Bridge.Protocol/Ns2MediaPolicy.cs) 跟踪选定主机的加密连接、
AVDTP 信令、编码协商和媒体通道编号。只有完整匹配时才修改一次配置请求，
保持包长不变。无法识别的协商会原样通过。这个模块不解码音频、不开网络端口，
也不把设备地址写入磁盘。

## 运行离线测试

安装 .NET 10 SDK 后，在仓库根目录执行以下命令。

```sh
dotnet run --project tests/Bridge.Protocol.Tests -c Release
dotnet run --project tests/Bridge.Transport.Tests -c Release
```

测试在内存中生成模拟 HCI 数据，覆盖双方分别发起连接、分片与合并传输、
断开、句柄复用和其他设备流量。无需蓝牙硬件、管理员权限或抓包文件。

## Windows 应用

1. 保留一台已配对的主机，点击「开始接收」，确认 Windows 管理员权限提示。
2. 通过临时的本机 USB/IP 通道接入原有蓝牙适配器。切换时蓝牙外设可能短暂断开。
3. 由 Windows 的 `AudioPlaybackConnection` 接收游戏音频，与电脑声音混合后从当前设备播放。
4. 最小化到托盘可继续收听。点击「停止接收」或关闭窗口，等待程序恢复常规蓝牙。

本项目使用了 [WPods](https://github.com/FPNDev/wpods)、
[usbipd-win](https://github.com/dorssel/usbipd-win) 和
[usbip-win2](https://github.com/vadimgrn/usbip-win2)。离线测试可独立运行。

## 反馈问题

请说明连接进行到哪一步、预期行为和实际结果。发布前请去掉个人信息、蓝牙地址、
设备名称及本机路径。请勿公开原始抓包或配对数据。

本项目独立开发，与任天堂及微软无关联。

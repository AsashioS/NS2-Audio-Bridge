# NS2 Audio Bridge

[English](README.md) · 简体中文 · [下载 Windows x64 预览版 v0.2.0](https://github.com/AsashioS/NS2-Audio-Bridge/releases/download/v0.2.0/NS2-Audio-Bridge-v0.2.0-win-x64.zip)

用一副耳机或一组扬声器，同时听到 Nintendo Switch 2 的游戏声音和电脑声音。主机通过蓝牙发送音频，Windows 使用电脑现有的蓝牙适配器接收、解码并混音。

**v0.2.0 是兼容性预览版。** 程序使用英文界面，压缩包内含 .NET 桌面运行时。无需自己编译、抓包或填写机器配置。两个 USB/IP 驱动需单独下载安装。

## 使用前

- 需要 Windows 11 x64、管理员权限和一个启用的 USB 蓝牙控制器。很多笔记本的内置蓝牙也使用机内 USB 总线。
- 支持检测独立蓝牙设备和只有蓝牙功能的 USB 复合设备。程序会拒绝同时带有其他功能的设备、无法唯一识别的控制器和已有的 USB/IP 共享。不同硬件及驱动组合仍需验证。
- 启动和停止时蓝牙外设会短暂断开。先保存工作、暂停播放、结束通话，确保有内置或有线输入设备可用。切换被中断时可能需要重启电脑或重新配对外设。
- 目前支持一台已配对的 Switch 2。长时间运行和休眠唤醒测试有限，建议电脑休眠前停止接收。

## 第一次使用

1. 从[发布页](https://github.com/AsashioS/NS2-Audio-Bridge/releases/tag/v0.2.0)下载 ZIP 及 SHA-256 校验文件。预览版未做代码签名。校验并确认来源可信后，如 Windows 标记了下载的脚本，可在 ZIP 的「属性」中选择「解除锁定」，然后完整解压。请保留整个目录。
2. 从上游发布页安装 [usbipd-win 5.3.0](https://github.com/dorssel/usbipd-win/releases/tag/v5.3.0) 和 [usbip-win2 0.9.8.1](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1)。选择 x64 安装程序，保留默认路径。若安装程序提示重启，请先完成重启。
3. 打开 **NS2AudioBridge.exe → Setup**。如果显示检查通过，点击 **Done**。否则按提示继续。
4. 首次配对时，在电脑打开「设置 → 蓝牙和设备 → 添加设备 → 蓝牙」。在主机打开「设置 → 蓝牙音频」，注册设备并选择这台电脑。首次出现无法连接的提示时，先保留电脑条目。
5. 在 **Setup** 中点 **Find console**。查找期间可从主机再选一次这台电脑。仅确认刚操作的主机，按需核对 Windows 配对提示。若已配对，点 **Check again** 重新检测即可。
6. 如果提示缺少音源，等主机断开后点 **Enable audio source**，确认 Windows 管理员提示。此操作会为这台主机启用系统自带的蓝牙音频服务。检查通过后点 **Done**。

## 日常使用

唤醒主机，点击 **Start receiving** 并确认管理员提示。显示 **Switch 2 connected** 后即可播放。若停在 **Waiting for Switch 2**，从主机「蓝牙音频」中选择已保存的电脑，必要时点 **Retry**。

在 Windows 中选择声音输出。最小化到托盘可以继续收听。点 **Stop receiving** 或关闭窗口，等待蓝牙恢复后再启动下一次连接。

## 常见问题

| 现象 | 处理方法 |
| --- | --- |
| 设置检查无法运行 | 确认已完整解压。Windows PowerShell 5.1 需要能够运行本地脚本，请遵守组织的电脑管理策略。 |
| 找不到主机 | 保持主机蓝牙音频页面亮屏，在 **Find console** 查找时选择电脑。Windows 需要能识别主机的标准名称。 |
| 蓝牙适配器被占用 | 退出其他 USB/IP 客户端，解除其他 USB 共享，暂停蓝牙音频或通话。 |
| 已连接但没有声音 | 检查 Windows 默认输出、游戏音量和音量合成器。耳机离线时在 Windows 中重新连接。 |
| 提示无法确认恢复 | 在设备管理器中检查蓝牙适配器。若持续不可用，重启 Windows。 |

## 原理与验证范围

程序保留 Windows 蓝牙协议栈，通过本机 USB/IP 临时接入蓝牙控制器。运行期间会阻止外部访问会话服务的 TCP 43240 端口。如果已有空闲的 usbipd 服务正在运行，程序会暂时停止它，退出后再启动。已安装的驱动、配对和已启用的音源会保留。

在已验证的连接中，主机拒绝了带有 96 毫秒 Flush Timeout 的媒体通道配置。[协议模块](src/Bridge.Protocol/Ns2MediaPolicy.cs) 跟踪所选主机的加密连接与 AVDTP 协商，仅将匹配的选项 `02 02 60 00` 等长替换为 672 字节 MTU `01 02 A0 02`。音频仍由 Windows 解码和混音。

预览版已在一台电脑和已配对的主机上验证游戏声音、蓝牙耳机、键盘输入和正常退出恢复。尚未在全新电脑上走完首次配对与音源启用的完整流程。

[构建、测试与第三方说明](DEVELOPMENT.md) · [反馈问题](https://github.com/AsashioS/NS2-Audio-Bridge/issues)

反馈时请去掉个人姓名、设备地址和本机路径，不要公开原始抓包或配对信息。本项目独立开发，与任天堂及微软无关联。

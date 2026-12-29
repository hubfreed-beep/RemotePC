# RemotePC

在另一台 Windows 电脑或 Android 电视上玩游戏、连接桌面。游戏在主机上运行，Sunshine 负责采集和编码，Moonlight 负责播放画面、声音并回传操作。

**[下载首版 v1.3.0](https://github.com/hubfreed-beep/RemotePC/releases/tag/v1.3.0)** · [Windows 指南](docs/Windows.md) · [电视版指南](docs/电视版快速开始.txt) · [主机与网络排查](docs/Sunshine.md)

| 设备 | 下载 | 用法 |
| --- | --- | --- |
| Windows x64 主机和控制端 | [RemotePC 1.3.0 ZIP](https://github.com/hubfreed-beep/RemotePC/releases/download/v1.3.0/RemotePC-1.3.0-Windows-x64.zip) | 完整解压，运行 `RemotePC.exe`。控制端无需另装 .NET |
| Android TV | [RemotePC TV 1.1.0 APK](https://github.com/hubfreed-beep/RemotePC/releases/download/v1.3.0/RemotePC-TV-1.1.0.apk) | 安装在允许本地安装 APK 的电视上，使用遥控器或手柄操作 |

从发布页下载 [SHA256SUMS.txt](https://github.com/hubfreed-beep/RemotePC/releases/download/v1.3.0/SHA256SUMS.txt)。在 PowerShell 中运行 `Get-FileHash .\RemotePC-1.3.0-Windows-x64.zip`，核对相应文件的 SHA-256。校验其他文件时替换文件名即可。

## 首次连接

1. **准备游戏主机。** 在连接显示器的 Windows 11 x64 电脑上打开「主机设置」，安装并启动 Sunshine。已安装时点「刷新」。在主机的 [Sunshine 管理页](https://localhost:47990/) 创建独立的管理账号，保留 `Desktop` 应用。
2. **添加电脑。** 让设备连接同一可信局域网或专用 VPN。在主机运行 `ipconfig` 查看 IPv4 地址。Windows 控制端点「＋ 添加 / 管理」，输入名称和地址。电视端可以在「我的电脑」选择已发现的主机，或点「＋ 添加 IP」。
3. **配对并串流。** Windows 点「首次配对」，电视选择未配对的主机。在主机 Sunshine 的 PIN 页面输入本次显示的数字，只批准自己发起的请求。Windows 点「连接桌面」，电视在应用列表中选择 `Desktop`。

建议先试 1080p、60 FPS。Windows 串流窗口中按 `Ctrl + Alt + Shift + S` 查看性能，按 `Ctrl + Alt + Shift + Q` 断开并保留远端应用。

## Windows 控制端

为每台电脑分别保存分辨率、帧率、码率和解码设置。不开启游戏串流也可以用置顶小窗查看主屏、GPU、CPU 和内存状态。选用「保持指定分辨率」后，停止预览时主机会尝试还原显示模式。

![Windows 控制端的电脑选择、串流设置与预览区](docs/images/windows.png)

> **预览共享默认关闭。** 开启后，所有在 Sunshine 已配对且启用的设备都能查看主屏和硬件读数，也能临时调整主屏分辨率。普通串流无需开启共享。请勿将管理页或预览端口直接暴露到公网，也不要上传配对目录。

## Android TV

电视端支持多台电脑切换、四档画质预设和手柄测试，画质预设在所有主机间共用。电视需要独立配对，无需开启 Windows 预览共享。可用分辨率和帧率取决于显示器、解码器、主机和网络。

![电视首页的电脑列表、电视能力和画质预设](docs/images/android-tv.png)

## 从源码构建

**Windows** 使用 Windows x64、PowerShell 7 和 .NET 8 SDK。在仓库根目录运行以下命令。首次发布需联网还原依赖和下载第三方组件，输出位于 `dist`。

```powershell
.\scripts\Publish.ps1 -Versioned
```

在已解锁的 Windows 桌面运行集成测试和界面测试。集成测试在本机回环连接中验证预览，不保存真实桌面画面。界面测试将渲染结果写入测试项目的 `bin` 目录。

```powershell
dotnet run --project tests/RemotePC.Tests -c Release --self-contained
dotnet run --project tests/RemotePC.UI.Tests -c Release --self-contained
```

**Android TV** 可直接下载 [1.1.0 完整源码](https://github.com/hubfreed-beep/RemotePC/releases/download/v1.3.0/RemotePC-TV-1.1.0-source.zip)。仓库中的 `src/RemotePCTV` 存放相对上游的改动，使用 `Prepare.ps1` 展开完整工程。详见 [电视版构建说明](https://github.com/hubfreed-beep/RemotePC/blob/v1.3.0/src/RemotePCTV/BUILD-TV.md)。

## 上游与许可

Windows 版调用独立的 [Moonlight PC 6.2.0](https://github.com/moonlight-stream/moonlight-qt/releases/tag/v6.2.0) 和 [Sunshine 2026.914.233613](https://github.com/SunshineStream/Sunshine/releases/tag/v2026.914.233613)。安装包内的 `Moonlight`、`Sunshine` 和 `licenses` 目录随附对应许可证、源码资料和第三方声明。

RemotePC TV 是基于 [Moonlight Android 12.2](https://github.com/moonlight-stream/moonlight-android/releases/tag/v12.2) 的非官方客户端，按 [GNU GPL 第 3 版](https://github.com/hubfreed-beep/RemotePC/blob/v1.3.0/src/RemotePCTV/LICENSE.txt) 分发。

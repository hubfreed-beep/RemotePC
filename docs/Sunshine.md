# Windows 游戏主机设置 · RemotePC 1.3.0

把运行游戏的电脑当作主机，把手边用来操作的电脑当作客户端。游戏在主机上运行。Sunshine 采集桌面并编码，Moonlight 解码画面、播放声音，把键鼠和手柄操作传回去。RemotePC 的小窗单独提供预览和传感器数据。**玩游戏时请进入串流窗口。**

## 第一次连接

1. **主机**　接好显示器。在台式机上优先将显示线接到游戏独显。使用随包安装程序，或在 [Sunshine 官方发布页](https://github.com/SunshineStream/Sunshine/releases/latest) 下载 `Sunshine-Windows-AMD64-installer.msi` 安装包。已安装的主机直接检查 Windows 服务里的 `SunshineService` 是否正在运行。不要同时再启动一份 Sunshine。需要切换安装包类型时先备份配置，参阅[官方 Windows 安装指南](https://docs.lizardbyte.dev/projects/sunshine/latest/md_docs_2getting__started.html#windows)。
2. **主机**　在本机打开 [Sunshine 管理页](https://localhost:47990/)，首次使用时设置独立的管理员密码。默认使用自签名证书，核对访问的是主机上的 `localhost` 和正确端口。保留名为 `Desktop` 的桌面应用。已更改端口的电脑以 Sunshine 日志为准。
3. **主机**　在 RemotePC 启用分辨率匹配。确认后会备份并更新本机的 `sunshine.conf`，Windows 可能要求管理权限。先结束当前串流，再打开 `services.msc`，右击 `SunshineService` 选择“重新启动”。这会中断现有串流，无需重启整台电脑。此时不要同时在浏览器中保存另一份配置。
4. **客户端**　输入主机在同一个局域网或专用 VPN 内的 IPv4 地址，点击「首次配对」。**在主机的「主机设置」点「输入 PIN」，在 Sunshine 填入随包 Moonlight 显示的 4 位数字**，给这台客户端起名并确认。只批准自己刚发起的请求。通过本工具配对一次后即可直接连接桌面。详见[官方配对流程](https://docs.lizardbyte.dev/projects/sunshine/latest/md_docs_2getting__started.html#usage)。
5. **客户端**　先用 1920 × 1080、60 FPS、25 Mbps 和自动选择编码格式试连 `Desktop`。在串流窗口里正常登录 Windows，然后启动游戏。若首选硬解码无法启动，先将格式改为 H.264，必要时关闭强制硬解码进行排查。游戏是否接受远程输入取决于其自身策略和驱动支持。
6. **需要小窗时**　先核对 Sunshine 的设备列表。在游戏电脑的「主机设置」选择监听地址，手动点「开启预览共享」，阅读权限提示。开启新版共享后，**所有已配对且启用的设备都能查看主屏和硬件读数，也能临时调整主屏支持的分辨率**。保持 RemotePC 运行。在控制电脑用同一地址点「桌面小窗」。小窗沿用桌面配对，每秒约 2 帧，不用先启动游戏串流。

## 主机启动和权限

已安装 Sunshine，且当前 Windows 用户曾在 1.1 或更高版本开启配对预览时，双击 RemotePC.exe 会弹出 Windows 管理员请求。请用同一 Windows 用户确认 UAC。取消后只打开普通窗口，不自动共享。可在「主机设置」点「以管理员身份重启」重试。管理员窗口仅用于主机，控制端以普通权限运行。此启动流程不会更改系统设置。

- `--host` 打开主机模式。`--client` 打开普通客户端，不请求管理员权限。
- `--start-host` 尝试恢复已授权的共享。仅当此前已同意开启配对预览、未点「停止共享」且保存的 IP 可用时，确认 UAC 后才会恢复。

## 小窗连接排查

新版预览通过双向 TLS 验证配对身份。控制端核对主机证书，主机对每次请求检查本地配对记录。双方的私钥只在各自电脑上加载。**不要复制、上传或共享下列配置目录，也不要为了排查问题开放所有人的读取权限。**

| 现象 | 优先检查 |
| --- | --- |
| 提示找不到桌面配对 | 确认使用配对时的主机 IP 和 Windows 用户。通过 RemotePC 的「首次配对」调用随包便携版 Moonlight。控制端需要能读取 `%LOCALAPPDATA%\RemotePC\Moonlight` 下的配对资料。单独安装的 Moonlight 配置不会自动沿用。 |
| 主机无法开启预览共享 | 若无法读取 Sunshine 配对文件，在「主机设置」点「以管理员身份重启」，确认后再开启共享。无需更改目录权限。确认运行 RemotePC 的主机用户能读取安装目录下的 `config\credentials` 和 `config\sunshine_state.json`。预览仅支持标准本地路径，默认配置目录为 `C:\Program Files\Sunshine\config`。改过证书、密钥或授权文件路径时，请核对配置。 |
| 验证失败或设备未获授权 | 核对两端系统日期、时间和主机 IP，检查 Sunshine 中的设备是否仍已配对且启用。以主机本地授权文件的最新记录为准。 |
| 桌面可连接，小窗一直重连 | 主机登录后确认 RemotePC 正在运行、共享已开启、监听地址与客户端输入一致。检查主机防火墙是否允许可信客户端访问 TCP 49365。 |
| 只有读数，没有画面 | 主机预览只采集已登录用户可访问的主屏。锁屏、UAC 安全桌面、独占全屏和受保护内容可能没有预览。多屏时 Sunshine 选择的屏幕可以与预览不同。 |

**升级与撤销**　新版控制端仍可对旧版主机自动使用同一用户、同一地址下验证并保存的预览授权。要为新设备开启预览，请先升级主机。主机从 1.0 升级后须由本人重新点击「开启预览共享」，旧的登录启动快捷方式不会自行扩大授权范围。在 Sunshine 禁用设备或取消配对后，新的授权文件写入本机即可阻止该设备继续获取预览。若需立即停止所有预览，在主机点「停止共享」或退出 RemotePC。

## 保持指定分辨率

客户端的「保持指定分辨率」**默认关闭，按主机 IP 记忆**。关闭时沿用 Sunshine 的串流分辨率匹配逻辑。只看预览不会切换主屏，选了 1080p 仍看到主屏 4K 属正常情况。「主屏」显示游戏电脑的实时分辨率。预览图最大 768 × 432，每秒约 2 张。

需要在串流前后都保持同一分辨率时，请按以下顺序操作。

1. **确认主机授权。** 两端都使用 RemotePC 1.2 或更高版本。旧版共享授权仍为只读。若主机沿用旧授权，先停止共享，再手动点击「开启预览共享」。同一时间只有一个预览会话可以控制主屏分辨率。切换控制设备前，请先在原设备关闭开关或停止预览。
2. **先预览，再串流。** 在客户端选择目标分辨率，打开「保持指定分辨率」，点「开启预览」或「桌面小窗」。确认主屏已切换，再点「连接桌面」。断开串流后，只要预览继续运行，主屏就会保持指定分辨率。
3. **恢复原分辨率。** 关闭开关、点「停止预览」或退出客户端。仅关闭浮窗时，主窗口仍在预览。预览网络中断约 12 秒后，主机会自动释放控制并尝试恢复原分辨率。

此功能不支持 Windows 远程桌面（RDP）会话。请在「主机设置」确认当前会话为「本地控制台」。主屏未激活或不支持目标分辨率时不会强制切换。主机睡眠或更换显示器后若恢复失败，请在 Windows 显示设置中手动还原。

## 验证分辨率和首次开机

**分辨率有三个位置需要核对。** 先看客户端选择的串流尺寸，再在串流中的主机“设置 → 系统 → 显示”查看桌面分辨率，最后检查游戏内部的渲染分辨率和渲染比例。建议先用无边框窗口模式。独占全屏的游戏可能再次切换桌面模式。

1. 记下主机原始桌面分辨率。选择主屏支持的另一档连接，在打开游戏前确认主机桌面已切换。多屏用户还需核对 Sunshine 的 `output_name` 所指屏幕及其可用模式。自定义的 `dd_mode_remapping` 和旧的显示切换脚本也可能覆盖请求。
2. 保存游戏进度，在 Moonlight 中按 `Ctrl + Alt + Shift + Q` 断开。若未使用「保持指定分辨率」，最后一个串流客户端断开约 3 秒后，Sunshine 会尝试恢复主机原来的显示设置。某些全屏游戏可能在切换时最小化，网络中断也会触发还原。若预览仍在保持指定分辨率，请再点「停止预览」并检查主屏是否恢复。
3. 离开主机前做一次冷启动测试。先确认 Windows 服务设为“自动”，网络能在登录前连通，电脑不会在需要远控的时段睡眠。启动后等 Windows 服务和显卡驱动就绪，用已配对的客户端串流 `Desktop` 并正常登录。若锁屏阶段未能换分辨率，进入桌面后断开并重连一次，再核对模式。遇到固件或磁盘解锁提示时，Windows 服务尚未启动，需要先在现场完成验证。请保留 Windows 登录保护。
4. 小窗预览需要主机用户登录后运行 RemotePC 并开启共享。仅仅启动 Sunshine 不会开启小窗共享。无人值守前分别验证游戏串流和小窗连接。

| 现象 | 优先检查 |
| --- | --- |
| 开机后只有低分辨率，关显示器就黑屏 | 检查显示器通电、输入源和线缆。部分显示器断电会从 Windows 中消失。无实体屏时可将支持目标分辨率和刷新率的 HDMI 或 DP 显示模拟器接到独显。软件无法为不存在的显示设备生成任意物理模式。 |
| 用过 Windows 远程桌面后黑屏，游戏打不开 | 先断开 RDP，再从 Moonlight 的 `Desktop` 登录 Windows 控制台，或在主机本地登录，最后重连串流。不要同时用 RDP 和 Moonlight 操作同一桌面。参阅 [Moonlight 兼容性与黑屏排查](https://github.com/moonlight-stream/moonlight-docs/wiki/Troubleshooting)。 |
| 主机桌面没有切换，但串流尺寸已变 | 确认修改后已重启服务。RemotePC 会为 Moonlight 传入 `--game-optimization`。单独使用 Moonlight 时也要勾选“优化游戏设置”。若显示器只支持部分组合，先试常见的 1080p 模式，或恢复原配置，仅缩放串流。 |
| 主机切换后恢复失败 | 先确保所有客户端已断开并关闭独占全屏游戏。接回原来的屏幕，在主机的 Windows 显示设置里手动选择原模式。再按下文恢复配置。 |

## 区分游戏渲染、编码和网络卡顿

- **主机游戏渲染**　在任务管理器的“进程”页显示“GPU 引擎”列，检查游戏是否运行在预期显卡的 3D 引擎上。双显卡电脑可在 Windows“设置 → 系统 → 显示 → 图形”中为游戏本体选择高性能 GPU 并重启游戏。若主机本地也慢，先降低游戏画质或限制游戏帧率，留出采集资源。
- **主机视频编码**　连接后让场景持续运动。查看任务管理器“性能 → GPU”中的“Video Encode”，再去 Sunshine 的“故障排除”检查本次会话日志中的编码器。NVIDIA 对应 NVENC，Intel 对应 Quick Sync，AMD 对应 AMF。自动模式会按可用性选择，实际可能回退到软件编码。主机有独显、静态画面下编码负载为零或日志中出现某次探测记录，都不足以单独确认本次会话使用的编码器。参考 [Sunshine 的 GPU 采集说明](https://docs.lizardbyte.dev/projects/sunshine/latest/md_docs_2getting__started.html#considerations)。
- **客户端解码与网络**　按 `Ctrl + Alt + Shift + S` 查看 [Moonlight 统计数据](https://github.com/moonlight-stream/moonlight-docs/wiki/Frequently-Asked-Questions#how-can-i-see-on-screen-statistics-about-my-streaming-performance)。网络丢帧或延迟尖峰增多时先接网线，或把码率降到 12–15 Mbps 测试。解码耗时过高时先试 H.264 硬解码和 1080p。60 FPS 的单帧时间约 16.7 毫秒。连接稳定后再分别提高分辨率、码率或帧率，每次只改一项。

## 自动匹配改动和撤销

分辨率配置支持 Sunshine 2025.628.4510 及更新的兼容安装版。单次配对预览以随包的 Sunshine 2026.914.233613 配对文件格式为准。检测读取安装目录下的 `config\sunshine.conf`，默认在 `C:\Program Files\Sunshine`。使用自定义启动参数指定其他配置文件时，请在 Sunshine 中手动核对实际生效的配置。

| 设置 | 推荐值 | 对主机的影响 |
| --- | --- | --- |
| `dd_configuration_option` | `ensure_active` | 尝试激活所选屏幕，保留其他显示器。 |
| `dd_resolution_option` | `auto` | 请求主机桌面匹配客户端分辨率。 |
| `dd_refresh_rate_option`、`dd_hdr_option` | `disabled` | 不另行请求改变刷新率和 HDR 状态。Windows 在切换分辨率时仍可能自行选择可用刷新率。 |
| `dd_config_revert_on_disconnect`、`dd_config_revert_delay` | `enabled`、`3000` | 最后一台串流客户端断开约 3 秒后，Sunshine 尝试恢复串流前的显示配置。预览仍在保持指定分辨率时以预览为准。 |
| `encoder` | 只注释掉 `software` | 解除强制 CPU 编码，已有硬件编码器偏好会保留。 |

以上策略依据 [Sunshine 显示配置](https://docs.lizardbyte.dev/projects/sunshine/latest/md_docs_2configuration.html#dd_resolution_option) 和 [编码器选项](https://docs.lizardbyte.dev/projects/sunshine/latest/md_docs_2configuration.html#encoder)。应用时原文件保存在同目录的 `sunshine.conf.remotepc.bak`。需要撤销时先结束串流，在主机选择还原备份，再重启 Sunshine 服务。还原会将备份放回原位。如果期间另行修改过配置，程序会拒绝覆盖，请先另存两份文件，再逐项对照上表手动恢复，保留其他新设置。

## 外网和隐私

只连接自己管理或已获授权的主机。优先在同一局域网完成首次配对，外网建议使用 [Moonlight 指南中的专用 VPN 方案](https://github.com/moonlight-stream/moonlight-docs/wiki/Setup-Guide#tailscale)，例如在两台电脑上加入同一受控的 Tailscale 网络并核对是否直连。使用 VPN 时，预览也要在相应网卡地址上启动。防火墙只对可信客户端放行所需程序或预览 TCP 49365。不要将管理页、预览端口或 RDP 直接映射到互联网。请妥善保管已配对的客户端，结束使用后可停止预览，并在 Sunshine 管理页撤销不再使用的设备。

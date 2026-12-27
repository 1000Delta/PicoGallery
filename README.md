# PicoGallery

[![Windows build](https://github.com/1000Delta/PicoGallery/actions/workflows/build.yml/badge.svg)](https://github.com/1000Delta/PicoGallery/actions/workflows/build.yml)
[![下载](https://img.shields.io/github/v/release/1000Delta/PicoGallery?label=Windows%20x64)](https://github.com/1000Delta/PicoGallery/releases/latest)

PicoGallery 是一款 Windows 桌面相册。通过 USB 或无线 ADB 连接 PICO 头显，在电脑上浏览截图、播放录屏和下载原件。头显无需安装应用。

媒体按需读取，列表每 5 秒刷新一次。图片支持左右键切换，录屏支持拖动进度。可以为多台头显命名、切换和暂停自动重连。

- **拷贝截图**：点击缩略图右下角的双页图标，或在详情里点击「拷贝图片」。原尺寸图片会进入 Windows 剪贴板，可用 Ctrl+V 粘贴，无需先下载。
- **删除截图**：点击缩略图右上角的垃圾桶，或在详情里点击「删除」。确认后永久删除头显原件，电脑上已下载的副本不受影响。
- **下载原件**：截图和录屏都可以下载。录屏没有拷贝或删除按钮。

**[下载 PicoGallery.exe](https://github.com/1000Delta/PicoGallery/releases/latest/download/PicoGallery.exe)** · [发行记录](https://github.com/1000Delta/PicoGallery/releases) · [反馈问题](https://github.com/1000Delta/PicoGallery/issues)

## 快速开始

1. 在 Windows 10 或 11 x64 上安装 [Android SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools)。将包含 `adb.exe` 的目录加入 `PATH`。已通过 Android Studio 安装到默认位置的用户可跳过此步。
2. 从 Releases 下载单个 `PicoGallery.exe`。系统需有 [.NET Framework 4.8](https://dotnet.microsoft.com/download/dotnet-framework/net48) 和 [WebView2 Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。从 v0.1.0 升级时，请关闭旧版，将新 EXE 放入空目录，避免加载旧版组件。已保存的设备记录会保留。
3. 在头显开启开发者模式和 USB 调试，用数据线连接电脑，在头显内确认授权。
4. 双击 `PicoGallery.exe`。首次启动只有一台已授权的 PICO 在线时会自动选中。多台设备同时在线时，在右上角「设备管理」选择「添加并使用」。

应用不会自动复制整个相册。

## 无线连接

电脑与头显需在同一可信局域网。USB 连接并授权后，相册每隔约 5 秒检测无线 ADB 状态。「设备管理」可查看各台头显的状态。当前头显使用 USB 时，主界面也会提示下一步。

- **未开启**。点击「开启无线」，确认网络可信后才会开启端口。若未检测到局域网地址，请先让头显接入 Wi-Fi。
- **已开启，尚未连接**。点击「连接无线」，使用检测到的当前地址连接，无需重启 ADB。若未能识别端口，可手动填写连接地址。
- **已连接**。可以拔掉 USB 线，继续浏览相册。

点击「暂不提醒」可收起本次 USB 连接的提示，不影响设备管理中的操作。也可以展开「设备管理 → 添加无线设备」手动连接。

| 场景 | 操作 |
| --- | --- |
| 头显支持无线调试配对码 | 打开「使用配对码配对设备」，填写配对地址和六位码。连接地址取自无线调试主页，两个端口通常不同。点击「配对」。 |
| 已授权且知道地址 | 输入局域网 IPv4 或头显实际广播的 `.local` 主机名，点击「直接连接」。省略端口时使用 5555。 |

### 头显 IP 变了怎么办？

1. 打开「设备管理」，在原设备旁点「自动检测」。程序会优先读取已授权 USB 连接提供的无线地址，再尝试已保存的主机名和匹配该设备的 ADB mDNS 公告。发现的地址必须通过序列号校验。
2. 已知地址时点「修改地址」，填写例如 `192.168.1.20:5555` 或 `pico.local:5555`，再点「验证并连接」。成功后保留原设备名称并切换到该设备。使用主机名时会保留名称供下次解析。手动改回 IP 会清除主机名。
3. `pico.local` 只是示例。头显必须实际广播这个名称，应用内的重命名不会设置网络主机名。支持私有 IPv4 和单标签 `.local` 主机名。无线调试使用动态端口时，请以头显显示的连接端口为准。

检测只查询 ADB 服务或指定的主机名，不扫描整个网段。头显休眠、网络隔离、无线调试关闭或路由器阻止多播时可能检测不到。此时请唤醒头显，用 USB 重新连接或手动填写当前地址。
| 没有配对码入口 | 先用 USB 授权，点击设备旁的「开启无线」。确认 Wi-Fi 已连接后再拔线。 |

「开启无线」使用未加密的传统 ADB，端口为 5555。只在可信网络使用。退出相册或断开电脑连接不会关闭头显的调试端口。需要关闭时可在仍连接的电脑中执行 `adb -s <头显IP>:5555 usb`，或在头显关闭调试。详见 [ADB 连接说明](https://developer.android.com/tools/adb)。

## 设备和数据

- 同一序列号的 USB 和 Wi-Fi 连接合并显示，优先使用 Wi-Fi。选中的头显离线时不会自动切换到其他设备。
- 应用运行期间约每 5 秒检查在线状态。已保存无线地址的当前设备掉线后，约每 15 秒尝试重新发现并连接。通过 USB 确认无线 ADB 已关闭时会暂停无线重试，不会自动开启调试。
- 「暂停」停止自动重连。「断开」还会影响其他使用该无线 ADB 连接的工具。「移除」仅清除本机记录，不撤销头显授权。
- 设备名称、序列号、地址及选择状态保存在 `%LOCALAPPDATA%\PicoGallery\devices.json`。应用不保存配对码。内置媒体服务仅监听本机回环地址，关闭窗口后停止。
- 已在 PICO Space Pro 上验证。其他型号需支持 ADB，并使用以下目录和系统默认文件名。自定义文件名可能不会显示。

| 类型 | 头显路径 | 格式 |
| --- | --- | --- |
| 截图 | `/sdcard/DCIM/Screenshots/Screenshot_*` | JPEG、JPG、PNG |
| 录屏 | `/sdcard/DCIM/ScreenRecording/ScreenRecording_*` | MP4 |

如果列表为空，运行 `adb devices -l` 检查连接。出现 `unauthorized` 时在头显内确认授权，出现 `offline` 时唤醒设备并重新连接。反馈问题时请隐去设备序列号、IP 和配对码。

## 从源码构建

使用 Windows x64、[PowerShell 7](https://github.com/PowerShell/PowerShell/releases) 和 .NET Framework 4.8。首次构建会从 NuGet 下载指定版本的 WebView2 SDK，并校验 SHA-256。测试使用模拟设备，无需连接头显。

```powershell
git clone https://github.com/1000Delta/PicoGallery.git
cd PicoGallery
pwsh -NoProfile -File ./build.ps1 -Test -Package
```

- `dist/PicoGallery.exe` 为单文件程序，`dist/PicoGallery.exe.sha256` 为校验文件。用 `Get-FileHash .\dist\PicoGallery.exe` 核对 SHA-256。
- 两个 WebView2 托管程序集从内嵌资源加载。原生加载器和 DPI 配置首次使用时写入 `%LOCALAPPDATA%\PicoGallery\Runtime`，每次启动校验内容。无需手动管理同目录 DLL。
- `src/` 包含 WinForms 宿主与 ADB 设备管理代码，`assets/` 包含内嵌页面，`tests/` 包含设备管理测试。

## GitHub Actions

[构建工作流](.github/workflows/build.yml) 从 `VERSION` 读取版本号，在推送到 `main`、提交 PR 或手动触发时运行测试，上传 Windows x64 EXE 和校验文件。

[发布工作流](.github/workflows/release.yml) 只在推送版本标签时运行。它校验标签与 `VERSION` 一致，查找本仓库 `main` 上同一提交成功的构建，下载并验证产物后原样发布。PR 构建不能用于发布。缺少产物、版本不符或校验失败都会停止发布，不会重新编译。

将新版 `VERSION`、代码和 [版本说明](releases/) 一起提交到 `main`。例如 `VERSION` 为 `0.1.2` 时，说明文件为 `releases/v0.1.2.md`。用列表说明用户能看到的变化、修复和升级注意事项。发布工作流会追加下载说明、原始构建链接和 SHA-256。文件缺失或没有更新条目时会停止发布。

确认工作区干净且 HEAD 对应目标提交，然后执行以下命令。若构建产物过期，可在 `main` 仍指向该提交时手动运行构建，再重试发布。

```powershell
$sha = git rev-parse HEAD
$run = gh run list --workflow build.yml --branch main --commit $sha --limit 1 --json databaseId --jq '.[0].databaseId'
gh run watch $run --exit-status
if ($LASTEXITCODE) { throw 'Build failed' }
$tag = 'v' + (Get-Content VERSION -Raw).Trim()
git tag -a $tag $sha -m "PicoGallery $tag"
if (!$LASTEXITCODE) { git push origin "refs/tags/$tag" }
```

## 许可

PicoGallery 源码采用 [MIT 许可](LICENSE)。随程序分发的 Microsoft WebView2 SDK 组件保留其原始许可，完整条款可在相册底部的「MIT 许可与第三方声明」查看。

PicoGallery 是独立开发的第三方工具，与 PICO 官方无隶属关系。

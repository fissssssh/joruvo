# Joruvo

**在 Windows 上投屏 Android 设备，并用键盘鼠标直接操作。**

Joruvo 在桌面上显示手机画面，用电脑的键盘、鼠标操作设备：直控模式下左键就是触摸，右键返回、中键主页、滚轮滚动；需要自定义操作时，再用键位配置把键盘、鼠标映射为触摸、按键、文本、滚动与视角动作。

设备端复用官方 `scrcpy-server` 5.0.1：免 root，不在手机安装应用。Joruvo 只做输入映射：不读写其他进程的数据，不修改设备系统，不针对其他应用提供自动操作，也不加载外部脚本；键位宏只重放当前配置中定义的输入序列。

[下载最新版本](https://github.com/fissssssh/joruvo/releases) · [快速开始](#快速开始) · [核心能力](#核心能力) · [键位映射](docs/键位映射.md) · [使用场景](docs/使用场景.md) · [文档](#文档)

## 快速开始

1. **下载**：在 [GitHub Releases](https://github.com/fissssssh/joruvo/releases) 下载 `Joruvo-<版本>-setup.exe`（安装包）或 `Joruvo-<版本>-win-x64.zip`（免安装，解压后运行 `Joruvo.exe`）。
2. **准备手机**：用支持数据传输的 USB 线连接手机；在开发者选项中开启“USB 调试”（部分机型还需开启“USB 调试（安全设置）”），解锁手机并在授权弹窗中允许本机调试。
3. **启动并连接**：启动 `Joruvo.exe`。在**设备管理器**中选择状态为“已连接”的设备，点击**开始投屏**、按 `Enter` 或双击设备，打开投屏窗口。
4. **进入键位映射**：在投屏窗口按 `F3` → **键位映射** → **键位配置文件**选择 JSON，保存后立即切换；或按 `Ctrl+Shift+E` 打开投屏内联编辑器。不选择配置或关闭“启用键位映射”时为**直控**。

未加载键位配置时，直控可以直接使用：

- 左键点击、长按与拖动，滚轮滚动；右键 BACK、中键 HOME、X1 多任务、X2 通知栏；键盘按 Android 键码输入。
- `Ctrl+C` / `Ctrl+X` 复制或剪切设备内容，`Ctrl+V` 粘贴本机剪贴板。
- 键位映射激活时，只保留左键与滚轮作为触摸回退，其余输入由配置消费。详见 [键位映射](docs/键位映射.md)。

| 项 | 要求 |
|---|---|
| 系统 | Windows 10 / 11，x64 |
| 运行时 | 发布包为自包含单文件，不需要预装 .NET；从源码构建需要 .NET 10 SDK |
| 手机 | Android 5.0 及以上；开启 USB 调试；部分机型还需开启“USB 调试（安全设置）”；音频转发需要 Android 11+ |

启动时若缺少 adb、FFmpeg 或 scrcpy-server，会自动下载缺失项（三项合计约 90 MB）到 `%LOCALAPPDATA%\Joruvo\deps`，默认国内镜像优先、失败回退官方源；下载源可在“运行依赖”对话框底部切换，也可从设备管理器底部的“依赖…”打开该对话框。离线准备见 [依赖与发布](docs/依赖与发布.md)。

> 发布包与安装包未签名，Windows SmartScreen 可能给出提示。

## 核心能力

- **画面与呈现**：H.264 / H.265 / AV1 解码，D3D11VA 硬解与软解回退；默认交换链（`swapchain`）呈现，可切换 `d3dimage`；窗口自动适配旋转与 DPI，`F11` 无边框全屏。
- **HUD**：显示实时状态、来源、FPS、分辨率、码率与解码耗时；全屏有黑边时停靠到黑边，不遮挡画面；`Alt+H` 开关。
- **音频**：Android 11+ 音频转发，Opus / AAC / FLAC 解码，WASAPI 共享模式播放；本地音量、静音与缓冲可即时调整。
- **输入**：直控与键位映射两种模式；文本输入、双向剪贴板、设备工具栏、Raw Input 鼠标视角；触摸注入可选 SDK 注入（默认）或虚拟触摸屏（UHID，需要 Android 8.1+，部分机型不支持时自动回退 SDK 注入）。投屏窗口聚焦时临时锁定英文键盘布局，打开文本输入或键位编辑时恢复本机输入法。
- **键位映射**：JSON 配置、Schema 校验、热加载、11 种可视化按钮类型、圆形摇杆、相对视角、拟人随机与画面叠加；投屏内联编辑器可直接拖动、缩放与录制按键。
- **设备与连接**：设备管理器、USB / Wi-Fi 连接、Android 11+ 配对码配对、mDNS 发现、USB 转 Wi-Fi。
- **录制与回放**：`.joruvo` 原始视频流录制与离线回放；断线重连后自动轮转文件。

## 常用操作

- **设置**：按 `F3` 打开设置页（视频、音频、设备与连接、控制与输入、键位映射、窗口与呈现、本机播放、更新）。本地音量、静音、音频缓冲、HUD 与键位映射相关设置即时生效；视频与音频等会话参数可在勾选“立即应用到当前投屏”后重连当前会话生效；呈现方式与垂直同步需要新窗口。详见 [设置与窗口](docs/设置与窗口.md)。
- **无线调试**：设备管理器右上角的**无线调试**窗口提供连接、配对（Android 11+ 配对码）、USB 转 Wi-Fi 与 mDNS 发现。无线 adb 流量未加密，请仅在可信网络使用；命令行用法见 [设备与连接](docs/设备与连接.md)，CLI 运行方式见[命令行](#命令行)。
- **编辑键位配置**：默认目录为 `%LOCALAPPDATA%\Joruvo\keymaps`；用户目录为空时会复制程序目录的 `keymaps\*.json`。修改后约 300 ms 热加载，解析失败保留上一次成功版本并记录 JSON 路径与行号。示例见 [`keymaps/example.json`](keymaps/example.json)、[`keymaps/example-buttons.json`](keymaps/example-buttons.json)；字段、动作语义与编辑器规则见 [键位映射](docs/键位映射.md) 与 [`keymaps/README.md`](keymaps/README.md)。程序默认不按前台包名自动匹配，需要时用 `--keymap-auto`；校验命令 `joruvo keymap keymaps`（CLI 从源码运行，见[命令行](#命令行)）。
- **录制与回放**：用 `--record <x.joruvo>` 录制当前设备会话，用 `--file <x.joruvo>` 离线回放；生成测试录制见 [`tools/README.md`](tools/README.md)。
- **更新**：设置页可切换更新通道（稳定版 / 先行版）、开启或关闭自动检查、手动检查；发现更新后可直接下载安装包并校验 SHA-256。直接投屏与离线回放不自动检查。详见 [设置与窗口](docs/设置与窗口.md)。
- **导出诊断**：设置页底部的“导出诊断…”生成 zip，包含环境、设置、日志、键位配置（默认目录）与设备信息，便于提交 issue。

## 参考信息

### 快捷键

<details>
<summary>投屏窗口、设备管理器与键位编辑器</summary>

**投屏窗口**

| 快捷键 | 行为 |
|---|---|
| `Esc` | 依次关闭帮助、日志、全屏；三者都不适用时不做任何操作，不关闭窗口；键位编辑打开时先退出编辑 |
| `F1` | 帮助 |
| `F2` | 运行日志（含每 5 秒统计） |
| `F3` | 设置 |
| `F11` | 无边框全屏 |
| `Alt+H` | 显示/隐藏 HUD（状态条、芯片与提示条） |
| `Ctrl+Shift+T` | 窗口模式切换右侧常驻工具栏并记住选择；全屏模式临时显示或隐藏顶部工具栏 |
| `Ctrl+Shift+E` | 进入/退出投屏内联键位编辑 |
| `Ctrl+Shift+V` | 发送文本（支持中文/emoji） |
| `Ctrl+V` | 把本机剪贴板粘贴到设备 |
| `Alt+[` / `Alt+]` | 本地音量 −10 / +10 |
| `[` / `]` | 本地音量 −10 / +10；仅在控制通道未连接时生效，连接后按键交给设备或键位映射 |

**设备管理器**：`F5` 刷新、`Enter` 投屏、`F3` 设置、双击设备投屏。

**键位编辑器**：`Ctrl+S` 保存并应用、`Ctrl+Shift+S` 另存为、`Ctrl+Shift+E` 进入/退出编辑、`Esc` 取消/退出、`Delete` 删除选中、方向键微移 1 px（`Shift` 10 px）。

</details>

### 命令行

`joruvo` 指仓库中的 CLI，不在发布包内。它随源码构建：先执行 `dotnet build Joruvo.slnx`，再用 `dotnet run --project src\Joruvo.Cli --no-build -- <命令>` 运行；`--help` 或空参数会打印命令列表。

<details>
<summary>常用命令</summary>

```powershell
# 检查/预下载运行依赖（应用启动时也会自动处理）
joruvo deps --check
joruvo deps

# 查看设备（--mdns 同时列出无线调试服务）
joruvo devices --mdns

# Android 11+：手机“无线调试 → 使用配对码配对设备”后
joruvo pair 192.168.1.5:37123 123456
joruvo connect 192.168.1.5:5555

# 或保持 USB 连接，一键切到 Wi-Fi（之后可拔线）
joruvo tcpip --serial emulator-5554

# 校验键位配置文件或目录
joruvo keymap keymaps
```

</details>

<details>
<summary>常用子命令</summary>

```text
joruvo devices [--adb <path>] [--mdns]
joruvo connect <host[:port]> [--adb <path>]
joruvo pair <host:port> <pairing-code> [--adb <path>]
joruvo disconnect [host[:port]] [--adb <path>]
joruvo tcpip [--serial <serial>] [--port 5555] [--adb <path>]
joruvo keymap [profile.json | directory]
joruvo deps [--check] [--force] [--source auto|official] [--kind adb,ffmpeg,scrcpy-server]
```

无线连接与设备管理见 [设备与连接](docs/设备与连接.md)，依赖检查与安装见 [依赖与发布](docs/依赖与发布.md)。

</details>

<details>
<summary>Joruvo 启动参数</summary>

| 参数 | 说明 |
|---|---|
| `--file <x.joruvo>` | 离线回放；默认按 PTS 实时节流，`--no-pace` 全速 |
| `--serial <id>` | 直接投屏指定设备；省略且无 `--file` 时进入设备管理器 |
| `--adb <path>` | adb 路径 |
| `--server <jar>` | scrcpy-server jar 路径 |
| `--record <x.joruvo>` | 设备会话同时录制视频流 |
| `--snapshot <bmp>` | 启动后保存当前帧 |
| `--snapshot-delay <ms>` | 截图延迟，默认 2000，运行时最小 100 |
| `--exit-after <秒>` | 到点自动退出 |
| `--software` / `--hardware` | 强制软解 / 优先硬解 |
| `--forward` / `--reverse` | 强制 adb forward / 优先 reverse |
| `--max-size <px>` | 视频最长边；0 为原始分辨率 |
| `--max-fps <fps>` | 帧率上限；0 为不限 |
| `--bitrate <bps>` | 视频码率 |
| `--codec <h264\|h265\|av1>` | 视频编码 |
| `--audio` / `--no-audio` | 音频转发开关 |
| `--audio-codec <opus\|aac\|flac>` | 音频编码 |
| `--audio-source <output\|mic>` | 音频来源 |
| `--audio-bitrate <bps>` | 音频码率 |
| `--volume <0-100>` | 本地音量 |
| `--mute` / `--unmute` | 本地静音 |
| `--audio-buffer <ms>` | 本地音频目标缓冲，40–500，默认 100 |
| `--renderer <swapchain\|d3dimage>` | 呈现方式 |
| `--fullscreen` / `--windowed` | 启动即全屏 / 强制窗口 |
| `--hud` / `--no-hud` | 统计 HUD |
| `--vsync` / `--no-vsync` | 垂直同步；关闭后允许撕裂以降低延迟 |
| `--control` / `--no-control` | scrcpy 控制通道 |
| `--inject <sdk\|uhid>` | 触摸注入方式：SDK 注入（默认）或虚拟触摸屏（UHID） |
| `--keymap` / `--no-keymap` | 键位映射层；关闭后为直控 |
| `--keymap-dir <dir>` | 键位配置目录 |
| `--keymap-profile <name\|file>` | 启动时加载的配置 |
| `--keymap-overlay` / `--no-keymap-overlay` | 在画面上叠加映射按钮 |
| `--keymap-auto` / `--no-keymap-auto` | 按前台包名自动切换配置（命令行高级开关；设置页没有该开关，保存设置后会写回关闭） |
| `--log <file>` | 日志路径 |
| `--ffmpeg <dir>` | FFmpeg DLL 目录 |
| `--no-dep-download` | 跳过启动时依赖自动下载 |
| `--no-update-check` | 关闭自动与手动更新检查（也不访问 GitHub） |

命令行只覆盖显式给出的项；其余来自设置页。设置优先级：命令行 > `settings.json` > 内置默认值。

同一时刻只运行一个实例；重复启动会提示切换到已打开的窗口后退出，带 `--file`、`--serial` 等直接投屏或回放参数启动时也受此限制。

</details>

### 数据目录

```text
%LOCALAPPDATA%\Joruvo\
  settings.json     设置（含更新检查状态与依赖下载源）
  app.log           运行日志
  keymaps\          键位配置
  deps\             adb / FFmpeg / scrcpy-server（自动下载）
  updates\          下载的更新安装包
```

- `JORUVO_DATA_DIR`：重定向设置、日志、键位目录与更新安装包。
- `JORUVO_DEPS`：单独重定向依赖目录。
- `JORUVO_DEP_SOURCE`：依赖下载源，`auto`（默认，国内优先、失败回退官方）或 `official`。
- `--log`、`--ffmpeg`、`--adb`、`--server`：覆盖对应路径。

依赖来源、校验、离线部署与发布流程见 [依赖与发布](docs/依赖与发布.md)。

## 构建与开发

需要 .NET 10 SDK（Windows 10 / 11，x64）。

```powershell
dotnet build Joruvo.slnx

dotnet test tests\Joruvo.Core.Tests\Joruvo.Core.Tests.csproj
dotnet test tests\Joruvo.App.Tests\Joruvo.App.Tests.csproj
dotnet test tests\Joruvo.Media.Tests\Joruvo.Media.Tests.csproj
dotnet test tests\Joruvo.Keymap.Tests\Joruvo.Keymap.Tests.csproj
```

<details>
<summary>从源码运行</summary>

```powershell
# 启动设备管理器，选择 USB 或 Wi-Fi 设备后开始投屏
dotnet run --project src\Joruvo.App --no-build

# 跳过设备管理器，直接投屏指定设备并录制
dotnet run --project src\Joruvo.App --no-build -- --serial emulator-5554 --record capture.joruvo

# 无设备：回放录制文件
dotnet run --project src\Joruvo.App --no-build -- --file .\test.joruvo

# 自动截图并退出（不依赖人工查看窗口）
dotnet run --project src\Joruvo.App --no-build -- --file .\test.joruvo `
  --snapshot .\frame.bmp --snapshot-delay 2000 --exit-after 4
```

生成测试录制见 [`tools/README.md`](tools/README.md)。

</details>

<details>
<summary>测试主机无法启动 testhost 时</summary>

如果测试主机因沙箱限制无法启动 `testhost`（`OpenProcess` 拒绝访问），可获取与测试项目匹配的 `xunit.runner.console`，把 `$runner` 指向其中的 `xunit.console.dll`，再逐个执行测试 DLL：

```powershell
$env:DOTNET_ROLL_FORWARD = "LatestMajor"
$runner = "C:\path\to\xunit.console.dll"
dotnet $runner tests\Joruvo.Core.Tests\bin\Debug\net10.0\Joruvo.Core.Tests.dll
dotnet $runner tests\Joruvo.App.Tests\bin\Debug\net10.0-windows\Joruvo.App.Tests.dll
dotnet $runner tests\Joruvo.Media.Tests\bin\Debug\net10.0-windows\Joruvo.Media.Tests.dll
dotnet $runner tests\Joruvo.Keymap.Tests\bin\Debug\net10.0\Joruvo.Keymap.Tests.dll
```

</details>

<details>
<summary>发布与安装包</summary>

```powershell
# 自包含单文件 + 可选 FFmpeg/adb/server + 示例键位 + zip
powershell -File .\publish.ps1

# 只生成目录
powershell -File .\publish.ps1 -NoZip

# 依赖框架的调试构建
powershell -File .\publish.ps1 -FrameworkDependent -Configuration Debug

# 安装包（需要 Inno Setup 6，iscc 在 PATH 中）
iscc installer\Joruvo.iss
```

发布目录为 `dist\Joruvo`，zip 为 `dist\Joruvo-<版本>-win-x64.zip`，安装包输出到 `dist\installer\Joruvo-<版本>-setup.exe`。详细说明见 [依赖与发布](docs/依赖与发布.md)。

发布分稳定版与先行版两个通道：推送 `v<版本>` 标签触发稳定版，`Nightly` 工作流每天定时（也可手动）从 `main` 构建先行版（预发布，`nightly-<版本>` 标签），没有新的构建相关改动时跳过。两个工作流都会生成 zip 与安装包并上传到 GitHub Releases；应用内“更新通道”选择先行版时会读取这些预发布构建。

</details>

<details>
<summary>项目结构</summary>

```text
src/
  Joruvo.Core/    协议、adb/无线 adb、设备监控、server 会话、控制消息/队列、流解析、录制/回放、比例数学、依赖下载
  Joruvo.Media/   FFmpeg 视频/音频解码、D3D11 转换、D3DImage / SwapChain 呈现、D2D HUD、WASAPI 播放
  Joruvo.Input/   坐标映射、VK→Android 键位、InputRouter、剪贴板同步、MouseLookController
  Joruvo.Keymap/  Keymap Schema、解析/编译、运行时、指针池、热加载、叠加层数据、冲突检测
  Joruvo.Cli/     命令行工具
  Joruvo.Probe/   无视频画面的 Raw Input 视角探针
  Joruvo.App/     WPF 设备管理器与投屏窗口
tests/
  Joruvo.Core.Tests/
  Joruvo.App.Tests/
  Joruvo.Media.Tests/
  Joruvo.Keymap.Tests/
keymaps/             示例键位配置与 Schema 摘要
installer/           Inno Setup 6 安装包脚本
tools/               scrcpy-server.jar、FFmpeg 说明、测试录制脚本
docs/                架构、设备、设置、键位、依赖与发布
site/                官网与文档站（VitePress）
design/              图标与品牌资产
third_party/         NuGet 离线源
```

</details>

## 文档

- [使用场景](docs/使用场景.md)：开发调试、录屏演示、讲演协助、键鼠操作；它做什么、不做什么
- [架构与协议](docs/架构与协议.md)：分层、线程、会话、scrcpy 协议、媒体与输入管线
- [键位映射](docs/键位映射.md)：JSON Schema、动作语义、运行时、编辑器
- [设备与连接](docs/设备与连接.md)：设备管理器、USB/Wi-Fi、配对、mDNS、排障
- [设置与窗口](docs/设置与窗口.md)：窗口适配、全屏、设置项、HUD、数据目录、帧率与高刷新率
- [UI 设计](docs/UI设计.md)：Fluent 工具窗口、投屏 HUD、设计令牌、信息架构与验证记录
- [依赖与发布](docs/依赖与发布.md)：运行时依赖、自动下载、离线部署、构建与安装包
- [AGENTS.md](AGENTS.md)：仓库内自动化代理的持久规则
- [keymaps/README.md](keymaps/README.md)：示例配置与键码速查
- [tools/README.md](tools/README.md)：运行时资产与测试录制
- [tools/ffmpeg/README.md](tools/ffmpeg/README.md)：FFmpeg DLL 清单与查找顺序

## 许可证

本仓库中的代码以 [GNU AGPL-3.0](LICENSE) 发布。你可以自由使用、修改与分发；分发修改版时必须同样以
AGPL-3.0 提供完整的对应源代码，通过网络提供服务的情形同样适用。

贡献代码前请先阅读 [贡献指南](CONTRIBUTING.md) 并签署 [CLA](CLA.md)。名称与 Logo 不在 AGPL
授权范围内，见 [名称与品牌使用政策](TRADEMARK.md)。

### 开源承诺

1. **已发布的版本不会变更许可证。** 以 AGPL-3.0 发布的代码会一直是 AGPL-3.0，不会被收回，也不会改为专有许可。
2. **本仓库的功能持续开源。** 仓库中现有的每一项功能，以及后续对它们的改进，都同样以 AGPL-3.0 提供。
3. **不削弱开源版。** 不把已有能力移出开源版，不阉割功能、不故意引入缺陷、不加广告、不锁用户数据。

### 第三方组件

设备端 `scrcpy-server.jar` 来自 [Genymobile/scrcpy](https://github.com/Genymobile/scrcpy) v5.0.1，
为 Apache-2.0。FFmpeg 使用 **LGPL-2.1+ 动态链接**，不随仓库提交，用户可自行替换；
FFmpeg.AutoGen、Vortice、SharpGen、NAudio 为 MIT。完整清单与许可证文本见 [`NOTICE`](NOTICE)。
仓库不提交 FFmpeg 原生 DLL 与 adb/platform-tools，用户可自行替换或使用自动下载。

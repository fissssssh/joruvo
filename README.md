# Joruvo

基于 scrcpy 协议、.NET 10 + WPF 的 Windows Android 投屏与键鼠控制程序。

- 设备端复用官方 `scrcpy-server` 5.0.1，不需要 root，不在手机安装应用。
- 主机端实现 adb 会话、视频/音频解码、D3D 呈现、键鼠注入、剪贴板与键位映射。
- 键位映射使用 JSON profile：把键盘/鼠标事件映射为触摸、按键、文本、滚动与视角动作。

## 功能

- **视频**：H.264 / H.265 / AV1 解码，D3D11VA 硬解，软解回退；无黑边窗口、自动适配旋转与 DPI；`F11` 无边框全屏。
- **呈现**：默认 `swapchain`（`HwndHost` + flip-model DXGI，低延迟），可切换 `d3dimage`（D3D9Ex 共享纹理 + WPF `D3DImage`）。
- **HUD**：单行状态条（`LIVE` / 来源 / FPS / 分辨率 / 码率 / 解码耗时）+ 右上角 `INPUT`、`F1 帮助` 芯片 + 首帧后短暂显示的操作提示；两套渲染路径（交换链 Direct2D / D3DImage WPF 覆盖层）共用同一套停靠规则，全屏有黑边时整组 HUD 自动移入黑边、完全不遮挡画面，窗口无黑边时才以一行高度叠在画面上并渐进省略次要指标；`Alt+H` 开关。
- **音频**：Android 11+ 音频转发，Opus / AAC / FLAC 解码，WASAPI 共享模式播放；本地音量、静音、缓冲可即时调整。
- **控制**：直控模式（左键触摸、右键 BACK、中键 HOME、侧键、滚轮、键盘输入与复制/剪切）与键位映射；文本输入、双向剪贴板、设备工具栏（含息屏/亮屏、通知栏与快捷设置）、Raw Input 鼠标视角。触摸事件可选择 SDK 注入（默认）或虚拟触摸屏（UHID）：虚拟触摸屏需要 Android 8.1+，部分机型不支持，无法启用时自动回退 SDK 注入；两种方式都不改变直控与键位映射两种模式。投屏窗口聚焦时临时锁定英文键盘布局，中文/日文/韩文输入法的候选窗不会遮挡画面；打开文本输入或键位编辑时恢复本机输入法。
- **设备**：设备管理器、USB / Wi-Fi 连接、Android 11+ 配对码配对、mDNS 发现、USB 转 Wi-Fi。
- **键位映射**：JSON Schema、严格校验、热加载、11 种可视化按钮类型、圆形摇杆、相对视角、拟人随机、投屏内联编辑器与画面叠加；未加载配置时自动切回直控。
- **录制/回放**：`.joruvo` 原始视频流录制与离线回放，断线重连后自动轮转文件。
- **部署**：自包含单文件发布、Inno Setup 安装包、诊断导出；adb / FFmpeg / scrcpy-server 可按需自动下载，默认国内镜像优先、失败回退官方源。
- **启动**：同一 Windows 会话只允许一个 Joruvo 实例；重复启动会提示切换到已打开的窗口后退出，避免并发写设置或依赖目录。
- **更新**：启动设备管理器时按设置中的更新通道检查 GitHub Releases；稳定版只读取正式发布，先行版同时读取每日构建的预发布版本。发现更新后可直接下载安装包并校验 SHA-256，安全更新与强制更新版本会在界面上提示；设置页可切换通道、关闭自动检查或手动检查。正在运行的先行版会在对应稳定版发布后收到更新提示。安装更新时会先结束随程序目录运行的 adb，避免文件占用。

## 环境要求

- Windows 10 / 11，x64。
- .NET 10 SDK（仅从源码构建时需要）；发布包为自包含单文件，不需要预装 .NET。
- 手机开启 USB 调试；部分机型还需要开启“USB 调试（安全设置）”。
- 首次运行需要网络：缺失的 adb、FFmpeg、scrcpy-server 会下载到 `%LOCALAPPDATA%\Joruvo\deps`。
  默认“自动”先走国内镜像（CNB 发行版、腾讯云 Android SDK、GitHub 加速），失败后回退官方源；可在“运行依赖”对话框或 `joruvo deps --source official` 切换。
  也可以提前执行 `joruvo deps`，或用 `--no-dep-download` 关闭自动下载并手动放置 `tools/`。

> 下文用 `joruvo` 代指 CLI。从源码运行时等价于
> `dotnet run --project src\Joruvo.Cli --no-build -- <命令>`。

## 快速开始

```powershell
# 构建
dotnet build Joruvo.slnx

# 检查/预下载运行依赖（应用启动时也会自动做）
dotnet run --project src\Joruvo.Cli --no-build -- deps --check
dotnet run --project src\Joruvo.Cli --no-build -- deps

# 查看设备（--mdns 同时列出无线调试服务）
dotnet run --project src\Joruvo.Cli --no-build -- devices --mdns

# 启动设备管理器，选择 USB 或 Wi-Fi 设备后开始投屏
dotnet run --project src\Joruvo.App --no-build

# 跳过设备管理器，直接投屏指定设备
dotnet run --project src\Joruvo.App --no-build -- --serial emulator-5554 --record capture.joruvo

# 无设备：回放录制文件
dotnet run --project src\Joruvo.App --no-build -- --file .\test.joruvo

# 自动截图并退出（不依赖人工查看窗口）
dotnet run --project src\Joruvo.App --no-build -- --file .\test.joruvo `
  --snapshot .\frame.bmp --snapshot-delay 2000 --exit-after 4
```

生成测试录制见 [`tools/README.md`](tools/README.md)。

## 无线调试

```powershell
# Android 11+：手机“无线调试 → 使用配对码配对设备”，然后
joruvo pair 192.168.1.5:37123 123456
joruvo connect 192.168.1.5:5555

# 或保持 USB 连接，一键切到 Wi-Fi（之后可拔线）
joruvo tcpip --serial emulator-5554
```

图形界面同样支持：设备管理器右上角“无线调试”提供连接、配对、USB 转 Wi-Fi 与 mDNS 发现。
详见 [设备与连接](docs/设备与连接.md)。

## 命令行参数

`--help` 或空参数运行 CLI 会打印命令列表。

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
| `--keymap-auto` / `--no-keymap-auto` | 按前台包名自动切换配置（命令行高级开关） |
| `--log <file>` | 日志路径 |
| `--ffmpeg <dir>` | FFmpeg DLL 目录 |
| `--no-dep-download` | 跳过启动时依赖自动下载 |
| `--no-update-check` | 关闭自动与手动更新检查（也不访问 GitHub） |

命令行只覆盖显式给出的项；其余来自设置页。设置优先级：命令行 > `settings.json` > 内置默认值。
同一时刻只运行一个实例，带 `--file`、`--serial` 等直接投屏或回放参数启动时也受此限制。

## 快捷键

投屏窗口：

| 快捷键 | 行为 |
|---|---|
| `Esc` | 依次关闭帮助、日志、全屏；三者都不适用时不做任何操作，不关闭窗口 |
| `F1` | 帮助 |
| `F2` | 运行日志（含每 5 秒统计） |
| `F3` | 设置 |
| `F11` | 无边框全屏 |
| `Alt+H` | 显示/隐藏 HUD（状态条、芯片与提示条） |
| `Ctrl+Shift+T` | 显示/隐藏设备工具栏 |
| `Ctrl+Shift+E` | 进入/退出投屏内联键位编辑 |
| `Ctrl+Shift+V` | 发送文本（支持中文/emoji） |
| `Ctrl+V` | 把本机剪贴板粘贴到设备 |
| `Alt+[` / `Alt+]` | 本地音量 −10 / +10 |
| `[` / `]` | 本地音量 −10 / +10；仅在控制通道未连接时生效（直控/键位模式会把它们发给设备） |

设备管理器：`F5` 刷新、`Enter` 投屏、`F3` 设置、双击设备投屏。

键位编辑器：`Ctrl+S` 保存并应用、`Ctrl+Shift+S` 另存为、`Ctrl+Shift+E` 退出、`Esc` 取消/退出、`Delete` 删除选中、方向键微移 1 px（`Shift` 10 px）。

## 键位映射

配置目录默认 `%LOCALAPPDATA%\Joruvo\keymaps`；打开设置页或首次投屏时，若用户目录为空，程序目录的
`keymaps\*.json` 会被复制过去。修改后约 300 ms 热加载，解析失败保留上一次成功版本并记录 JSON 路径/行号。

`F3` → **键位映射** → **键位配置文件** 手动选择 JSON，保存后立即切换。
程序默认不按前台包名自动匹配，需要时用 `--keymap-auto`；设置页没有该开关，保存一次设置会把它写回关闭状态。

未选择配置或关闭“启用键位映射”时自动进入**直控**：左键点击/长按/拖动、
滚轮、右键 BACK、中键 HOME、X1 多任务、X2 通知栏，键盘按 Android 键码输入；`Ctrl+C` / `Ctrl+X`
走设备复制/剪切，`Ctrl+V` 粘贴本机剪贴板。键位层激活时只保留左键与滚轮作为触摸回退，其余输入必须由
profile 消费。

```powershell
# 校验单个文件或目录
joruvo keymap keymaps
```

示例：

- [`keymaps/example.json`](keymaps/example.json)：相对视角、点按、按住、连点、滑动、宏、`when` 条件。
- [`keymaps/example-buttons.json`](keymaps/example-buttons.json)：圆形摇杆、相对视角、拖动视角、组合按住、多击。

完整字段、动作语义与编辑器规则见 [键位映射](docs/键位映射.md) 与 [`keymaps/README.md`](keymaps/README.md)。
单个按钮可用 `hidden: true` 从投屏叠加层隐藏（例如屏幕中心的 FPS 键帽），仍照常响应触发键。

## 设置与数据目录

`F3` 打开设置页，分为视频、音频、设备与连接、控制与输入、键位映射、窗口与呈现、本机播放、更新。
本地音量/静音/缓冲、HUD、键位选择即时生效；视频参数可通过“立即应用”重连当前会话；
呈现方式与垂直同步需要新窗口；触摸注入下次投屏生效。完整说明见 [设置与窗口](docs/设置与窗口.md)。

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

## 项目结构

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
```

## 构建与测试

```powershell
dotnet build Joruvo.slnx

dotnet test tests\Joruvo.Core.Tests\Joruvo.Core.Tests.csproj
dotnet test tests\Joruvo.App.Tests\Joruvo.App.Tests.csproj
dotnet test tests\Joruvo.Media.Tests\Joruvo.Media.Tests.csproj
dotnet test tests\Joruvo.Keymap.Tests\Joruvo.Keymap.Tests.csproj
```

如果测试主机因沙箱限制无法启动 `testhost`（`OpenProcess` 拒绝访问），可获取与测试项目匹配的
`xunit.runner.console`，把 `$runner` 指向其中的 `xunit.console.dll`，再逐个执行测试 DLL：

```powershell
$env:DOTNET_ROLL_FORWARD = "LatestMajor"
$runner = "C:\path\to\xunit.console.dll"
dotnet $runner tests\Joruvo.Core.Tests\bin\Debug\net10.0\Joruvo.Core.Tests.dll
dotnet $runner tests\Joruvo.App.Tests\bin\Debug\net10.0-windows\Joruvo.App.Tests.dll
dotnet $runner tests\Joruvo.Media.Tests\bin\Debug\net10.0-windows\Joruvo.Media.Tests.dll
dotnet $runner tests\Joruvo.Keymap.Tests\bin\Debug\net10.0\Joruvo.Keymap.Tests.dll
```

## 发布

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

发布目录为 `dist\Joruvo`，zip 为 `dist\Joruvo-0.7.4-win-x64.zip`，安装包输出到
`dist\installer\Joruvo-0.7.4-setup.exe`。详细说明见 [依赖与发布](docs/依赖与发布.md)。

发布分稳定版与先行版两个通道：推送 `v<版本>` 标签触发稳定版，`Nightly` 工作流每天定时（也可手动）从 `main` 构建先行版（预发布，`nightly-<版本>` 标签），没有新的构建相关改动时跳过。两个工作流都会生成 zip 与安装包并上传到 GitHub Releases；应用内“更新通道”选择先行版时会读取这些预发布构建。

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

本项目只做输入映射，不读写其他进程数据，不修改设备系统；不针对其他应用提供自动操作，也不加载外部脚本。键位宏只重放当前 profile 中定义的输入序列。

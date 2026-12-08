# AGENTS.md

本文件保存仓库内自动化代理的持久规则。人类贡献流程仍以 [CONTRIBUTING.md](CONTRIBUTING.md) 为准；本文件与安全、许可或构建约束冲突时，以更严格的约束为准。

## 开始前

- 先读 [README.md](README.md)、[CONTRIBUTING.md](CONTRIBUTING.md)、[docs/架构与协议.md](docs/架构与协议.md)、[docs/键位映射.md](docs/键位映射.md) 与 [docs/设置与窗口.md](docs/设置与窗口.md)。
- 只改任务需要的文件；不要回滚或覆盖用户已有改动。
- 不确定的行为按“宁可少做”处理：输入会注入真实设备，任何副作用都要可释放、可回退。

## 项目事实

- Windows 10/11 x64；.NET 10 + WPF；设备端复用官方 `scrcpy-server` 5.0.1，免 root，不在手机安装应用。
- 分层：`Joruvo.Core`（协议、adb、会话、录制）→ `Joruvo.Input` / `Joruvo.Keymap` / `Joruvo.Media` → `Joruvo.App` / `Joruvo.Cli` / `Joruvo.Probe`。
- `Core` 不依赖 WPF；`Media` 不依赖 `App`；键位语义只在 `Joruvo.Keymap` 内实现。
- 输入在 UI 线程处理；控制消息统一走 `ControlChannel`；协议版本与字段见架构文档。

## 构建与测试

```powershell
dotnet build Joruvo.slnx
dotnet test tests\Joruvo.Core.Tests\Joruvo.Core.Tests.csproj
dotnet test tests\Joruvo.App.Tests\Joruvo.App.Tests.csproj
dotnet test tests\Joruvo.Media.Tests\Joruvo.Media.Tests.csproj
dotnet test tests\Joruvo.Keymap.Tests\Joruvo.Keymap.Tests.csproj
```

- `TreatWarningsAsErrors=true`：构建必须 0 警告、0 错误；不要用 `#pragma` 或全局抑制掩盖新警告。
- 若 `dotnet` 不在 `PATH`：使用本机 SDK 的绝对路径，并按需设置 `DOTNET_ROOT` / `MSBuildSDKsPath`；不要把本机路径写入仓库。
- 自动化环境没有真实设备；不要声称完成端到端验证。可用 `--file <x.joruvo>` 回放或测试替身验证；有设备时再做冒烟。
- 行为变更至少跑相关测试项目；输入或键位改动跑 Core 与 Keymap，App/HUD 改动加跑 App。

## 代码约定

- C# 13 / .NET 10，nullable 开启，文件级 namespace；标识符与代码注释用英文；UI 文案、文档与用户可见日志用中文。
- 沿用现有模式；不为单次使用引入抽象；新增依赖需与 AGPL-3.0 兼容，并更新 `NOTICE` 与 `docs/依赖与发布.md`。
- 不提交 `bin/`、`obj/`、`dist/`、`tmp/`、`.packages/` 等生成物；不改 `third_party/` 与 `tools/` 里的二进制资产（任务明确要求除外）。
- 不引入外部脚本、自动操作流程或读取其他进程数据的代码；项目边界见 README 与 CONTRIBUTING。

## 输入模型（当前实现约定）

- 只有两种模式：直控与键位。没有激活的键位配置、关闭键位映射、或用 `switchKey` 关闭键位层时进入直控。
- 直控：左键触摸（点按/长按/拖动）、滚轮；右键 BACK、中键 HOME、X1 多任务、X2 通知栏；键盘按 Android 键码注入；`Ctrl+C` / `Ctrl+X` 走 `GET_CLIPBOARD(COPY/CUT)`；`Ctrl+V` 粘贴本机剪贴板；不发送 hover，不显示鼠标指针。
- 键位模式：只保留左键与滚轮作为触摸回退；右键、中键、侧键、键盘必须由 profile 消费；投屏窗口的 IME 保持关闭。
- 本地快捷键（`Esc`、`F1`–`F3`、`F11`、`Ctrl+V` 等）始终归主机。
- 不要在键位配置激活时恢复右键、中键、侧键或键盘的原生回退；不要给直控增加 hover 或鼠标指针。HUD 的模式芯片为 `INPUT`，直控显示“直控”。

## 文档与文案

- 行为变更同步更新 `README.md` 与 `docs/` 下相关文档；`site/docs/*` 是生成物与忽略文件，不要手工改，改 `docs/` 源文件后按站点流程生成。
- `docs/` 各篇格式统一：一级标题 `## 1. 标题`、二级标题 `### 1.1 标题`；面向使用者的说明不写内部实现指向（源码文件、类型名、方法名），实现细节放在 `docs/架构与协议.md`。
- 文案保持中性：统一使用“应用 / 按键映射 / 自定义按键映射 / 自动操作”等表述，不引入特定行业的专有说法或场景化比喻。
- 改动不要写新旧对比：发生改动时直接描述当前行为，不新增“之前是…现在改为…”“该选项已迁移到…”之类的历史说明；迁移或删除功能时一并删掉遗留描述。README、docs、设置页与界面文案均适用。
- UI 文案、设置页说明、README 与 docs 的中文表达保持一致；错误与提示要说明下一步动作（例如按哪个键、去哪个页面）。
- 修改 HUD 或设置页时，同时检查 `docs/UI设计.md`、`docs/设置与窗口.md` 是否需要更新。

## 变更与提交

- 一次提交只做一件事；不要顺手格式化、重命名或重构无关文件。
- 提交信息使用 `type(scope): summary`，例如 `feat(input): add direct mode`、`fix(clipboard): retry paste once`。
- 不修改 `LICENSE`、`CLA.md`、`TRADEMARK.md`；涉及第三方代码时保留出处与许可证声明。
- 新增依赖、协议字段或公开行为时，在相关文档与测试中留下可验证的说明。

## 分支与发布

- 默认在 `dev` 或 `feature/*` 分支工作；不在 `main` 上直接提交或修改。
- 推送 `main` 前必须得到用户明确指示。指示不明确时只推送到 `dev` / feature 分支，并说明合并与推送 `main` 还需用户确认。
- 不得绕过分支保护或必需检查：不修改、不关闭保护规则，不使用管理员权限强行推送，不跳过失败或未完成的检查。
- 不对 `main` 与 `v*` 标签使用 `--force` / `--force-with-lease`；`v*` 标签受保护，不得删除或覆盖。
- 分支保护的 `enforce_admins=false` 是维护者与紧急发布的直推通道，自动化代理不得据此把变更直接落到 `main`。
- 发布由用户确认：版本号提交、合并到 `main`、创建并推送 `v*` 标签前先取得用户指示。
- 发布通道：推送 `v*` 标签走稳定版，推送到 `dev` 生成先行版（预发布）；两者都由 `.github/workflows` 中的工作流构建并上传，产物不手工上传。
- 需要调整仓库设置（分支保护、必需检查、标签保护）时，先说明理由并等待用户同意。

## 完成前自检

- [ ] 只在 `dev` / feature 分支上推送；如需推送 `main`，已取得用户明确指示。
- [ ] `dotnet build Joruvo.slnx` 通过且 0 警告。
- [ ] 相关测试项目通过；记录实际命令与结果。
- [ ] `git diff` 只包含本任务需要的文件，没有生成物或本机路径。
- [ ] 行为变更已更新 README/docs；没有引入特定行业化的新增文案。
- [ ] 未在无设备时声称端到端验证；如无法验证，明确说明。

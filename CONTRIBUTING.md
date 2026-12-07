# 贡献指南

感谢你愿意参与 Joruvo。本文说明如何提交问题、文档与代码，以及参与之前必须接受的许可规则。

## 开始之前

- 自动化代理先读 [AGENTS.md](AGENTS.md)；本文件仍是人类贡献与许可流程的权威说明。
- 先读 [README](README.md) 与 [docs](docs/) 目录下的说明文档，了解分层、协议与键位映射的设计。
- 大改动请先开 issue 讨论，避免写完才发现方向不一致。
- 稳定性优先：这个项目直接操作真实设备，键盘鼠标事件会注入到手机上，任何不确定的行为都应按「宁可少做」处理。

## 开发环境

- Windows 10 / 11，x64
- .NET 10 SDK
- 首次运行需要网络下载 adb、FFmpeg 与 scrcpy-server；离线开发可先执行 `joruvo deps`

```powershell
dotnet build Joruvo.slnx
dotnet test tests\Joruvo.Core.Tests\Joruvo.Core.Tests.csproj
dotnet test tests\Joruvo.App.Tests\Joruvo.App.Tests.csproj
dotnet test tests\Joruvo.Media.Tests\Joruvo.Media.Tests.csproj
dotnet test tests\Joruvo.Keymap.Tests\Joruvo.Keymap.Tests.csproj
```

改 UI 或 HUD 时请附截图；改键位语义时请补测试用例。

## 提交 Pull Request

1. 从 `main` 切出分支，命名如 `fix/keymap-hold-release`。
2. 提交信息使用 `type(scope): summary`，例如 `feat(keymap): add multi-tap interval`、`fix(audio): keep buffer on mute`。
3. 一个 PR 只做一件事；格式化、重命名等无关改动请拆开。
4. 行为变更同步更新 `README.md` 与 `docs/` 下相关文档。
5. 新增依赖需在 `NOTICE` 中登记许可证。

## 签署 CLA

**本项目要求贡献者签署 [贡献者许可协议（CLA）](CLA.md)。未签署的 PR 不会被合并。**

原因很直接：AGPL-3.0 不允许把贡献以其它许可证再许可，而项目保留在必要时整体调整许可证的能力，CLA 的再许可条款是这个能力的来源。这不是为了限制你——你仍然拥有自己贡献的著作权，可以随意另行发布。

签署方式（一次性，此后所有贡献自动适用）：

- **个人**：在需要签署的 PR 中评论以下一行：

  ```text
  I have read the CLA Document and I hereby sign the CLA
  ```

  CLA 工作流会核对 PR 作者本人的评论，并设置 `CLA` 状态检查：未签署时为失败，签署后自动通过，同时给该 PR 加上 `cla-signed` 标签。之后同一作者的 PR 会自动通过，无需重复评论。`main` 的分支保护要求 `CLA` 检查通过。

- **法人 / 组织**：按 [CLA.md](CLA.md#7-实体-cla) 准备实体版本，通过仓库主页的联系方式发送给维护者。

维护者可在 Actions 中手动运行 `CLA` 工作流并填入 PR 编号，为历史 PR 补检。

## 许可与第三方代码规则

- 你的贡献以 AGPL-3.0 发布，并依 CLA 允许版权持有人以其它许可证再许可。
- 不得引入与 AGPL-3.0 不兼容的代码，例如 GPL-2.0-only、GPL-3.0-only（不带 AGPL 兼容声明）、专有代码。
- 不得复制来源不明的代码。移植 scrcpy（Apache-2.0）的实现时，须在文件内保留出处与原始许可证声明。
- 不得提交 FFmpeg 原生 DLL、adb/platform-tools 或其它由程序在运行时下载的资产。
- 新增第三方库须为 OSI 认可、与 AGPL-3.0 兼容，并在 `NOTICE` 与 `docs/依赖与发布.md` 中登记。

## 代码风格

- C# 13 / .NET 10，启用 nullable，使用文件级 namespace。
- 标识符与代码注释用英文；UI 文案、文档、日志面向用户的部分用中文。
- 优先沿用现有模式：Core 不依赖 WPF，Media 不依赖 App，键位语义只在 `Joruvo.Keymap` 内实现。
- 不为单次使用引入抽象；确实需要分层时说明理由。

## 报告安全问题

请**不要**在公开 issue 中披露可利用的漏洞。通过仓库主页的联系方式私下联系维护者，我们会在确认后致谢。

## 行为准则

讨论对事不对人。涉及设备厂商、软件与其它项目的评价保持克制；本项目只做输入映射，不针对其他应用提供自动操作。

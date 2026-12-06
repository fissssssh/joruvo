# 下载

当前版本 **<Version />**，适用于 Windows 10 / 11（x64）。

两个包内容相同，按习惯选一个：

| 包 | 说明 |
|---|---|
| `Joruvo-*-setup.exe` | 安装包。写入开始菜单与卸载项，可选开机启动与桌面快捷方式。 |
| `Joruvo-*-win-x64.zip` | 免安装包。解压到任意目录，直接运行 `Joruvo.exe`。 |

[前往 GitHub Releases 下载](https://github.com/fissssssh/joruvo/releases) —— 所有历史版本都在那里。

## 第一次运行

程序启动时会检查 `adb`、FFmpeg 与 `scrcpy-server`，缺失的会自动下载到：

```text
%LOCALAPPDATA%\Joruvo\deps
```

如果所在网络访问慢，可以提前手动准备：

- 先执行 `joruvo deps` 一次性下载依赖；
- 或用 `--no-dep-download` 关闭自动下载，把文件放进程序目录的 `tools\`；
- 或用 `JORUVO_DEPS` 环境变量单独重定向依赖目录；`JORUVO_DATA_DIR` 可把设置与依赖一起搬走。

离线部署的完整说明见 [依赖与发布](/docs/build)。

## 设备要求

| 项 | 要求 |
|---|---|
| 系统 | Windows 10 / 11，x64 |
| 设备 | Android 5.0 及以上 |
| 音频转发 | Android 11 及以上 |
| 调试 | 手机开启「USB 调试」；部分机型还需开启「USB 调试（安全设置）」 |

## 从源码构建

```powershell
# 需要 .NET 10 SDK
dotnet build Joruvo.slnx

# 自包含单文件 + 可选 FFmpeg/adb/server + 示例键位 + zip
powershell -File .\publish.ps1

# 安装包（需要 Inno Setup 6）
iscc installer\Joruvo.iss
```

发布目录为 `dist\Joruvo`。详细流程见 [依赖与发布](/docs/build)。

## 出了问题时

- 连接不上设备、配对失败：看 [设备与连接](/docs/devices)。
- 画面卡顿、黑屏、HUD 不显示：看 [设置与窗口](/docs/settings)。
- 键位没反应、坐标错位：看 [键位映射](/docs/keymap)。
- 还是不行：在设置页导出诊断包，连同日志一起提交 issue。

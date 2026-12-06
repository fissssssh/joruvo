# tools

本目录是手动/发布用的运行时资产位置。应用在缺少 adb、FFmpeg 或 scrcpy-server 时会自动从官方源
下载到 `%LOCALAPPDATA%\Joruvo\deps`（`JORUVO_DEPS` 可覆盖），因此不要求用户先准备这些文件。
手动放置的资产优先级更高。来源、校验与查找顺序见 [依赖与发布](../docs/依赖与发布.md)。

## scrcpy-server.jar

- Version: **scrcpy v5.0.1**
- Size: 733,930 bytes
- SHA256: `764eb6f79811d5211fe9df341120882ba9994c7a61b897d7bf3fb662e53bc536`
- Source: <https://github.com/Genymobile/scrcpy/releases/download/v5.0.1/scrcpy-server-v5.0.1>
- License: Apache-2.0（见仓库 `NOTICE`）

客户端把该 jar 推送到 `/data/local/tmp/scrcpy-server.jar`，再用 `app_process` 启动。server 版本必须与
`ScrcpyProtocol.ServerVersion` 完全一致。

## adb

`adb.exe` 不提交到 git。应用可把 Android platform-tools 自动下载到每用户 `deps\platform-tools`；
也可以使用现有安装：

- 把 `adb` 加入 `PATH`；
- 设置 `ADB` / `ANDROID_SDK_ROOT` / `ANDROID_HOME`；
- 给 CLI/App 传 `--adb <path>`；
- 把 `platform-tools` 复制到 `tools\adb` 或 `tools\platform-tools`。

程序也会检查 `%LOCALAPPDATA%\Android\Sdk\platform-tools\adb.exe`。

## FFmpeg

视频与音频解码需要 FFmpeg 9.x **shared LGPL** DLL。仓库不提交这些 DLL；应用会自动下载到
`deps\ffmpeg\win-x64`。手动/发布目录可放在 `tools\ffmpeg\win-x64\`；文件清单与查找顺序见
[ffmpeg/README.md](ffmpeg/README.md)。

## NuGet 离线源

`third_party/nuget/` 是 `NuGet.config` 使用的本地包源，供无法访问 nuget.org 的机器还原/构建；
包缓存位于 `.packages/`。它只包含还原产物并被 git 忽略。在线构建不需要它，nuget.org 仍是回退源。

## make-test-recording.py

把 Annex-B H.264/H.265 文件转换为 `.joruvo` 录制，用真实的 scrcpy 流读取器、解码器和渲染器
在没有手机的情况下做端到端验证。需要 `PATH` 中有 `ffmpeg` / `ffprobe`（仅用于确定包边界）。

```powershell
# 1. 生成测试片段（或使用已有的 .h264 文件）
ffmpeg -f lavfi -i "testsrc2=size=1920x1080:rate=60" -t 6 -c:v libx264 `
  -preset veryfast -tune zerolatency -pix_fmt yuv420p -g 60 -bf 0 -f h264 test.h264

# 2. 包装为 .joruvo
python tools/make-test-recording.py test.h264 test.joruvo --fps 60

# 3. 回放
dotnet build Joruvo.slnx
dotnet run --project src\Joruvo.App --no-build -- --file test.joruvo
```

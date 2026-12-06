# FFmpeg shared libraries (win-x64)

播放器通过 **FFmpeg.AutoGen 9.0.1.1** 绑定 FFmpeg 9.x（libavcodec **63**.x）。原生 DLL 不提交到 git；
应用会自动下载到 `%LOCALAPPDATA%\Joruvo\deps\ffmpeg\win-x64`。手动/发布目录放在这里：

```text
tools/ffmpeg/win-x64/
  avcodec-63.dll
  avutil-61.dll
  swscale-10.dll
  swresample-7.dll
  avformat-63.dll      （可选）
```

## 获取方式

使用 BtbN 的 **LGPL shared** 构建（`ffmpeg-n9.1-latest-win64-lgpl-shared-9.1.zip`）：

<https://github.com/BtbN/FFmpeg-Builds/releases>

只解压压缩包 `bin/` 下的 DLL。不要使用 GPL 构建进行再分发——项目的依赖策略要求 LGPL 动态链接
（见仓库 `NOTICE` 与 [依赖与发布](../../docs/依赖与发布.md)）。

`tools/ffmpeg/LICENSE.txt` 是该压缩包附带的许可证文本（LGPL-2.1+）。由于 FFmpeg 是动态链接，
用户可以用自己的构建替换这些 DLL。

## 运行时查找顺序

`FfmpegRuntime.Locate` 依次检查：

1. `--ffmpeg <dir>`（App）/ `FfmpegRuntime.Initialize(dir)`；
2. `JORUVO_FFMPEG` 环境变量；
3. `<app dir>/ffmpeg/win-x64`、`<app dir>/ffmpeg`；
4. 从应用目录向上：`<root>/tools/ffmpeg/win-x64`、`<root>/tools/ffmpeg`；
5. 托管下载目录：`%LOCALAPPDATA%\Joruvo\deps\ffmpeg\win-x64`（或 `JORUVO_DEPS`）。

如果运行时 libavcodec 主版本与 FFmpeg.AutoGen 不匹配（应为 63），启动时会给出明确的 ABI 不匹配
错误，而不是在后续解码时崩溃。

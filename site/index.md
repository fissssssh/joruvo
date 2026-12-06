---
layout: home

hero:
  name: Joruvo
  text: Android 投屏与键位映射
  tagline: 为 Windows 打造。低延迟硬解、12 种映射按钮、投屏内编辑器；不需要 root，不在手机安装任何应用。
  image:
    src: /logo.svg
    alt: Joruvo
  actions:
    - theme: brand
      text: 下载
      link: /download
    - theme: alt
      text: 快速开始
      link: /docs/devices
    - theme: alt
      text: GitHub
      link: https://github.com/fissssssh/joruvo

features:
  - title: 低延迟视频
    details: H.264 / H.265 / AV1，D3D11VA 硬解，交换链直出。无黑边窗口，自动适配旋转与 DPI。
  - title: 键位映射
    details: 把键盘鼠标映射成触摸、摇杆、视角与组合动作。12 种按钮类型，JSON 配置，改完约 300 ms 热加载。
  - title: 投屏内编辑
    details: 按 Ctrl+Shift+E 直接在画面上拖动、缩放、录制按键，不用切出去改 JSON。
  - title: 音频转发
    details: Android 11+ 音频回传，Opus / AAC / FLAC 解码，WASAPI 共享模式播放，音量与缓冲即时调整。
  - title: 无线与配对
    details: USB、Wi-Fi、Android 11+ 配对码、mDNS 发现；还能一键把 USB 会话切换到 Wi-Fi。
  - title: 录制与回放
    details: .joruvo 原始视频流录制，断线重连自动轮转文件；没有设备时也能离线回放调试。
---

## 三步开始

```powershell
# 1. 下载并启动（首次运行会自动获取 adb、FFmpeg 与 scrcpy-server）
#    手机打开「USB 调试」，部分机型还需要「USB 调试（安全设置）」

# 2. 在设备管理器里选中设备，回车开始投屏

# 3. 要用键盘鼠标操作手机界面：F3 → 键位映射 → 选择或编辑一个配置
```

也可以完全跳过设备管理器，直接指定设备：

```powershell
joruvo --serial emulator-5554 --record capture.joruvo
```

## 适用场景

开发调试、录屏演示、讲演与远程协助，以及用键盘鼠标操作手机上的任意界面。完整说明见 [使用场景](/docs/scenarios)。

## 兼容性

| 项 | 要求 |
|---|---|
| 系统 | Windows 10 / 11，x64 |
| 设备 | Android 5.0（API 21）及以上 |
| 音频转发 | Android 11（API 30）及以上 |
| 运行时 | 自包含单文件，不需要预装 .NET |
| 首次运行 | 需要联网下载运行依赖；可提前执行 `joruvo deps` 或手动放置 `tools/` |

## 它不做什么

Joruvo 只做输入映射。它不读写其他进程的数据，不修改设备系统，不针对其他应用提供自动操作，也不加载外部脚本——键位宏只重放当前配置里定义的输入序列。没有账号，没有广告，没有遥测上传。

## 开源

以 **AGPL-3.0** 发布。设备端复用官方 `scrcpy-server`（Apache-2.0），FFmpeg 以 LGPL 动态链接、不随仓库提交、可自行替换。

如果 Joruvo 好用，给仓库点个 Star 就是最好的支持。

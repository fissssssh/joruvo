# Keymap 配置目录

本目录是随程序发布的示例配置。用户配置目录为空时，程序会把 `*.json` 复制到
`%LOCALAPPDATA%\Joruvo\keymaps`（可用 `JORUVO_DATA_DIR` 重定向）。
修改用户目录中的文件会通过 `FileSystemWatcher` 热加载；解析失败时保留上一次成功版本，
并在日志中给出文件路径与行号。

- `example.json`：基础示例（鼠标映射、点按、按住、连点、滑动、宏、`when` 条件）。
- `example-buttons.json`：按钮模型示例（圆形摇杆、相对视角、拖动视角、组合按住、多击、滑动停留）。

完整字段、动作语义与编辑器说明见 [docs/键位映射.md](../docs/键位映射.md)。

## 最小配置

```json
{
  "version": 1,
  "name": "示例",
  "match": { "package": "com.example.app" },
  "priority": 10,
  "canvas": { "mode": "normalized", "orientation": "landscape" },
  "switchKey": "F12",
  "bindings": [
    {
      "key": "F8",
      "type": "fps",
      "at": [0.50, 0.50],
      "radius": [0.20, 0.26],
      "cursorAt": [0.50, 0.50]
    },
    {
      "key": "KeyW",
      "type": "tap",
      "at": [0.30, 0.30],
      "duration": 50,
      "name": "点按 W"
    }
  ]
}
```

- `version` 必须为 `1`；`name` 缺省使用文件名。
- 坐标默认按视频帧归一化（0–1），与窗口大小和 letterbox 无关；`canvas.mode = "absolute"` 时按
  `canvas.width` / `canvas.height` 像素写。
- `match.package` 只在 `--keymap-auto` 时使用；手动选择配置不需要它。
- 未知字段会直接报错；允许注释与尾逗号。

## 动作类型

| type | 主要字段 | 说明 |
|---|---|---|
| `tap` | `at`, `duration`, `hold`, `repeat`, `interval` | 点按；`hold` 松键才抬起，`repeat` 按住连点 |
| `longPress` | `at`, `duration`（默认 650） | 长按，到时自动抬起 |
| `doubleTap` | `at`, `duration`, `interval` | 按下点一次，松键再点一次 |
| `multiTap` | `at`, `count`（2–10）, `interval`, `duration` | 连续点按 `count` 次 |
| `swipe` | `from`, `to`, `duration`, `steps`, `easing`, `hold`, `holdDuration` | 滑动；`holdDuration` 先按住再滑，`hold` 停在终点 |
| `joystick` | `at`, `radius`, `directions`, `strength`, `boostKey`, `smoothing` | 圆形摇杆：四方向键共用一根手指 |
| `fps` | `at`, `radius`, `mode`, `lookMode`, `sensitivity`, `invertY`, `cursorAt` | 进入/退出相对视角模式 |
| `lookPad` | `at`, `radius`, `sensitivity`, `invertY` | 按住后在半径内拖动视角；只在 FPS 模式内生效 |
| `fire` | `at`, `pointer` | 视角模式下按住一个触摸点并同时占用视角 |
| `tapToggle` | `at`, `cursorAt` | 先点一次，再切换视角模式；进入 FPS 时视角手指在第一次鼠标移动时按下 |
| `wheel` | `dx`, `dy`, `at` | 发送滚动事件 |
| `macro` | `steps[]` | 顺序宏，步骤可用 `tap` / `longPress` / `swipe` / `key` / `text` / `wheel` / `macro` 或 `{"wait": ms}` |

> 编辑器只提供前 12 种按钮类型。`key` / `text` 可作为手写绑定，或通过高级 JSON 片段创建。

## 按钮通用字段

`id`、`name`、`comment` / `description`、`key` 或 `keys`（1–8 个触发键）、
`when`（`shift` / `ctrl` / `alt` / `win`，用 `+` 或 `,` 组合）、`pointer`（0–9，省略自动分配）、
`hidden`（`true` 时只在投屏叠加层隐藏，触发与触摸不变，适合屏幕中心的 FPS 键帽）、
`box`（可选 `[宽, 高]`，只控制叠加与编辑器中的按钮尺寸，不改变触摸落点）、
`at` / `from` / `to`、`radius`、`cursorAt`、`duration`、`interval`、`hold`、`repeat` 等。

- `joystick` 的 `radius` 是单值圆半径，按视频短边归一化；`lookPad` / `fps` 用 X/Y 椭圆。
- 同一触发键 + 相同 `when` 只能有一个按钮；同一触发键的候选按 JSON 顺序取第一个命中项，
  因此条件按钮应写在无条件按钮之前。
- 视角手指保留一个指针（默认 0）；其他动作不能显式使用该 id。

## 键码

`key` / `keys` 不区分键盘和鼠标：

```json
{ "key": "KeyW", "type": "tap", "at": [0.3, 0.3], "name": "点按 W" }
{ "key": "MouseLeft", "type": "fire", "at": [0.88, 0.72], "name": "组合按住" }
```

支持 `KeyW` / `A`–`Z`、`Digit1` / `1`、`ArrowUp`、`ShiftLeft`、`ControlRight`、`Space`、`F8` 等；
鼠标键为 `MouseLeft` / `MouseRight` / `MouseMiddle` / `MouseX1` / `MouseX2`
（也可写 `Mouse1`–`Mouse5`）。也接受 `VK:0x57` 或裸 `0x57`。

`keycode` 的语境：

- 普通按钮：字符串表示额外触发键，数字会报错。
- `type: "key"`：`keycode` 是 Android 键码（`"HOME"`、`"BACK"` 或 0–1000），`key` 仍是触发键。
- 宏步骤的 `type: "key"` 必须用 `keycode`；`mouse.*` 的 `type: "key"` 可用 `key` 或 `keycode` 表示 Android 键码。

## 鼠标映射

```json
{
  "mouse": {
    "left": { "type": "tap", "at": [0.88, 0.72], "duration": 40, "hold": true },
    "wheel": { "type": "wheel", "dy": -1.0 }
  }
}
```

- `left` / `right` / `middle` / `x1` / `x2` / `wheel`；`type` 为 `tap` / `longPress` / `key` /
  `text` / `mouseLook` / `none`（`wheel` 键只接受 `wheel`）。
- 按钮使用 `MouseLeft` 等触发键时优先于 `mouse` 节点。
- `mouse.right = { "type": "mouseLook", ... }` 是另一种视角来源，不能与 `fps` 按钮同时配置；
  `mouseLook` 不会开启视角模式，因此只配置它时 `fire` 不生效。

## 视角与摇杆

`fps` 按钮示例：

```json
{
  "key": "F8",
  "type": "fps",
  "mode": "toggle",
  "at": [0.50, 0.50],
  "radius": [0.20, 0.26],
  "lookMode": "recenter",
  "sensitivity": 1.0,
  "invertY": false,
  "cursorAt": [0.50, 0.50]
}
```

- `at` 是相机中心，也是键帽位置；`radius` 是 X/Y 视角范围，单轴最大 0.45，超出画面时围绕
  `at` 对称收缩。
- `lookMode`：`recenter`（默认，到边回中）/ `clamp`（到边停住）/ `unbounded`（越界后按屏幕边缘回中）。
- `sensitivity` 留空为 1.0；`invertY` 留空为关闭。二者只作用于当前按钮。
- `joystick` 始终为圆，`radius` 写一个数字（或等值 `[r, r]`），按视频短边归一化；
  `strength` 是移动距离 = 半径 × `strength`；`boostKey` 与上方向同按时上移距离 ×2；
  `smoothing` 把方向变化插值到目标，0–200 ms；开启 `randomOffset` 时还会按距离限速（约 1.8 × 短边/秒）并走轻微 S 形曲线，0 表示立即到位。

## 拟人随机

根节点 `randomOffset`（默认 `true`）与 `randomOffsetPixels`（默认 `4`，0–32）控制触摸落点、抬指、
点击时长，以及摇杆方向/距离/过渡曲线和滑动路径的随机幅度。设为 `false` / `0` 可得到完全确定的路径。
`fps` / `lookPad` / `wheel` / `key` / `text` 不产生点击落点，不适用。

## 配置与校验

```powershell
# 校验单个文件或目录（错误输出 JSON 路径，语法错误带行号；退出码非 0 表示有错误）
joruvo keymap keymaps

# 程序内：F3 → 键位映射 → “键位配置文件”手动选择 JSON；保存后立即加载
# F12（配置内 switchKey）开关整个键位层；工具栏“切换键位”循环切换配置
# --keymap-auto 是可选的按包名自动切换，手动选择优先
```

未启用、未选择配置或用 `switchKey` 关闭键位层时进入直控：左键触摸/拖动、滚轮、右键 BACK、中键 HOME、X1 多任务、X2 通知栏与键盘输入。键位层激活时只保留左键与滚轮作为触摸回退；右键、中键、侧键与键盘请写进 profile。

## 编辑器

投屏窗口按 `Ctrl+Shift+E` 打开可视化编辑器：以实时画面为背景拖动按钮、缩放手柄、编辑属性与高级
JSON 片段；保存前会重新编译校验。详细操作见 [docs/键位映射.md](../docs/键位映射.md) §9。

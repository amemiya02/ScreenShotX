<div align="center">

<img src="docs/assets/icon.png" width="128" height="128" alt="ScreenShotX 图标">

# ScreenShotX

**截图、标注，然后把它钉在所有窗口之上。**

macOS 与 Windows 上的原生截图贴图工具。

[![CI](https://github.com/amemiya02/ScreenShotX/actions/workflows/ci.yml/badge.svg)](https://github.com/amemiya02/ScreenShotX/actions/workflows/ci.yml)
[![平台](https://img.shields.io/badge/平台-macOS%2014%2B%20%7C%20Windows%2010%2B-blue)](#平台支持)
[![Swift](https://img.shields.io/badge/Swift-6-F05138?logo=swift&logoColor=white)](macos/)
[![.NET](https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet&logoColor=white)](windows/)
[![状态](https://img.shields.io/badge/状态-alpha-orange)](#项目状态)
[![版本](https://img.shields.io/github/v/release/amemiya02/ScreenShotX?label=版本)](https://github.com/amemiya02/ScreenShotX/releases/latest)
[![最近提交](https://img.shields.io/github/last-commit/amemiya02/ScreenShotX?label=最近提交)](https://github.com/amemiya02/ScreenShotX/commits/main)
[![许可证](https://img.shields.io/badge/许可证-MIT-green)](LICENSE)
[![Stars](https://img.shields.io/github/stars/amemiya02/ScreenShotX?style=flat)](https://github.com/amemiya02/ScreenShotX/stargazers)

[English](README.md) · **简体中文**

<img src="docs/assets/macos-capture.png" width="820" alt="macOS 上的截图界面：选区内有矩形、箭头、文字、序号、马赛克和荧光笔标注，下方是工具栏">

</div>

## 它能做什么

按下快捷键，屏幕定格。拖出一个区域，或者直接点击指针下的窗口。在上面画几笔，然后复制、保存，或者贴到屏幕上：贴图是一个没有边框的小窗口，始终浮在其他窗口之上，直到你关掉它。剪贴板里的文字、颜色和图片也能用同样的方式贴出来。

## 功能

**截图**

- 同时定格所有显示器，选区可以跨屏。
- 自动把指针下的窗口作为候选区域；按 Tab 可切换到单个按钮、输入框等界面元素。
- 放大镜显示像素位置和颜色值，按 `C` 复制颜色。
- 键盘像素级控制：以 1 点为单位移动、扩大、缩小选区。
- 截图历史：`,` 和 `.` 在之前的截图间前后切换，选区和标注一并恢复。
- 命令行静默截图，输出到剪贴板、文件或贴图。

**标注**

- 矩形、椭圆、直线、箭头、铅笔、荧光笔、马赛克、模糊、文字、序号和橡皮擦。
- 撤销与重做；滚轮调整粗细；预设颜色。
- 所见即所得：预览和最终输出由同一个渲染器绘制。

**贴图**

- 把截图贴在原位置，或者贴出剪贴板内容：图片、文字、颜色值、图片文件。
- 移动、缩放、调整不透明度、旋转、翻转、缩成缩略图、鼠标穿透。
- 关闭后可恢复；一键隐藏或显示全部；重启后贴图仍在。
- 可以在贴图上标注，并把贴图分组管理。

**其他**

- 常驻菜单栏（macOS）或托盘（Windows），没有主窗口，也不占 Dock。
- 界面提供英文和简体中文，默认跟随系统，切换后无需重启。
- 全局快捷键可配置；提供命令行以便脚本调用；设置保存为可手动编辑的 JSON 文件。
- 可以随手画的白板，以及执行命令的触发角。
- 在本机上识别选区内的文字；macOS 上还能识别二维码和条形码。
- 打印截图或贴图。
- 检查更新，并在你同意后原地安装：下载新版本、校验，然后启动它。
- 数据不离开本机。仅有的网络请求是可关闭的更新检查，以及你选择安装时对新版本的下载。

## 截图

以下截图来自 macOS 版本。

| 贴图浮在其他窗口之上 | 设置 |
|---|---|
| <img src="docs/assets/macos-pins.png" alt="窗口上方的三个贴图：带标注的截图、文字便签和颜色卡片"> | <img src="docs/assets/macos-settings.png" width="360" alt="设置窗口的快捷键页"> |

## 平台支持

两个平台各自原生实现，共享的是行为规范和数据格式，而不是代码。

| | macOS | Windows |
|---|---|---|
| 系统要求 | macOS 14 及以上 | Windows 10 2004 及以上，x64 |
| 技术栈 | Swift 6、AppKit、ScreenCaptureKit | C# / .NET 11（NativeAOT）、Win32、Direct2D |
| 区域截图、窗口识别、放大镜 | ✅ | ✅ |
| 界面元素识别 | ✅ | ✅ |
| 基础标注工具 | ✅ | ✅ |
| 序号、橡皮擦 | ✅ | ✅ |
| 贴图：缩放、不透明度、旋转、翻转、缩略图、鼠标穿透 | ✅ | ✅ |
| 贴图分组、在贴图上标注 | ✅ | ✅ |
| 截图历史 | ✅ | ✅ |
| 白板、触发角、更新检查 | ✅ | ✅ |
| 文字识别、打印、原地安装更新 | ✅ | ✅ |
| 二维码和条形码 | ✅ | — |
| 命令行、快捷键、设置窗口 | ✅ | ✅ |

完整清单（包括尚未完成的部分）见 [docs/platform/macos.md](docs/platform/macos.md) 和 [docs/platform/windows.md](docs/platform/windows.md)。

## 快速开始

### 下载（macOS）

1. 从[最新发布](https://github.com/amemiya02/ScreenShotX/releases/latest)下载 `ScreenShotX-<版本>-macos.zip`，解压后把 `ScreenShotX.app` 移到“应用程序”文件夹。支持 Apple 芯片和 Intel 芯片的 Mac，需要 macOS 14 及以上。
2. 应用尚未经过 Apple 公证，第一次打开会被拦截。打开“系统设置 → 隐私与安全性”，向下滚动并选择**仍要打开**。
3. 按下截图快捷键，按下文说明授予权限。

之后的版本可以自行更新：菜单里的 **Check for Updates…** 会提供 “Install and Restart”，下载新版本、校验并重新启动。更新后 macOS 会再次要求屏幕录制权限。如果列表里 ScreenShotX 的开关已经打开，应用却仍提示没有权限，请在列表中选中 ScreenShotX，用 − 移除，再用 + 重新添加，或在下次截图时重新授权。

### 下载（Windows）

1. 从[最新发布](https://github.com/amemiya02/ScreenShotX/releases/latest)下载 `ScreenShotX-<版本>-windows-x64.zip`，解压到任意位置。需要 Windows 10 2004 及以上、x64，无需安装。
2. 在解压出的文件夹里运行 `ScreenShotX.exe`（旁边的文件要保持在一起），托盘里会出现图标。文件没有签名，第一次启动时 Windows SmartScreen 可能会提示：选择**更多信息**，再选**仍要运行**。
3. 按 `F1` 截图。如果 `F1` 或 `F3` 已被其他程序占用，应用会给出提示；可以在“首选项 → 快捷键”里换成别的键。

之后的版本可以自行更新：更新检查发现新版本时，应用会提供安装并重新启动。它下载新版本，把文件的 SHA-256 摘要与发布页列出的摘要比对，并核对版本号，然后替换程序文件并启动新版本；任何一步失败，正在运行的版本都保持原样。无法替换自身的副本（例如以管理员身份运行的副本）会改为打开下载页。0.1.0 版早于这一功能，因此 0.1.0 的副本需要手动替换文件来更新。

### 在 macOS 上构建

需要 macOS 14 及以上、Xcode 16 及以上（Swift 6）。

```sh
git clone https://github.com/amemiya02/ScreenShotX.git
cd ScreenShotX/macos
Scripts/bundle.sh release
open build/ScreenShotX.app
```

第一次截图时 macOS 会要求**屏幕录制**权限。在“系统设置 → 隐私与安全性”中授权，然后退出并重新打开应用。界面元素识别还需要**辅助功能**权限，其余功能不需要。

Mac 键盘上的 `F1`、`F3` 默认是媒体键，除非打开了“将 F1、F2 等键用作标准功能键”。可以按住 `Fn`，或者在“设置 → 快捷键”里换成别的键。

### 在 Windows 上构建

需要 .NET 11 SDK 和 Visual Studio C++ 生成工具。

```sh
git clone https://github.com/amemiya02/ScreenShotX.git
cd ScreenShotX
dotnet publish windows/src/ScreenShotX.App -c Release -o <输出目录>
```

运行 `ScreenShotX.exe`，托盘里会出现图标。更多说明见 [windows/README.md](windows/README.md)。

## 使用

### 全局快捷键

`Mod` 在 macOS 上是 ⌘，在 Windows 上是 Ctrl。以下快捷键都可以修改。

| 操作 | 默认 |
|---|---|
| 截图 | `F1` |
| 截图，选好区域后立即复制 | `Mod+F1` |
| 自定义截图：输入位置、尺寸和延时 | `Shift+F1` |
| 贴出剪贴板内容，或恢复最近关闭的贴图 | `F3` |
| 隐藏 / 显示全部贴图 | `Shift+F3` |
| 切换贴图分组 | `Mod+F3` |

### 截图时

| 按键 | 操作 |
|---|---|
| `Enter`、`Mod+C`、双击 | 复制选区 |
| `Mod+T`、鼠标中键 | 把选区贴在原位置 |
| `Mod+S` / `Shift+Mod+S` | 另存为… / 快速保存 |
| 方向键 | 选区移动 1 点 |
| `Mod` / `Shift` + 方向键 | 扩大 / 缩小一条边 |
| `C` | 复制指针下的颜色 |
| `,` / `.` | 上一张 / 下一张历史截图 |
| 右键 | 重新选择；再按一次退出 |
| `Esc` | 退出 |

### 贴图上

| 输入 | 操作 |
|---|---|
| 拖动 | 移动 |
| 滚轮 | 缩放 |
| `Mod` + 滚轮 | 不透明度 |
| `1` / `2`、`3` / `4` | 旋转、翻转 |
| `Shift` + 双击 | 缩略图 |
| `Esc`、双击 | 关闭（贴图快捷键可恢复） |
| `Shift+Esc` | 销毁 |
| 右键 | 菜单 |

完整的按键表见 [docs/spec/04-commands-hotkeys.md](docs/spec/04-commands-hotkeys.md)。

### 命令行

应用的可执行文件同时也是命令行客户端。应用运行时，再次启动只会把命令交给正在运行的实例，然后退出。

```sh
screenshotx capture                                   # 开始截图
screenshotx capture --full -o clipboard               # 复制所有显示器，不显示任何界面
screenshotx capture --area 100 100 400 300 -o file:shot.png
screenshotx capture --delay 3 -o pin                  # 3 秒后截图，选区直接贴出
screenshotx pin --text "记得买牛奶" --pos 100 100
screenshotx toggle-pins
```

macOS 上可执行文件是 `ScreenShotX.app/Contents/MacOS/ScreenShotX`，Windows 上是 `ScreenShotX.exe`。`--help` 列出全部命令。

## 项目是怎么组织的

- **规范先行。** [docs/spec/](docs/spec/) 描述产品行为，两个平台都照它实现。行为变更要先于代码、或与代码一起写进规范。每一条都带有来源标记。
- **两套原生应用，不共享代码。** 共享的是规范和数据格式：设置、贴图清单、标注数据在两个平台上完全一致。
- **逻辑有测试。** 每个平台上，凡是不需要窗口就能决定的逻辑都放在核心库里，并有单元测试覆盖。

```
docs/
  spec/            两个平台共用的行为规范
  platform/        各平台的实现说明
macos/             macOS 应用（Swift、AppKit）
windows/           Windows 应用（C#、.NET）
AGENTS.md          贡献者与编码助手的工作规则
```

仓库内的文档、代码注释和提交信息统一使用英文；本文件是 [README.md](README.md) 的中文版本，两者同步维护。

## 项目状态

Alpha 阶段。两个平台的应用都能运行，覆盖“截图、标注、贴图”的日常流程。目前各自只在一台单显示器的机器上验证过，多显示器、不同缩放比例的组合尚未检查。已验证和未验证的内容按平台记录在：[macOS](docs/platform/macos.md)、[Windows](docs/platform/windows.md)。

## 参与贡献

欢迎提交 issue 和 pull request。开始之前：

1. 阅读 [AGENTS.md](AGENTS.md)，其中有平台分工、规范和提交信息的规则。
2. 从 [docs/README.md](docs/README.md) 的规范总览读起，再看对应平台的说明。
3. 涉及行为变更时，在同一个 pull request 里修改 `docs/spec/`。

## 许可

ScreenShotX 以 [MIT 许可证](LICENSE)发布。

<div align="center">

<img src="docs/assets/icon.png" width="128" height="128" alt="ScreenShotX 图标">

# ScreenShotX

**截图、标注，然后把它钉在所有窗口之上。**

macOS 与 Windows 上的原生截图贴图工具。

[![CI](https://github.com/amemiya02/ScreenShotX/actions/workflows/ci.yml/badge.svg)](https://github.com/amemiya02/ScreenShotX/actions/workflows/ci.yml)
[![版本](https://img.shields.io/github/v/release/amemiya02/ScreenShotX?label=版本)](https://github.com/amemiya02/ScreenShotX/releases/latest)
[![许可证](https://img.shields.io/badge/许可证-MIT-green)](LICENSE)

[English](README.md) · **简体中文**

<img src="docs/assets/macos-capture.png" width="820" alt="macOS 上的截图界面：选区内有标注，下方是工具栏">

</div>

## 功能

- **截图**：冻结所有显示器；框选区域或直接选取指针下的窗口；带颜色值的放大镜；键盘逐像素调整；截图历史。Windows 上可滚动截图，把长页面拼成一张图。
- **标注**：形状、箭头、画笔、荧光笔、马赛克、模糊、文字、序号、橡皮擦，可撤销和重做。
- **贴图**：把截图、文字、颜色或剪贴板里的图片钉在所有窗口之上；缩放、旋转、调不透明度、鼠标穿透、分组；重启后贴图仍在。
- **其他**：文字与二维码识别、白板、触发角、打印、命令行、原地更新。界面支持英文和简体中文。除可关闭的更新检查外，数据不离开本机。

## 安装

从[最新发布页](https://github.com/amemiya02/ScreenShotX/releases/latest)下载对应平台的 zip。

**macOS 14 或更高版本**（Apple 芯片和 Intel）：解压后把 `ScreenShotX.app` 移到“应用程序”。应用尚未经过公证，首次启动需在“系统设置 → 隐私与安全性”中点 **仍要打开**。第一次截图时在同一处授予**屏幕录制**权限，然后重新打开应用。如果更新后开关已打开却仍提示没有权限，请在列表中用 − 移除 ScreenShotX，再用 + 重新添加。

**Windows 10 2004 或更高版本，x64**：解压到任意位置，运行 `ScreenShotX.exe`，托盘中会出现图标。如果 SmartScreen 发出警告，选择**更多信息** → **仍要运行**。

之后的版本可以通过应用内的更新检查安装。

## 使用

| 操作 | 默认快捷键 |
|---|---|
| 截图 | `F1` |
| 贴出剪贴板内容，或找回上一张关闭的贴图 | `F3` |
| 隐藏 / 显示所有贴图 | `Shift+F3` |

截图时：`Enter` 复制，`Mod+T` 贴图，`Mod+S` 保存，`Esc` 退出。在 Windows 上按 `L` 可对选区进行滚动截图，按 `H` 显示全部按键。`Mod` 在 macOS 上是 ⌘，在 Windows 上是 Ctrl。在 Mac 键盘上按 `F1` 需同时按住 `Fn`，或在设置中更换快捷键。全部按键见 [docs/spec/04-commands-hotkeys.md](docs/spec/04-commands-hotkeys.md)。

程序本身也是命令行客户端（`--help` 列出所有命令）：

```sh
ScreenShotX capture --area 100 100 400 300 -o file:shot.png
ScreenShotX pin --text "Remember the milk" --pos 100 100
```

## 构建

```sh
# macOS（Xcode 16 或更高版本）
cd macos && Scripts/bundle.sh release && open build/ScreenShotX.app

# Windows（.NET 11 SDK，Visual Studio C++ 生成工具）
dotnet publish windows/src/ScreenShotX.App -c Release -o <输出目录>
```

## 参与贡献

两个平台是各自独立的原生应用，共享行为规格 [docs/spec/](docs/spec/)，不共享代码。开始前请阅读 [AGENTS.md](AGENTS.md)。各平台的实现说明和进度见 [docs/platform/macos.md](docs/platform/macos.md) 和 [docs/platform/windows.md](docs/platform/windows.md)。

## 许可

[MIT](LICENSE)

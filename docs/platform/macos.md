# macOS 实现说明

macOS 开发线在 Mac 上推进，负责 `macos/`、本文件和 `docs/observation-checklist.md`。

## 状态

- 还没有代码。
- 对参照产品 2.11.3 免费版做了不打扰使用的实测，结论已写入规格。需要接管屏幕的交互观察还没做，条目在观察清单里。

## 技术栈

| 方面 | 选择 |
|---|---|
| 语言 | Swift 6 |
| 截屏遮罩、贴图窗口 | AppKit，`NSPanel`（非激活、置顶） |
| 设置等常规界面 | SwiftUI |
| 绘制 | Core Graphics / Core Animation，必要时 Metal |
| 截屏 | ScreenCaptureKit |
| 窗口与元素检测 | `CGWindowList` + Accessibility API |
| 全局快捷键 | Carbon `RegisterEventHotKey` |
| 文字识别 | Vision |
| 分发 | Developer ID 签名 + 公证，官网分发；更新用 Sparkle |

不上架 Mac App Store：界面元素检测依赖辅助功能 API，沙盒内不可用。

最低系统版本初步定为 macOS 14，待原型阶段确认。

## 第一个里程碑

与 Windows 相同的最小闭环：全局快捷键 → 冻结所有屏幕 → 选区 → 复制或贴图。完成标准同 [windows.md](windows.md) 的对应一节，快捷键里的 Ctrl 换成 ⌘，另加：

- 未授予屏幕录制权限时给出明确提示，不能静默截到空画面。
- 前台是全屏应用、菜单栏不可见时仍能触发。
- 运行中接入或拔出外接显示器后，下一次截屏仍然清晰、位置正确。

## 数据位置

`~/Library/Application Support/ScreenShotX/`

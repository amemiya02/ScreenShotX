# ScreenShotX

一个截图 + 贴图工具：截屏、标注，以及把图像或文字钉成置顶的小窗口浮在屏幕上。功能上对标 Snipaste 2，代码、图标、名称、界面文案全部自有。

## 现状

处于规格阶段，还没有应用代码。

| 部分 | 状态 |
|---|---|
| 行为规格 | 初稿完成，约 50 处待实测确认 |
| macOS 实现 | 未开始 |
| Windows 实现 | 未开始，接手说明见 [docs/platform/windows.md](docs/platform/windows.md) |

## 结构

```
docs/
  README.md                 规格总览、来源标记、信息边界
  spec/                     两个平台共同遵循的行为规格
  platform/macos.md         macOS 实现说明
  platform/windows.md       Windows 实现说明与接手指引
  observation-checklist.md  macOS 上还要实测的条目
macos/                      macOS 应用（Swift + AppKit），尚未创建
windows/                    Windows 应用（C# + .NET），尚未创建
AGENTS.md                   给编码助手和协作者的工作规则
```

两个平台各写各的原生实现，不共享代码。共享的是 `docs/spec/` 里的行为规格、数据格式和测试用例。

## 从哪里开始

- 做 Windows：读 [AGENTS.md](AGENTS.md)，再读 [docs/platform/windows.md](docs/platform/windows.md)。
- 做 macOS：读 [AGENTS.md](AGENTS.md)，再读 [docs/platform/macos.md](docs/platform/macos.md)。
- 想了解产品行为：从 [docs/README.md](docs/README.md) 进入。

## 许可

尚未确定开源许可。在确定之前，本仓库内容保留所有权利。

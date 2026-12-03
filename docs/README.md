# ScreenShotX 行为规格

ScreenShotX 是一个独立开发的截图 + 贴图工具，功能上对标 Snipaste 2（下文称“参照产品”）。本目录是两个平台实现共同遵循的唯一行为依据：先改规格，再改代码。

## 范围

- 平台：macOS（先做）、Windows（稍后，由另一条开发线按同一份规格实现）。
- 技术栈：macOS 用 Swift + AppKit；Windows 用 C# + .NET。两端共享的是本规格、数据格式和测试用例，不共享代码。
- 代码、图标、名称、界面文案全部自有，不复用参照产品的任何资源。

## 信息来源与边界

参照产品的许可协议禁止对软件做逆向工程、反编译、反汇编。本规格只使用以下来源：

| 标记 | 来源 |
|---|---|
| `[文档]` | 参照产品的公开文档（基础操作、快捷键、高级设置、命令行、专业版对比、故障排除） |
| `[日志]` | 参照产品的公开更新日志（v1.0 到 v2.11.3）。日志是逐版本的零散记录，早期行为可能已被后续版本改掉，这类条目的可靠度低于 `[文档]`，实现前以实测为准 |
| `[实测]` | 在 macOS 上以普通用户身份运行 2.11.3 免费版看到的界面和行为，以及它写在用户目录下的配置和日志 |
| `[待测]` | 文档没有说清、需要上手操作确认的细节，见 [observation-checklist.md](observation-checklist.md) |
| `[自定]` | ScreenShotX 自己的决定，与参照产品无关或有意不同 |

没有做、也不会做的事：把参照产品的可执行文件加载进反汇编或反编译工具，提取它的翻译文件、图标、音效。

## 文档索引

| 文件 | 内容 |
|---|---|
| [spec/01-capture.md](spec/01-capture.md) | 截屏：触发、选区、窗口与元素检测、放大镜、取色、截图记录、白板 |
| [spec/02-annotation.md](spec/02-annotation.md) | 标注：工具、修饰键行为、文字、二次编辑、调色板、工具条 |
| [spec/03-pin.md](spec/03-pin.md) | 贴图：内容来源、窗口操作、关闭与销毁、分组、备份恢复 |
| [spec/04-commands-hotkeys.md](spec/04-commands-hotkeys.md) | 全局快捷键、内置按键表、命令行接口、托盘 |
| [spec/05-settings-output.md](spec/05-settings-output.md) | 设置项、配置文件、输出格式与文件命名 |
| [spec/06-nonfunctional.md](spec/06-nonfunctional.md) | 性能指标、多显示器与 DPI、权限、数据存放 |
| [observation-checklist.md](observation-checklist.md) | 还需要上手观察的条目（macOS 开发线维护） |
| [platform/macos.md](platform/macos.md) | macOS 的技术栈和里程碑 |
| [platform/windows.md](platform/windows.md) | Windows 的技术栈、里程碑和接手指引 |

工作规则和两条开发线的分工见仓库根目录的 `AGENTS.md`。

## 记号

- `Mod`：主修饰键，macOS 为 ⌘，Windows 为 Ctrl。参照产品的文档以 Ctrl 书写，Mac 版统一换成 ⌘。
- 层级：`免费` / `专业` 指该功能在参照产品里属于免费版还是专业版，只用来说明来源。ScreenShotX 是否分版本尚未决定。
- 优先级：`P0` 最小可用闭环（热键 → 冻结截屏 → 选区 → 复制 / 保存 / 贴图）；`P1` 日常使用必需；`P2` 进阶功能。优先级是初稿建议，可调整。

## 当前状态

- 文档来源已全部读完并写入规格。
- 实测只完成了不打扰使用的部分（应用元数据、配置与历史目录结构、日志里的耗时）。需要接管屏幕的交互观察（截屏界面、标注工具条、贴图操作、首选项各页）尚未进行，条目列在观察清单里。

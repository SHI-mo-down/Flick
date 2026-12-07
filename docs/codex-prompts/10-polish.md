# 第四轮：把剩下的"系统味"打磨掉

用户出门了，这一轮要交出一版能直接用的观感。以下是四处明确的问题，**你来做视觉决策**。

## 1. 设置页的档位选择器还是 WPF 默认灰色下拉框

现在 `CleanModeSelector` 是个默认 `ComboBox`，在暖色卡片里像贴了块 Windows 98。

改成**三段式选择器**：温和 / 标准 / 彻底，三个选项并排（或竖排三行），
选中项用珊瑚浅底 + 珊瑚文字 + 加粗，未选中项透明底 + 次要文字色。
每档下面保留现有的一句话说明（说明文案可以精简，但必须说清"要不要管理员"）。

硬性要求：
- `x:Name="CleanModeSelector"` **必须保留**（验收脚本 grep）
- 实现用 `RadioButton`（三个，带自定义模板）或 `ToggleButton` 组，**不许再出现 `ComboBox`**
- 选中/未选中对比度 ≥ 3:1（对背景）
- 切换时有 120–160ms 过渡

## 2. 右键菜单还是系统默认灰菜单

`MainWindow` 里 `Card.ContextMenu = BuildMenu()` 用的是 WPF 默认 `ContextMenu`（方角灰底）。
改成和卡片同一套语言：圆角 10、纸底 `#FCF9F2`、1px `#E7DED0` 描边、
菜单项 11 DIP、hover 时珊瑚浅底。

用自绘 `Popup`（`AllowsTransparency=True`、`StaysOpen=False`）实现，不要再用 `ContextMenu`。
菜单项：设置 / 暂停剪贴板提示 / 释放自身内存 / 退出 FLICK。
点空白处要能关掉；Esc 也要能关。

**注意**：竖轨窗口是 `WS_EX_NOACTIVATE`，Popup 拿焦点可能有问题。
如果 Popup 收不到 Esc，就至少保证"点空白关闭"可用，并在报告里说明。

## 3. 没有托盘图标

现在唯一的退出方式是右键竖轨。一旦竖轨被全屏隐藏或跑到屏幕外，用户就没法退出。

补一个托盘图标（`Shell_NotifyIcon` P/Invoke，不要引 WinForms）：
- 图标：16×16，珊瑚橘圆角方块 + 白色小方块阵列，和竖轨呼应。用代码画（`System.Drawing` 或 WPF 渲染到位图），不要外部文件。
- 左键单击：显示/隐藏竖轨（如果竖轨被全屏隐藏，强制显示一次）
- 右键：和卡片菜单同一套项
- tooltip：`FLICK · 内存 {percent}%`（每秒更新，但**不要**每秒重建图标，只改 tooltip）

## 4. 上膛态我抓不到，加个预览开关

上膛只在拖动过程中存在，我的截图工具抓不到，导致无法验收。

加一个环境变量开关：`FLICK_ARMED=1` 启动时，竖轨**直接以"上膛"态显示**（不进入拖动逻辑，只是把视觉状态设成上膛）。这样我能截图核对。
- 不设这个变量时行为完全不变
- 这个开关只影响视觉状态，不影响任何交互

## 5. 硬约束（不许破）

| 项 | 要求 |
| --- | --- |
| 卡片尺寸 | 宽 52 DIP、高 ≤ 270 DIP |
| 方块 | 每项 6 格，宽高比 4.2:1（±0.2） |
| 空槽颜色 | 浅色（相对亮度 ≥ 0.45） |
| 贴边直角 | `ApplyDockCorners` 保留 |
| 可见热区 | 继续禁止 `_hotZone.Present(` |
| 性能 | 拖动 P95 不许退化到 17ms 以上（有探针：`FLICK_FRAME_LOG=1`） |
| 依赖 | 零第三方包 |
| 构建 | `dotnet build -c Release` 0 错误 |

## 6. 交付物

| 路径 | 内容 |
| --- | --- |
| `src/Flick.App/SettingsWindow.xaml` / `.xaml.cs` | 分段选择器 |
| `src/Flick.App/MainWindow.xaml.cs` | 自绘菜单 + `FLICK_ARMED` 预览 + 托盘联动 |
| `src/Flick.App/TrayIcon.cs`（新建） | 托盘图标 |
| `docs/16-打磨说明.md` | 报告 |

## 7. 报告 `docs/16-打磨说明.md`

1. 分段选择器怎么做的、选中/未选中对比度是多少
2. 自绘菜单在 `WS_EX_NOACTIVATE` 窗口上的实际表现（Esc 能不能关）
3. 托盘图标怎么画的、左键右键各是什么行为
4. 上膛态最终用了哪些属性（数值）
5. 已知局限

## 8. 完成判定（硬规则）

```
node scripts/qa/fire.mjs polish
```

脚本会检查：`CleanModeSelector` 仍在、**`SettingsWindow.xaml` 里不再有 `ComboBox`**、
**`MainWindow.xaml.cs` 里不再有 `new ContextMenu()`**、`TrayIcon` 相关符号存在、
`FLICK_ARMED` 出现、`CellCount = 6`、`ApplyDockCorners`、空槽浅色、卡片宽 ≤ 54、
不含 `_hotZone.Present(`、`dotnet build` 0 错误、报告存在。

**只有出现 `TRIGGER_FIRED` 才算完成。** 严禁手写 `docs/trigger/*.done.json`。

## 9. 注意

- 构建前 `taskkill /F /IM Flick.exe`。
- 托盘图标要在**没有资源文件**的前提下画出来（纯代码生成位图）。
- 改完自己跑 `dotnet build` 确认 0 错误，再跑一次 `FLICK_FRAME_LOG=1` 的拖动，确认 P95 没退化。

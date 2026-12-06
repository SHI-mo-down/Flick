# 阶段二：把交互设计写成真的 WPF 代码

## 0. 背景

`docs/09-交互设计探索.md` 里的方案已经由我（lead）冻结，**按它实现，不要再改方向**。
`src/Flick.App` 里是已经能跑的 v1，你要在它上面加东西，不许推倒重来，也不许弄坏现有行为。

现有行为（回归时必须仍然成立）：
- 竖轨常驻右缘、垂直居中，`WS_EX_TOOLWINDOW` + `WS_EX_NOACTIVATE`
- 6 格方块 CPU/内存，珊瑚→深红按位置上色
- 剪贴板字数（文本/文件/图片），不存内容
- FLICK 按钮：逐进程 EmptyWorkingSet，免提权，跳过前台与系统进程
- 「写回中…」1.2 秒后报真实释放量
- 自身内存启动后自动释放
- 全屏应用时自动隐藏

## 1. 这一轮要加的四件事

### 1.1 单实例（先做，否则会出现两条竖轨）

启动时用命名 Mutex `Local\FLICK_SINGLE_INSTANCE`，已存在就直接退出（已点上来的实例保留）。

### 1.2 拖动 + 吸附 + 位置记忆

按 `docs/09` §1 实现：

- 左键在竖轨任意非按钮区域按下 → 捕获鼠标；累计位移 ≥ **6 DIP** 才进入拖动态
- 拖动态：窗口 `Left/Top` 跟手；卡片缩放到 **1.03**、阴影加深，`120ms cubic-bezier(.2,.8,.2,1)`
- 松手：落在中央热区 → 打开设置；否则吸附到**最近的水平侧边**（左/右），`180ms` 回弹，卡片缩放回 1
- 可见卡片离工作区边缘 **20 DIP**
- 位置持久化：记住 `屏幕标识 + 左/右侧 + 纵向归一化位置(0..1)`；无记录时沿用"主屏右侧居中"
- 换分辨率/DPI/拔屏：用新工作区重算并钳制，不许落到屏幕外
- 拖动中途丢失捕获 / 进入全屏隐藏 → 回原位

**注意**：FLICK 按钮上的按下不能触发拖动。拖动开始后即使指针经过按钮再松手，也不能执行清理。

### 1.3 中央热区

按 `docs/09` §2 实现，新建 `HotZoneWindow`：

- 尺寸 **224×232 DIP**，圆角 16，居中于**指针所在显示器的工作区**
- 样式：1.5 DIP 珊瑚色虚线边框 + 极淡暖色填充 + 中间两行字
  - 常态：`拖到这里` / `松开打开设置`
  - 命中：边框变实线、填充加深、加一层柔光，文案变 `松开打开设置`（单行、加粗）
- 窗口属性：`Topmost`、`ShowInTaskbar=false`、`AllowsTransparency=true`、**不激活**（加 `WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE`）、空区域鼠标穿透
- 出现：拖动确认后延迟 **120ms**，淡入 **140ms**
- 命中判定：**竖轨中心点**落在热区矩形内（边界算命中），由拖动控制器自己算，不依赖窗口命中测试
- 移出即撤销高亮（120ms 复原）
- 松手/取消/丢失捕获 → 淡出 140ms 后隐藏

### 1.4 设置页 `SettingsWindow`

按 `design/settings/settings-a.html`（方案 A · 分组卡片）1:1 复刻：

- **320×420 DIP**（外面再多 12 DIP 透明边给阴影），圆角 **16**，底 `#FAF9F5`，卡片内白 `#FFFFFF`
- 标题「设置」+ 右上角 `×`
- 分组一「常驻偏好」：
  - 开机自启（开关）—— 副标题「登录 Windows 后启动 FLICK」
  - 剪贴板提示（开关）—— 副标题「在竖轨显示剪贴板摘要」
- 分组二「内存清理」：
  - 说明文字：「只清理当前用户的后台进程。不会动前台进程和系统进程。」
  - 按钮「释放自身内存」
- 页脚：左 `FLICK 0.1.0`，右按钮「退出 FLICK」（珊瑚色文字、浅珊瑚底）
- **控件命名必须精确**（验收脚本会 grep）：
  `x:Name="AutostartToggle"`、`x:Name="ClipboardToggle"`、`x:Name="QuitButton"`
- 打开：从 0.94 倍、下移 8 DIP、透明，到自然状态，**220ms**
- 关闭（点 × 或 Esc）：透明 + 1→0.98 缩放 + 下移 4 DIP，**160ms**
- 关闭后把焦点还给打开前的窗口
- 这个窗口**要能接收键盘焦点**（不要加 `WS_EX_NOACTIVATE`）

### 1.5 打开设置的两个入口

1. 中央热区松手（见上）
2. **右键竖轨 → 菜单第一项「设置」**，并在菜单里加一行灰色小字提示「也可拖到屏幕中央」

### 1.6 开机自启

新建 `Services/AutoStart.cs`：

- 注册表 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，值名 `FLICK`
- 内容为带引号的 exe 绝对路径：`"C:\path\Flick.exe"`
- `IsEnabled()` / `Enable()` / `Disable()`，失败返回 false
- 开关写失败时**保留原状态**并在设置页就地显示一行提示（不要弹窗）
- **默认关闭**

### 1.7 设置持久化

新建 `Services/AppSettings.cs`：

- 存到 **`%APPDATA%\FLICK\settings.json`**（用户要求配置可见可审计，不要用注册表）
- JSON 字段：`autostart`、`clipboardEnabled`、`dockSide`、`dockScreenKey`、`dockVertical`（0..1）
- 读写失败要静默降级（用默认值），不许崩

## 2. 动画清单（照做，用 WPF Storyboard / DoubleAnimation）

| 元素 | 属性 | 时长 | 缓动 |
| --- | --- | --- | --- |
| 竖轨抬起 | ScaleTransform 1→1.03 | 120ms | CubicEase EaseOut |
| 竖轨跟手 | Window.Left/Top | 立即 | 无 |
| 吸附回弹 | Left/Top → 目标 + Scale 1.03→1 | 180ms | CubicEase EaseOut |
| 热区淡入 | Opacity 0→1 | 延迟 120ms，淡入 140ms | CubicEase EaseOut |
| 热区高亮 | 两个边框交叉淡变 + 文案切换 | 140ms | CubicEase EaseOut |
| 设置打开 | Opacity + Scale 0.94→1 + TranslateY 8→0 | 220ms | CubicEase EaseOut |
| 设置关闭 | Opacity→0 + Scale→0.98 | 160ms | CubicEase EaseIn |
| 开关 | 旋钮横移 16 DIP + 底色变化 | 160ms | CubicEase EaseOut |
| 按钮按下 | Scale 1→0.98 | 80ms | CubicEase EaseOut |

**如果系统开启了「减少动态效果」**（`SystemParameters.ClientAreaAnimation == false`），全部动画时长归零，直接到位。

## 3. 交付物

| 路径 | 内容 |
| --- | --- |
| `src/Flick.App/HotZoneWindow.xaml` / `.xaml.cs` | 中央热区 |
| `src/Flick.App/SettingsWindow.xaml` / `.xaml.cs` | 设置页 |
| `src/Flick.App/Services/AutoStart.cs` | 注册表自启 |
| `src/Flick.App/Services/AppSettings.cs` | %APPDATA% 持久化 |
| `src/Flick.App/MainWindow.xaml.cs`（改） | 拖动、吸附、热区联动、菜单 |
| `docs/11-v1.1-实现说明.md` | 交付说明 |

## 4. 硬性要求

- **必须能 `dotnet build -c Release` 通过**，0 错误
- 不许引入任何 NuGet 包（保持零第三方依赖）
- 不许破坏 §0 里的现有行为
- 所有尺寸用 DIP，PerMonitorV2 下不许糊
- 代码注释用中文，风格跟现有文件一致
- 每个文件开头写一句话说明它负责什么

## 5. 完成判定（硬规则）

```
node scripts/qa/fire.mjs settings-impl
```

脚本会检查：四个新文件存在、`dotnet build -c Release` 返回 0、
设置页里有 `AutostartToggle` / `ClipboardToggle` / `QuitButton`、
`AutoStart.cs` 里真的有 `CurrentVersion\Run`、`AppSettings.cs` 里真的有 `AppData`、
设置页 XAML 用了 `#D97757` 与 `#FAF9F5`、菜单里有「设置」、编译产物存在。

**只有出现 `TRIGGER_FIRED` 才算完成。** 编译不过就别写哨兵，继续改。
**严禁手写 `docs/trigger/*.done.json`。**

## 6. 报告 `docs/11-v1.1-实现说明.md` 要写

1. 每个新文件负责什么，一句话
2. 拖动/吸附/热区/设置四处的关键实现选择（例如热区窗口怎么做到鼠标穿透）
3. **哪些地方和 `docs/09` 的规格有出入**，为什么（诚实写）
4. 已知局限：多屏、混合 DPI、任务栏位置（上下/左右）这些边界你不知道是否处理干净了，就写出来
5. 下一步建议

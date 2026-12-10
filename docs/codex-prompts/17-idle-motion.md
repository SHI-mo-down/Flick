# 第十一轮：把闲置态切换做成真正的连续动画

## 0. 用户反馈

「静默状态的转变动画不够丝滑。」

## 1. 现在的实现为什么卡

`MainWindow.SetIdle()` 里是这样的：

```csharp
if (idle)
{
    SetIdleLayout(true);      // ← 立刻把胶囊/标签/按钮 Collapsed + UpdateLayout()
    _idleClipEdge = GetScreenEdge(monitor);
}
SnapTo(target, IdleSlideDuration);   // ← 只对窗口位置做动画
```

所以实际观感是：**高度瞬间从 251 DIP 塌到 162 DIP（一帧跳完），然后才开始横向滑出。**
两段动作在时间上错开，而且高度那一下是硬切——这就是"不丝滑"的根因。

## 2. 要做成什么样

**一次切换 = 一条时间线**，高度和横向位移同时进行、共用缓动：

```
t=0      内容（胶囊/标签/按钮）开始淡出 + 高度开始收缩
t=0      窗口开始向屏幕外滑
t≈260ms  内容已隐藏，高度到达 162 DIP，横向到达半隐藏位置
```

- 高度和位移**必须同时开始**，不许"先塌再滑"
- 不许出现单帧跳变（见下面的量化标准）
- **不许用 Scale 缩放**（整窗缩放会把圆角、字号一起拉变形）
- 竖直中心全程不变

## 3. 实现建议（方向别改，细节你定）

- 让 `SizeToContent` 跟着布局走：把要隐藏的四块（胶囊、CPU 标签、内存标签、FLICK）**高度动画到 0**
  并同步淡出，布局高度就会每帧连续收缩，窗口高度自然跟随
- 横向位移继续用现有的 `SnapTo`，但**时长与缓动必须和高度动画一致**
- 淡出比高度收缩早一点点结束（例如 0→140ms 淡出，0→260ms 收缩），避免文字被压扁时还看得见
- 展开时反向执行同样的时间线

## 4. 可测量的验收线（我会真机跑）

### 4.1 加一个动作探针

新增环境变量 `FLICK_MOTION_LOG=1`：启用后，**每次闲置态切换**把逐帧数据写到
`%TEMP%\flick-motion.log`，格式：

```
# 每次切换一段，段之间空行
0,251,0
8,247,1.2
16,240,3.1
...
```

每行 `毫秒,窗口高度DIP,相对常态位置的横向偏移DIP`。
用 `CompositionTarget.Rendering` 采样即可。

### 4.2 达标线

| 指标 | 要求 |
| --- | --- |
| 切换总时长 | 220–320 ms |
| 采样帧数 | ≥ 12 帧（60Hz 下 260ms 约 15 帧） |
| **单帧最大高度变化** | ≤ 总高度差的 **12%**（即 251→162 共 89 DIP，单帧不超过 ~10.7 DIP） |
| **单帧最大横向变化** | ≤ 总位移的 **12%**（26 DIP 位移，单帧不超过 ~3.1 DIP） |
| 高度与位移的起始时刻差 | ≤ 1 帧（16ms） |
| 竖直中心漂移 | ≤ 1 DIP |
| Scale 缩放 | 全程无 |

## 5. 不许破的

| 项 | 要求 |
| --- | --- |
| 标准态 | 251 DIP 附近、胶囊/底板/标签/按钮齐全，视觉不变 |
| 闲置态 | 卡片宽 52 DIP、可见 26 DIP、高 162 DIP、只剩两组格子 |
| 格子 | 6 格、38×10 DIP、4.2:1 |
| 贴边直角 | `ApplyDockCorners` 保留 |
| 禁用 | 不许 `ComboBox`、不许 `_hotZone.Present(` |
| 依赖 | 零第三方包 |
| 构建 | `dotnet build -c Release` 0 错误 |

## 6. 交付物

| 路径 | 内容 |
| --- | --- |
| `src/Flick.App/MainWindow.xaml` / `.xaml.cs` | 动画重做 + 动作探针 |
| `design/refine/idle-motion.html`（新建） | 时间线示意：0 / 80 / 160 / 260ms 四帧并排，标注高度与位移进度 |
| `docs/25-闲置过渡动画.md` | 报告 |

## 7. 报告要写

1. 时间线参数（各阶段起止、属性、缓动）
2. 你实测的逐帧数据（贴几行 log）
3. 单帧最大变化量是多少，是否满足 12% 的线
4. 已知局限（例如：低性能机器上帧率不足时的表现）

## 8. 完成判定（硬规则）

```
node scripts/qa/fire.mjs idle-motion
```

脚本会检查：`MainWindow.xaml.cs` 含 `FLICK_MOTION_LOG`、含 `Idle`、`CellCount = 6`、
`ApplyDockCorners`；`SettingsWindow.xaml` 不含 `ComboBox`；不含 `_hotZone.Present(`；
空槽仍是浅色；卡片宽 ≤ 54；`dotnet build -c Release` 0 错误；参考稿可渲染；报告存在。

**只有出现 `TRIGGER_FIRED` 才算完成。** 严禁手写 `docs/trigger/*.done.json`。

## 9. 注意

- 构建前 `taskkill /F /IM Flick.exe`（正从 `%LOCALAPPDATA%\FLICK` 运行）
- 不要动 `Services/`、托盘、计划任务、图标资源
- 探针必须默认关闭，只在环境变量存在时写日志

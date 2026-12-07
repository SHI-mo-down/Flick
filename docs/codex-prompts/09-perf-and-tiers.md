# 第三轮：上膛更明显 + 拖动不掉帧 + 内存清理分档

## 0. 三条用户反馈

1. **「变化不够明显」** —— 现在的上膛态（一圈珊瑚描边 + 按钮变文字）太弱，看不出来。
2. **「感觉性能不强，有点掉帧」** —— 拖动时手感不顺。
3. **「内存优化是不是没有全量复刻 PCL？可以出个设置选择内存清理措施；我是固态硬盘，PCL 的清理不会卡顿。」**

这三条一起做。UI 部分你做决策，我（lead）只给可测量的验收线。

## 1. 我量到的性能基线（你改完要打平）

拖动一次（约 750ms，61 帧）的帧间隔实测：

```
平均 12.3 ms   P50 11.2 ms   P95 30.9 ms   最大 39.4 ms
```

平均约 81fps 看着还行，但 **P95 30.9ms / 最大 39.4ms** 就是用户说的"掉帧"——
每 60 帧左右就有一两次 2 倍耗时的卡顿。

**改造目标：拖动全程 P95 ≤ 17ms，最大 ≤ 32ms，平均不掉到 60fps 以下。**

代码里已经有探针：设置环境变量 `FLICK_FRAME_LOG=1` 启动，拖一次，
结果写到 `docs/tmp/frames.txt`。**你要自己跑一次对比前后。**

性能上最可疑的是 `Card` 上的 `DropShadowEffect`（`AllowsTransparency` 的层窗口 + 位图阴影，
每次窗口移动都要重算）。你可以：

- 去掉 `DropShadowEffect`，改用更便宜的替代（例如外圈半透明描边、或干脆不要阴影）
- 拖动态临时关掉阴影，松手再开
- 任何其他你测出来更快的做法

不要为了性能牺牲"卡片要有柔和边缘"这个观感，但**优先保帧率**。

## 2. 上膛态要一眼可辨

现在只有描边+文字。要明显加强，但**不许改变卡片尺寸**（否则贴边位置会跳）。

要求同时具备至少三项变化，且进入/退出都有 140–200ms 动画：

- 整条卡片明显放大（建议 1.08–1.12）
- 外围出现明显的珊瑚色光晕（比现在粗一档、亮一档）
- 卡片底色或分组面板整体偏向珊瑚浅色
- 底部按钮区变成明确的行动提示（文案见下）
- 可选：加一次短促的"脉动"（scale 1.0→1.10→1.08）

卡片只有 52 DIP 宽，六个字塞不下。「松开打开设置」请拆成两行（`松开` / `打开设置`），
字号可以小到 8–9 DIP；或者用 `松开` + 一个下箭头图标。**你决定，但要能读懂。**

## 3. 内存清理分档（这是本轮重点）

### 3.1 现在的实现

只有 T1：对"同用户、非前台、非系统"的进程逐个 `EmptyWorkingSet`，免提权，释放量有限。
**用户说得对，这不是 PCL 的全量。**

### 3.2 要做的三档

| 档位 | 内容 | 提权 | 预期效果 |
| --- | --- | --- | --- |
| **gentle（默认）** | 现在的 T1：逐进程 `EmptyWorkingSet` | ❌ | 中等，只动后台进程 |
| **standard** | T1 + 全局清低优先级备用列表 | ✅ | 腾空缓存，任务管理器数字变化小 |
| **thorough** | T1 + 全局清空备用列表 + 清空工作集 + 刷修改列表 + 收缩文件缓存（**PCL 全量**） | ✅ | 数字大幅下降，代价是页被挪到分页文件 |

### 3.3 全局操作的准确 API（我实测过，照着写）

```csharp
// SystemMemoryListInformation = 80
//   MemoryEmptyWorkingSets          = 2   （需要 SeProfileSingleProcessPrivilege）
//   MemoryFlushModifiedList         = 3   （同上）
//   MemoryPurgeStandbyList          = 4   （同上）
//   MemoryPurgeLowPriorityStandbyList = 5 （同上）
[DllImport("ntdll.dll")]
static extern int NtSetSystemInformation(int infoClass, ref int info, int length);
```

收缩文件缓存用 `kernel32!SetSystemFileCacheSize(-1, -1, 0)`（需要 `SeIncreaseQuotaPrivilege`）。

实测：非管理员调用返回 `0xC0000061 (STATUS_PRIVILEGE_NOT_HELD)`，所以**必须提权**。

### 3.4 提权怎么做（重要，别做成 UAC 狂魔）

- 不要在启动时要管理员。**只有用户点了 standard/thorough 才提权。**
- 做法：提权时用 `ProcessStartInfo { UseShellExecute = true, Verb = "runas" }`
  把**自己**带参数重新拉起：`Flick.exe --clean <mode> --result "<临时文件路径>"`。
- 提权实例：开特权 → 执行 → 把结果（释放字节数、各子项）写进那个临时文件 → 退出。
- 父进程：等它退出 → 读结果 → 按现有"写回中…1.2s→报数"的节奏展示。
- 用户点了 UAC 的「否」：**不要崩、不要循环提权**，就地显示一行"已取消"。
- 临时文件放 `%TEMP%`，用完删掉。

### 3.5 设置页要加一个三选一

- 控件命名必须是 `x:Name="CleanModeSelector"`（验收脚本会 grep）
- 三档各自带一句人话说明，例如：
  - 温和：只清理后台进程，不需要管理员
  - 标准：额外清空系统缓存，需要管理员
  - 彻底：PCL 同款全量，页会被挪到分页文件，机械硬盘会卡顿；**固态硬盘影响很小**
- 选择持久化到 `settings.json` 的 `cleanMode` 字段（`gentle` / `standard` / `thorough`），默认 `gentle`
- FLICK 按钮点击时按当前档位执行

## 4. 硬约束（不许破）

| 项 | 要求 |
| --- | --- |
| 卡片尺寸 | 宽 52 DIP、高 ≤ 270 DIP（不许因为加控件而变高） |
| 方块 | 每项 6 格，宽高比 4.2:1（±0.2） |
| 空槽颜色 | 必须是**浅色**（相对亮度 ≥ 0.45），不许回到近黑 |
| 贴边直角 | `ApplyDockCorners` 保留 |
| 可见热区 | 不许恢复（`_hotZone.Present(` 继续禁止出现） |
| 配色 | Claude 暖色系，珊瑚橘 `#D97757` 是唯一强调色 |
| 依赖 | 零第三方包 |

## 5. 交付物

| 路径 | 内容 |
| --- | --- |
| `design/refine/rail.html`（改） | 参考稿：常态 / 上膛 并排 + 3× 细节 + 色值对比度表 |
| `src/Flick.App/MainWindow.*` | 上膛加强 + 性能优化 |
| `src/Flick.App/Services/MemoryCleaner.cs` | 三档实现 + 全局 API |
| `src/Flick.App/Program.cs` 或入口 | `--clean <mode> --result <file>` 提权分支 |
| `src/Flick.App/SettingsWindow.*` | 三选一选择器 |
| `src/Flick.App/Services/AppSettings.cs` | 增加 `cleanMode` |
| `docs/15-分档清理与性能.md` | 报告 |

## 6. 报告 `docs/15-分档清理与性能.md` 要写

1. 三个档位各自的预期释放量与风险（诚实写，不要吹）
2. 提权链路怎么设计的，UAC 取消时会怎样
3. **性能：改造前后各跑一次探针，把两组 `frames.txt` 的数据贴出来对比**
4. 上膛态具体改了哪些属性（逐条列数值）
5. 已知局限（例如：提权实例的窗口闪烁、多次提权的体验）

## 7. 完成判定（硬规则）

```
node scripts/qa/fire.mjs perf-tiers
```

脚本会检查：关键文件存在、`NtSetSystemInformation` 与 `runas` 出现在源码里、
`CleanModeSelector` 在设置页 XAML 里、`CellCount = 6`、`ApplyDockCorners` 仍在、
空槽仍是浅色、卡片宽 ≤ 54、源码不含 `_hotZone.Present(`、
`dotnet build -c Release` 返回 0、参考稿可渲染、报告存在。

**只有出现 `TRIGGER_FIRED` 才算完成。** 严禁手写 `docs/trigger/*.done.json`。

## 8. 注意

- 构建前先 `taskkill /F /IM Flick.exe`。
- 提权相关代码要能在**非提权**运行时正常编译和运行（只是那两档执行失败）。
- 不要让提权实例也创建竖轨窗口。

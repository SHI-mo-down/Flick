# 第五轮：重做设置页 + 干掉重复 UAC

## 0. 用户的两条反馈

1. **「设置页面的 UI 有点难看。」**
2. **「选择全量后会有弹窗确认一系列的，能解决吗？」**
   —— 现在每次按「彻底」档都走 `ProcessStartInfo { Verb = "runas" }`，所以每点一次弹一次 UAC。

**UI 由你主导**，我（lead）只给可测量验收线。UAC 改造按下面的方案执行，不许改方案。

---

## 1. 设置页重做（视觉）

### 现状问题（我的判断，供参考）

- 320×420 里塞了 3 组内容 + 页脚，垂直节奏乱：标题、分组标题、行、说明、按钮的字号和间距各自为政
- 开关是自绘的但轨道偏小，和三段式选择器的圆角不在一个体系
- 「释放自身内存」和「退出 FLICK」两个按钮一个灰一个珊瑚，权重混乱
- 分段选择器三列文字挤，说明文字长短不一导致底部不齐

### 硬约束

| 项 | 要求 |
| --- | --- |
| 卡片尺寸 | **320 × 420 DIP**（可以到 320×440，不能更宽） |
| 圆角 | 卡片 16，内部控件 8–10 |
| 配色 | 沿用 `#FAF9F5` / `#FFFFFF` / `#D97757` / `#1F1E1D` / `#6E6B64` / `#E8E3D9` |
| 间距 | **所有垂直间距必须是 4 的倍数**（4/8/12/16/20/24） |
| 控件 | 不许用任何系统默认控件（`ComboBox` / `ContextMenu` / `MenuItem` / `Separator` 都不许） |
| 主操作 | 全页只允许一个「主操作」视觉权重（珊瑚实底或珊瑚描边），其余都是次要 |
| 字号阶梯 | 只允许 4 档，例如 10 / 11 / 13 / 17（自己定，但要一致） |

### 可测量验收线（我会按像素量）

| 项 | 底线 |
| --- | --- |
| 正文/说明文字 ↔ 卡片底 | ≥ 4.5 : 1 |
| 次要文字（副标题/版本号）↔ 卡片底 | ≥ 3.5 : 1 |
| 选中段珊瑚底 ↔ 未选中段透明底（两者可视差异） | ≥ 1.6 : 1 |
| 开关轨道（开）↔ 轨道（关） | ≥ 2.0 : 1 |

### 内容保持

常驻偏好（开机自启 / 剪贴板提示）、内存清理（三档选择器 + 档位说明 + 「释放自身内存」）、
页脚（版本号 + 退出）。可以重排、可以精简文案，但这四块语义不能丢。

---

## 2. 去掉重复 UAC：改成一次性计划任务

### 目标

第一次启用「标准」或「彻底」档时授权一次；**之后每次按 FLICK 都不再弹 UAC。**

### 做法（照此实现，不要改成别的方案）

1. **新增 `Services/ElevatedClean.cs`**，负责三件事：
   - `IsTaskInstalled()`：检查计划任务是否存在
   - `InstallTask()`：提权一次，创建计划任务
   - `RunTask(mode)`：静默触发任务并等待结果

2. **计划任务规格**
   - 任务名：`FLICK\ElevatedClean`
   - 动作：`"<exe 绝对路径>" --clean-run "<请求文件>" "<结果文件>"`
   - 用 `RunLevel = Highest`（对应 `schtasks /rl HIGHEST`）
   - 允许按需触发（不要触发器，只手动 run）
   - 创建方式：用 `schtasks.exe /create /tn "FLICK\ElevatedClean" /tr "<命令行>" /sc once /st 00:00 /rl HIGHEST /f`
     （`/sc once` 只是为了能创建，实际靠 `/run` 触发）

3. **首次授权流程**
   - 用户在设置页打开「启用彻底清理」时：`Process.Start(new ProcessStartInfo(exe, "--install-task") { Verb = "runas", UseShellExecute = true })`
   - `--install-task` 分支：创建任务 → 写一个结果文件 → 退出
   - 用户点了 UAC「否」：不崩、不循环，设置项**保持关闭**并就地显示「已取消」

4. **日常清理流程（不再有 UAC）**
   - 主程序写 `%TEMP%\flick-clean-request.json`（含 mode）
   - `schtasks /run /tn "FLICK\ElevatedClean"`
   - 轮询结果文件（最长 5 秒），读到就按现有「写回中…→报数」的节奏展示
   - 超时或失败：显示「提权清理未响应」，并回落到 T1（温和档）保证按钮永远有反馈

5. **--clean-run 分支**
   - 开特权 → 按 mode 执行全局操作 → 把结果（释放字节、各子项）写进结果文件
   - 不创建任何窗口

6. **卸载**
   - 设置页提供「移除彻底清理（删除计划任务）」，同样走一次 `runas` + `--remove-task`

### 补充

- 计划任务名、安装路径都写进报告，方便用户自己去「任务计划程序」核对/删除
- 文档里要写明：这一步会创建一个可见的计划任务，属于系统级变更，用户可在任务计划程序里删除

---

## 3. 硬约束（不许破）

| 项 | 要求 |
| --- | --- |
| 竖轨 | 52 DIP 宽、6 格、宽高比 4.2:1、空槽浅色、贴边直角 —— 全部不许动 |
| 热区 | 继续禁止 `_hotZone.Present(` |
| 依赖 | 零第三方包 |
| 构建 | `dotnet build -c Release` 0 错误 |
| 安装位置 | 程序现在从 `%LOCALAPPDATA%\FLICK\` 运行，不要在代码里假设它在仓库目录 |

## 4. 交付物

| 路径 | 内容 |
| --- | --- |
| `design/refine/settings.html`（新建） | 设置页参考稿：1:1 + 2×，附色值与对比度表，带 `data-settings-refine="1"` |
| `src/Flick.App/SettingsWindow.xaml` / `.xaml.cs` | 重做后的设置页 |
| `src/Flick.App/Services/ElevatedClean.cs`（新建） | 计划任务封装 |
| `src/Flick.App/App.xaml.cs` 或入口 | `--install-task` / `--remove-task` / `--clean-run` 三个分支 |
| `docs/18-设置页与提权方案.md` | 报告 |

## 5. 报告要写

1. 设置页的间距表（每个间距值）与四档字号
2. 四处对比度的实测值
3. 计划任务的完整命令行、任务名、存放位置
4. UAC 只弹一次的链路，以及用户点「否」时的行为
5. 已知局限（例如：企业策略禁用 schtasks 时会怎样）

## 6. 完成判定（硬规则）

```
node scripts/qa/fire.mjs settings-v2
```

脚本会检查：关键文件存在、`CleanModeSelector` 仍在、`settings.html` 带 `data-settings-refine="1"`、
`ElevatedClean.cs` 里有 `schtasks`、`SettingsWindow.xaml` 里仍有 `#D97757` 与 `#FAF9F5`、
不含 `ComboBox`、不含 `_hotZone.Present(`、竖轨约束不变、`dotnet build` 0 错误、报告存在。

**只有出现 `TRIGGER_FIRED` 才算完成。** 严禁手写 `docs/trigger/*.done.json`。

## 7. 注意

- 构建前 `taskkill /F /IM Flick.exe`（它现在可能从 `%LOCALAPPDATA%\FLICK` 运行着）
- 提权相关代码在非提权运行时也必须能正常编译和运行（只是那两个动作会失败）
- 不要自己去执行 `schtasks /create` 测试（那需要 UAC，会卡住 CI）；把逻辑写对即可

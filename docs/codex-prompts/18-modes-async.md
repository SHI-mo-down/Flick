# 第十二轮：拆档位（A）+ 非阻塞清理（B）

## 0. 背景与实测

用户实测彻底档耗时**双峰**：备用列表小时 4–11 秒，大时 58–62 秒。
曲线采样显示：前 9.5 秒完成工作集清理（可用内存 +2.4 GB），**后面 50 秒全耗在「清空备用列表」上**，
而这一步不改变"可用内存"数字，所以从外面完全看不出在干什么。

用户已确认走 **A + B**：

- **A**：把最慢的「清空备用列表」从「彻底」里拆出来，单独成档
- **B**：点击后不阻塞 UI，结果异步回来再显示

## 1. A —— 四个档位

| 档位 | 内容 | 预期耗时 |
| --- | --- | --- |
| 温和 `gentle` | 逐进程 `EmptyWorkingSet` | < 1s |
| 标准 `standard` | 温和 + 清低优先级备用列表 | 1–3s |
| **彻底 `thorough`** | 标准 + 全局清空工作集 + 刷修改页 + 收缩文件缓存（**不含完整清空备用列表**） | **4–11s** |
| **极彻底 `extreme`** | 彻底 + 清空完整备用列表 | 可能 60s |

- `MemoryCleaner.Mode` 增加 `Extreme`；`Thorough` 去掉 `MemoryPurgeStandbyList`
- 设置页选择器从三段变**四段**（温和 / 标准 / 彻底 / 极彻底），沿用现在的样式，别重新设计
- 每档下面一行说明，包含预期耗时与是否需要管理员
- 持久化字段 `cleanMode` 沿用，取值新增 `extreme`
- 默认值改成 `thorough`（现在它是"快且有效"的那档）

## 2. B —— 非阻塞

### 2.1 行为

1. 点 FLICK → **立刻**进入「清理中 3s」状态并开始计时，**按钮不再抢占整个 UI**
2. 清理在后台跑（不要 `await` 阻塞交互逻辑）：
   - 竖轨仍可拖动、可悬停展开、可打开设置
   - 只是**不能重复点 FLICK**（同一时间只允许一个清理）
3. 结果回来时：
   - 竖轨在常态 → 按钮显示 `↓4.7G` **2.2 秒**，然后恢复
   - 竖轨在**闲置态** → 先临时展开、显示结果 2.2 秒、再回到闲置态（不然结果被屏幕边缘切掉看不见）
4. 失败或超时 → 按钮短暂显示 `未响应`，并自动回落温和档跑一次（沿用现有逻辑），同样是异步
5. 托盘 tooltip 在清理期间显示 `FLICK · 清理中 12s`

### 2.2 不许破

- 拖动 / 吸附 / 闲置态 / 上膛 / 设置页 / 托盘 / 计划任务，行为都不变
- 清理期间拖动竖轨不能打断清理
- 应用退出时若有清理在跑，正常退出即可（不需要等）

## 3. 必须一起做：worker 过期检测

现在 `C:\Program Files\FLICK ElevatedClean\` 里的 worker 是**安装时拷贝的旧二进制**，
`IsTaskInstalled()` 只比对任务动作路径与参数，不看文件内容。结果是：

- 改了请求格式 / 新增档位后，旧 worker 会拒绝新请求（实测 `exit code 2`）
- 用户只会看到"点了没反应"，而且不会自动修复

**要求**：`IsTaskInstalled()` 增加**内容比对**——把 Program Files 里那 4 个文件
（`Flick.exe`、`Flick.dll`、`Flick.deps.json`、`Flick.runtimeconfig.json`）
与当前运行目录的同名文件逐字节比较（或比 大小+哈希），不一致就返回 `false`。

这样用户在设置里选需要提权的档位时，会自动触发一次重装（一次 UAC），worker 随之更新。

## 4. 硬约束

| 项 | 要求 |
| --- | --- |
| 设置页 | 320 × 420 DIP（可到 440 高，不能更宽）、间距 4 的倍数、字号四档不变 |
| 控件 | 不许系统默认控件 |
| 暖色 / 对比度 | 现有指标不许退化 |
| 竖轨 | 52 DIP、6 格、4.2:1、空槽浅色、贴边直角、闲置半隐藏 —— 全部不动 |
| 依赖 | 零第三方包 |
| 构建 | `dotnet build -c Release` 0 错误 |

## 5. 交付物

| 路径 | 内容 |
| --- | --- |
| `src/Flick.App/Services/MemoryCleaner.cs` | 四档与步骤调整 |
| `src/Flick.App/Services/ElevatedClean.cs` | worker 内容比对 + 新档位 |
| `src/Flick.App/MainWindow.xaml.cs` | 非阻塞清理流程 |
| `src/Flick.App/SettingsWindow.xaml` / `.xaml.cs` | 四段选择器 |
| `design/refine/settings.html` | 参考稿同步（四段） |
| `docs/26-分档与非阻塞.md` | 报告 |

## 6. 报告要写

1. 四档各自执行的步骤与预期耗时
2. 非阻塞的状态机（点击 → 运行中 → 结果/失败 → 闲置）
3. worker 内容比对怎么做的
4. 已知局限

## 7. 完成判定（硬规则）

```
node scripts/qa/fire.mjs modes-async
```

脚本会检查：`MemoryCleaner.cs` 含 `Extreme`、`MainWindow.xaml.cs` 含 `Idle` 与 `TrayIcon`、
`SettingsWindow.xaml` 含 `CleanModeSelector`、`ElevatedClean.cs` 含 `IsTaskInstalled`、
不含 `ComboBox` / `_hotZone.Present(`、空槽浅色、卡片宽 ≤ 54、
`dotnet build -c Release` 0 错误、参考稿可渲染、报告存在。

**只有出现 `TRIGGER_FIRED` 才算完成。** 严禁手写 `docs/trigger/*.done.json`。

## 8. 注意

- 构建前 `taskkill /F /IM Flick.exe`
- 不要真去跑 `schtasks /create`（会弹 UAC 卡住），逻辑写对即可
- 不要动 `Assets/`、托盘图标、`install.ps1`

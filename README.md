# FLICK · 电脑性能小挂件

一个 Windows 桌面小工具：一根贴屏幕右缘的竖轨，看得见 CPU / 内存，剪贴板复制了什么会告诉你。
按一下 FLICK 就清理，不吹"加速 300%"，也不假装清理是免费的。

**名字**：FLICK / 拂 —— flick 是"用指尖轻轻一弹"。按钮上就是它。

**当前状态：v1 已经能跑。** 常驻竖轨 + 实时 CPU/内存 + 剪贴板字数 + 一键清理，真机验证过。
入口：`src/Flick.App`（.NET 10 / WPF，约 700 行，无第三方依赖）。
怎么跑、验证了什么、还差什么，都写在 [`docs/08-v1-实现说明.md`](docs/08-v1-实现说明.md)。

> 视觉演进：A–D 四套 → 选了瑞士纸感 → 用户否掉"太纸质" → 改成 Claude 暖色竖轨 → 砍掉展开页、方块改成 6/8 格珊瑚渐变 → **FLICK v1 落地**。

---

## 目录

```
src/Flick.App/          ← v1 程序本体（.NET 10 WPF）
docs/
  08-v1-实现说明.md     ← 先看这个：怎么跑、验证过什么、还差什么
  01-功能方案.md        ← 先看这个。内存优化怎么做、剪贴板怎么做、P0/P1/P2 边界
  02-技术选型.md        ← WPF / Avalonia / Tauri / Electron 对比与决定
  03-风格对照.md        ← 四套风格的评分、我的推荐、已知缺口
  04-codex-交付报告.md  ← codex 的自述与 WPF 落地难度评估
  codex-prompts/        ← 交给 codex 的提示词（含完成判定）
  evidence/             ← 实测输出
  trigger/              ← 完成触发器生成的哨兵（机器生成，勿手改）
design/
  compare.html          ← 第一轮四套并排对照板
  mockups/*.html        ← 第一轮单套 1280×900 原尺寸
  rail-v4/              ← 第四轮（当前）：极简竖轨，无展开页
    rail-a.html         ← V1 六格 / V2 八格 / V3 六格带读数
    rail-b.html         ← V4 八格带读数 / V5 深色 / V6 实心按钮
    desktop.html        ← 1920×1080 真实尺寸
    interactive.html    ← 点清理按钮走完整流程
  claude-rail/          ← 第三轮：Claude 暖色竖轨（已被 v4 取代）
    rail-a.html         ← V1 细轨 / V2 宽轨 / V3 卡片
    rail-b.html         ← V4 双列 / V5 描边 / V6 深色
    desktop.html        ← 1920×1080 真实尺寸
    interactive.html    ← 可点击完整流程
  d-swiss-v2/           ← 第二轮：D 系方块进度条（已被否）
    variants-a.html     ← D1 刻度尺 / D2 粗方阵 / D3 竖柱
    variants-b.html     ← D4 镜像 / D5 点阵 / D6 夜间
    desktop.html        ← 1920×1080 真实尺寸（1:1 像素，无缩放）
    interactive.html    ← 可点击走完整流程
assets/shots/*.png      ← 渲染截图（由 scripts/qa/fire.mjs 生成）
spikes/memspike/        ← 内存优化的可行性验证程序（.NET，可直接 dotnet run）
scripts/qa/fire.mjs     ← 完成判定：内容检查 + 无头渲染 + 非空白 + 互不重复
```

## 三条已经验证过的结论

1. **PCL2 的"内存优化"降的不是程序内存，是把页挪到分页文件。** 它提权后连发 7 个内核命令，
   其中清工作集（`MemoryEmptyWorkingSets`=2）和清备用列表（`MemoryPurgeStandbyList`=4）是主力。
   详见 `docs/01-功能方案.md` §1。
2. **"清缓存"对任务管理器那个数字几乎无效。** 备用列表本来就计入"可用"。
   真正让"使用中"掉下来的只有踢工作集——而那恰好是副作用最大的那个。这条决定了产品必须分级。
3. **逐进程 `EmptyWorkingSet` 免提权成立。** 实测：534 MB → 0，系统可用内存 +475 MB，没有 UAC。
   但**数字要 0.8–1.5 秒后才变好看**（脏页先落 Modified 列表）。UI 必须等。

## 怎么看原型

双击 `design/compare.html`，四列并排；点列标题进单套原尺寸。全部 `file://` 可开，无外链、无依赖。

## 下一版要做的

1. 右键菜单换成自绘暖色菜单（现在是 WPF 系统默认样式）
2. 托盘图标 + 开机自启开关
3. 多显示器支持（现在只贴主屏）
4. 实测全屏自动隐藏（逻辑写了，但没造出真全屏窗口验证）
2. 技术栈确认 WPF（.NET 10）——本机已装 SDK，Rust 没有。
3. 第一个可运行版本先做「只读监控 + 剪贴板提示」还是直接上清理按钮。

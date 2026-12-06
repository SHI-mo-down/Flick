# 机衡 · 暖色竖轨 v3 交付报告

[V1–V3 对照板](../design/claude-rail/rail-a.html) · [V4–V6 对照板](../design/claude-rail/rail-b.html) · [1920×1080 桌面](../design/claude-rail/desktop.html) · [可点击原型](../design/claude-rail/interactive.html) · [桌面原尺寸截图](../assets/shots/c-desktop.png)

## 六套定位

| 变体 | 常驻尺寸 | 定位与适用场景 |
| --- | --- | --- |
| V1 · 细轨 | 52 × 188 px | **常驻。** 白底窄轨只留字数、块数和两项标签，适合挂在右缘余光扫一眼。 |
| V2 · 宽轨 | 68 × 200 px | **常驻。** CPU 和内存都带精确读数，容量单独一行，适合经常核对用量。 |
| V3 · 卡片 | 96 × 136 px | **展开。** 右下角的独立悬浮卡以两组 22px Georgia 百分比为主，适合短时查看。 |
| V4 · 双列 | 78 × 118 px | **常驻。** CPU 和内存共用一条基线，适合边缘高度有限或需要直接比较两项的桌面。 |
| V5 · 描边轨 | 56 × 200 px | **常驻。** 浅珊瑚字数区和空心格呼应手绘草图，区分剪贴板与系统读数。 |
| V6 · 深色轨 | 58 × 200 px | **常驻。** 深灰两层底色、亮格与 V1 的顺序适合暗色壁纸或夜间使用。 |

## 最接近 Claude 气质的一套

V3 · 卡片。暖米白背景、白卡片和轻珊瑚强调色定下温度，16px 圆角和单层软阴影让卡片边界柔和。Georgia 只用在大读数上，标签保留正常字距和系统字体，读数有主次，两列依然容易扫读。

## 竖排方块的难点

- 两条横排方块可以共享左侧起点。串联的竖轨里，CPU 和内存有各自的底边，视线要先定位每组标签再估读高度。V4 把底边对齐，更适合直接比较。
- 12 格约每 8.3 个百分点跳一格。34% 和 77% 会显示成 4 格和 9 格，V3 的 14 格则是 5 格和 11 格。精确读数放在 V2、V3 和展开面板。珊瑚橘只用于达到 85% 刻度的亮格，当前两个样本均未到阈值。
- 两组 12 格若各用 4px 格高和 3px 间隙，单格区就合计 162px。V1 的 188px 总高只剩 26px，三行标签和分隔线放不下。V1、V2 采用 2px 间隙，V3 同样用 2px 为大读数腾出空间。V4、V5、V6 保留 3px。对照板把 320 × 420 的展开面板分成上下两个 320 × 210 区块并排展示，点击「查看完整面板」可直接检视完整的 1:1 卡片。
- 原型从 77% 降到约 64% 时，面板和常驻内存轨各熄灭一格，先后发生。「正在写回磁盘…」显示 1.2 秒后才出现释放 2.1 GB 的结果，保留 60s 内磁盘读取 +340 MB。2.5 秒后切到剪贴板提示，提示显示 2.1 秒后复位。原型使用预设数据与计时。

## WPF 还原局限

- **阴影。** DropShadowEffect 的模糊半径、偏移和透明度与 CSS 阴影的参数不同，视觉上需要逐项重调。窗口边缘还要预留阴影空间，避免 20px 贴边间距在渲染时把光晕切掉。[Microsoft Learn · WPF 阴影](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/how-to-create-text-with-a-shadow)
- **圆角与格线。** WPF 用 DIP 布局。125% 缩放下，2 DIP 圆角和间隔会落在 2.5 个物理像素附近，空心格边和软圆角的抗锯齿效果会变化。UseLayoutRounding 能减少落在像素之间的边缘，阴影和小圆角仍需在不同 DPI 上检视。[Microsoft Learn · WPF 布局取整](https://learn.microsoft.com/dotnet/desktop/wpf/advanced/layout)
- **Georgia 数字。** 混排 Georgia 和界面字时，百分号、数字及单位应实测基线与宽度。WPF 提供 Typography.NumeralAlignment，实际效果取决于字体支持，读数列仍需要预留宽度。[Microsoft Learn · WPF OpenType 数字排版](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/opentype-font-features)

**六选一，我选 V1 · 细轨，52px 宽最适合日常贴边常驻。**

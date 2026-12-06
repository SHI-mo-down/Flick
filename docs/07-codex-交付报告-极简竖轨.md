# 极简竖轨 v4 交付报告

[V1–V3 对照板](../design/rail-v4/rail-a.html) · [V4–V6 对照板](../design/rail-v4/rail-b.html) · [1920 × 1080 桌面](../design/rail-v4/desktop.html) · [清理内存演示](../design/rail-v4/interactive.html)

## 六个变体

| 变体 | 常驻尺寸 | 定位 |
| --- | --- | --- |
| V1 · 6 格 | 50 × 214 px | 六格配浅珊瑚按钮，余光扫一眼就能估读。 |
| V2 · 8 格 | 50 × 254 px | 沿用 V1 的宽度和按钮，多两格表现中间变化。 |
| V3 · 6 格带读数 | 58 × 214 px | 六格便于数格，标签旁的 9 px 百分比可供核对。 |
| V4 · 8 格带读数 | 58 × 254 px | 同时保留较细的八格刻度和精确百分比。 |
| V5 · 深色 | 50 × 254 px | 深灰壁纸与卡片衬出八格珊瑚色，适合深色桌面。 |
| V6 · 实心按钮 | 50 × 214 px | 六格配实心珊瑚按钮，清理操作在整条轨里最醒目。 |

两张对照板的 260 × 200 px 桌面切片允许轨道跨出上下缘，以完整保留 1:1 高度。2× 栏并排放大高压态的 CPU 和内存格条。

## 按位置上色

从底到顶，第 i 格的深红权重是 `(i − 1) / (N − 1)`。CSS 通过 `color-mix(in oklab, …)` 在珊瑚橘 `#D97757` 与深红 `#B23A2E` 之间插值，并在 `:root` 保留同组颜色的 sRGB 十六进制兜底。用 `round(N × 占用率 / 100)` 决定从底部亮几格，亮过的格子保留自己的颜色。[CSS Color Module Level 5](https://www.w3.org/TR/css-color-5/#color-mix)

| 占用 | 6 格 | 8 格 |
| --- | --- | --- |
| 34% | 亮 2 格，从 `#D97757` 到珊瑚橘 `#D16B4F` | 亮 3 格，从 `#D97757` 到珊瑚橘 `#CE664B` |
| 58% | 亮 3 格 | 亮 5 格 |
| 77% | 亮 5 格，最上方亮格为 `#BA4736` | 亮 6 格，最上方亮格为 `#BD4C3A` |
| 92% | 亮 6 格，顶部露出深红 `#B23A2E` | 亮 7 格，`#B84334` 接近深红，最顶格仍为空 |

六格每格约占 16.7 个百分点，块数少，扫一眼更容易估读。八格每格占 12.5 个百分点，在 92% 时仍保留一格空位，高占用时更容易看出还有余量。经常核对具体数值时，可直接读 V3 或 V4 上的百分比。

## 清理原型

演示沿用 V1。CPU 保持 34%，内存从 77% 降至演示值 56%，亮格从顶部依次由 5 格降至 3 格。按钮先显示「写回中…」，1.2 秒后显示「释放 2.1 GB」，结果停留 2.5 秒后恢复初始状态。全程采用预设读数与计时。

## WPF 还原局限

- WPF 没有 CSS `color-mix()` 的等价属性。可直接复用六格与八格的预计算色值，或在主题载入时做一次 Oklab 插值。把固定颜色存成可复用的 `SolidColorBrush` 并冻结，采样时只更新发生亮灭变化的格子，避免反复逐格计算、创建画刷和通知重绘。[Microsoft Learn · WPF 对象性能](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/optimizing-performance-object-behavior)
- 一根轨共有 12 或 16 个圆角块。逐格使用 `Rectangle` 会增加布局和视觉树开销。需要进一步压低开销时，可把圆角块集中到一个 `DrawingVisual`，用 `DrawRoundedRectangle` 绘制，并在 Windows 缩放倍率下检查小圆角和间隙。本轮交付浏览器原型，WPF 开销需要在移植后实测。[Microsoft Learn · WPF 2D 绘图性能](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/optimizing-performance-2d-graphics-and-imaging) · [Microsoft Learn · WPF 布局](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/layout)

**六选一，我选 V1。50 px 的六格轨最适合常驻时用余光估读。**

# 机衡 · 视觉原型交付报告

从[四套对照板](../design/compare.html)开始。点风格名打开原尺寸板面，在展开态点最新一条剪贴板记录，可预览停留 2.5 秒的提示。

## A · 原生 Fluent

**定位**　放在 Windows 11 桌面上，像系统自带的内存与剪贴板面板。

- 常驻条把压力文字放在百分比旁边，整个条都可以打开面板。188×44 的尺寸给两项读数和入口各留了位置。
- 展开态沿一条竖线读到底。两根 3 px 灰色条标出内存与剪贴板，蓝色只给清理按钮，便于在数字读完后找到操作。
- 深色亚克力样本沿用 188×44 的布局，方便直接比较两种主题的字距和对比度。

## B · 暗黑 HUD

**定位**　给偏爱游戏仪表和终端读数的人，一眼扫出内存电平和当前压力。

- 常驻条从左到右是坐标式标签、12 格电平、百分比。77% 用 9 个亮格表达，读数保留 77%，琥珀色与压力文字一起标明当前档位。
- 展开态把电平横放、读数竖排，切角和低透明度扫描线只留在窗口表面，避免干扰释放明细。
- 文件提示把 3 个文件、12.4 MB 和 1 个 PDF、2 张 PNG 放在一起。时间戳用于定位摘录时刻。

## C · 暖奶油胶囊

**定位**　一枚会露出表情的桌面小宠，内存紧张时轻声提醒。

- 橘色小脸和「内存有点挤」一起承载压力含义，整理完成后换成豆绿。强调色变化只是一层提示，文案和百分比保持直接。
- 展开态用圆环围住 12.4 GB，环下两枚小胶囊分别显示压力和 77%，让圆润外形也能维持明确的阅读顺序。
- 图片通知用淡蓝图形和尺寸做识别。420 ms 弹性只在状态入场时出现，常驻胶囊保持静止。

## D · 瑞士纸感

**定位**　面向安静办公桌面的纸面读数条，最显眼的是数字。

- 常驻态用一根起首细线和右侧轻字重数字排出阅读重心。展开态沿左对齐网格排读数、折线和剪贴板。
- 折线终点用 3 px 点定住视线。压力通过文字直读，红色只标清理按钮。

## 口径与取舍

- 四套沿用任务给定的 12.4 / 16.0 GB 与 77%。12.4 和 16.0 是展示精度，原型没有据此重算百分比。77% 在四套中统一进入中等压力，具体分档留给集成定义。
- 清理样本取完成时刻，进度为 100%。1.6 GB 和 0.5 GB 是指定的样例分项，合计 2.1 GB。接入真实数据时，应按后端稳定采样与归因展示，避免把由已修改页转入备用列表的同一批页面计两次。
- 剪贴板只展示类型、字数、文件数、体积或尺寸，时间与纸感折线均为样例。按钮和设置入口只演示浏览器里的状态跳转与位置，Windows 清理、系统设置和剪贴板监听由集成负责。
- 对照板采用相对路径 iframe，可直接用 `file://` 从本地打开。四列在 1280 px 宽度约缩放至 0.22，宽屏最高 0.42。列标题链接进入原尺寸板，细字和动效适合在各板查看。

## 已知局限与 WPF 落地

- **A 的材质成本最高。** HTML 的深色效果来自自身背景和模糊，浏览器板面只模拟外观。原生 WPF 窗口可在受支持的 Windows 11 上通过窗口句柄设置 `DWMWA_SYSTEMBACKDROP_TYPE`。从 Build 22621 开始，`DWMSBT_MAINWINDOW` 对应 Mica，`DWMSBT_TRANSIENTWINDOW` 对应 Desktop Acrylic。无边框浮窗应实测主题与窗口合成，旧版本和关闭透明效果时用同色实底回退。[Microsoft Learn · DWM 属性](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/ne-dwmapi-dwmwindowattribute) · [系统背景类型](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/ne-dwmapi-dwm_systembackdrop_type)
- **B 的切角和动效需要自绘。** 可用同一组 `PathGeometry` 画切角描边与裁切，用平铺的 `DrawingBrush` 生成 1 px 扫描纹理，动效只移动这层画刷。常驻循环需实测不同缩放下的清晰度和开销，首版可用静态纹理降低成本。面板上的 [F] 是键位样例，WPF 落地时需要绑定相应命令。[Microsoft Learn · DrawingBrush](https://learn.microsoft.com/en-us/dotnet/api/system.windows.media.drawingbrush)
- **C 的圆环和软影需要取舍。** WPF 标配渐变为线性和径向，可用 `PathGeometry` 与 `ArcSegment` 画底环和分色进度弧。复制网页的角向渐变会增加绘制成本，两段纯色弧已能保留视觉层级。双层软影可以简化为单层，回弹用 `DoubleAnimationUsingKeyFrames` 调少量关键帧。[Microsoft Learn · WPF 渐变画刷](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/graphics-multimedia/painting-with-solid-colors-and-gradients-overview)
- **D 的结构最易复现，细线需要 DPI 校准。** 用 `Grid`、`Border` 与 `Polyline` 即可做出主体。125% 和 150% 缩放下检查布局取整和像素对齐，避免 1 DIP 的横线、刻度和边框出现粗细差异。[Microsoft Learn · UseLayoutRounding](https://learn.microsoft.com/en-us/dotnet/api/system.windows.frameworkelement.uselayoutrounding)

**只选一套，我选 A 做 v1。** 常驻条首先交代读数和压力，系统式面板又为清理分项和三类剪贴板反馈留下足够空间。

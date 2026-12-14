# FLICK 文档索引

[返回项目首页](../README.md) · [快速开始](../README.md#快速开始) · [日常操作](../README.md#日常操作)

## 当前版本

| 想了解什么 | 从这里开始 |
| --- | --- |
| 各档清理了什么，什么时候需要授权 | [四档清理与后台执行](26-分档与非阻塞.md) |
| 竖轨怎样收起、唤醒和打开设置 | [竖轨与设置动效](27-竖轨与设置动效.md) |
| 动画是否连贯 | [关键帧预览](../assets/shots/idle-motion.png) · [原生窗口逐帧记录](evidence/idle-motion-20261213.txt) |
| 为什么释放的工作集和可用内存增量不同 | [内存实验记录](evidence/spike-emptyworkingset-20261206.txt) · [实验程序](../spikes/memspike/) |

## 源码导航

| 模块 | 入口 |
| --- | --- |
| 应用启动与托盘 | [单实例与启动参数](../src/Flick.App/App.xaml.cs) · [托盘图标](../src/Flick.App/TrayIcon.cs) |
| 竖轨 | [布局](../src/Flick.App/MainWindow.xaml) · [拖动、停靠与状态切换](../src/Flick.App/MainWindow.xaml.cs) · [仪表](../src/Flick.App/Meter.cs) |
| 设置 | [布局](../src/Flick.App/SettingsWindow.xaml) · [交互](../src/Flick.App/SettingsWindow.xaml.cs) · [偏好存储](../src/Flick.App/Services/AppSettings.cs) |
| 监控与剪贴板 | [资源采样](../src/Flick.App/Services/SystemMonitor.cs) · [剪贴板摘要](../src/Flick.App/Services/ClipboardInfo.cs) |
| 内存清理 | [清理步骤](../src/Flick.App/Services/MemoryCleaner.cs) · [管理员任务](../src/Flick.App/Services/ElevatedClean.cs) · [结果文案](../src/Flick.App/CleanupFeedback.cs) |
| 构建与检查 | [项目文件](../src/Flick.App/Flick.App.csproj) · [安装脚本](../scripts/install.ps1) · [验收脚本](../scripts/qa/fire.mjs) |

要复查竖轨和设置页，在仓库根目录运行以下命令。除 .NET 10 SDK 外，脚本还使用 Node.js 和本机的 Chrome 或 Edge。运行会更新对应的截图和验收回执。

```powershell
node scripts/qa/fire.mjs idle-motion
node scripts/qa/fire.mjs modes-async
```

## 制作发行包

在 GitHub 的 Actions 页面手动运行 [Windows release](../.github/workflows/windows-release.yml)，即可在独立的 Windows 环境构建未签名的发行包。[验收脚本](../scripts/test-release.ps1)会检查两版程序、安装、覆盖更新、卸载和配置保留。成功后可下载工作流产物，工作流不会自动发布版本。

在 Windows x64 上使用 PowerShell 7、.NET 10 SDK 和 [NSIS 3](https://nsis.sourceforge.io/Download)。从项目根目录运行以下命令，若 `makensis.exe` 已在 PATH 中，可省略 `-MakeNSIS` 参数。

```powershell
.\scripts\release.ps1 -MakeNSIS 'C:\Tools\NSIS\Bin\makensis.exe'
```

[打包脚本](../scripts/release.ps1) 从项目文件读取版本号，生成包含运行时的单文件程序，并通过[安装脚本](../scripts/installer.nsi)制作当前用户安装版。在 `artifacts\v<版本号>\` 可找到以下三个文件。

| 文件 | 内容 |
| --- | --- |
| `*-setup.exe` | 安装程序、开始菜单快捷方式和卸载入口 |
| `*-portable.zip` | 主程序、便携标记和运行时许可说明 |
| `SHA256SUMS.txt` | 两个发行包的 SHA-256 摘要 |

发布前请核对设置页版本、Git 标签和下载链接。升级测试应确认设置未被覆盖，卸载测试应保留用户数据。发行包作为 GitHub Release 附件上传。

### 可选的 Windows 代码签名

默认构建未签名。要签名，请将 Windows SDK 的 [SignTool](https://learn.microsoft.com/windows/win32/seccrypto/signtool) 加入 PATH，在当前用户的个人证书库中准备具有私钥、信任链有效的代码签名证书。运行脚本时同时指定 `-CertificateThumbprint` 和 `-TimestampUrl`，分别传入证书的 40 位指纹和签发机构提供的 RFC 3161 时间戳地址。私钥留在证书库或硬件令牌中。

脚本先签署主程序，再由 NSIS 在封装时签署卸载程序，最后签署安装包并生成校验清单。签名和时间戳使用 SHA-256。发布前请在干净的 Windows 环境核对三个文件的发布者和签名状态。[SmartScreen 信誉](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation)还会影响首次下载时的提示。

## 设计资源

**FLICK / 拂** 取自指尖轻弹的动作。陶土色图标用负空间勾出字母 F，右下角留有折角。

[图标母版](../assets/branding/flick.svg) · [Windows 图标](../assets/branding/flick.ico) · [浅色托盘图标](../assets/branding/flick-tray-light.ico) · [深色托盘图标](../assets/branding/flick-tray-dark.ico)

GitHub 上可直接查看[设置页截图](../assets/shots/settings-modes.png)。要体验交互，请在本地浏览器打开[四档设置](../design/refine/settings.html)或[闲置过渡](../design/refine/idle-motion.html)参考稿。设置参考稿中的开关只影响页面显示。

## 历史记录

下列文档保留各轮设计和实测时的状态。早期版本的尺寸、清理档位和提示文字与当前版本有差异。

<details>
<summary><strong>功能选型与外观探索</strong></summary>

| 阶段 | 文档 | 原型 |
| --- | --- | --- |
| 产品与技术 | [功能方案](01-功能方案.md) · [技术选型](02-技术选型.md) | [交互设计探索](09-交互设计探索.md) |
| 四种风格 | [风格对照](03-风格对照.md) · [首轮报告](04-codex-交付报告.md) | [并排对照](../design/compare.html) |
| 方块进度条 | [方块版报告](05-codex-交付报告-方块版.md) | [瑞士风格](../design/d-swiss-v2/interactive.html) |
| 暖色竖轨 | [暖色版报告](06-codex-交付报告-Claude轨.md) | [展开交互](../design/claude-rail/interactive.html) |
| 极简竖轨 | [极简版报告](07-codex-交付报告-极简竖轨.md) | [贴边交互](../design/rail-v4/interactive.html) |

</details>

<details>
<summary><strong>早期实现、设置与动效迭代</strong></summary>

- **最初版本**　[v1 实现](08-v1-实现说明.md) · [v1.1 实现](11-v1.1-实现说明.md) · [v1.1 验收](12-v1.1-验收记录.md)
- **竖轨打磨**　[尺寸与配色](13-UI精修说明.md) · [拖动触发设置](14-上膛交互说明.md) · [分档与性能](15-分档清理与性能.md) · [打磨说明](16-打磨说明.md) · [阶段小结](17-进度小结.md)
- **设置与授权**　[设置页方案](18-设置页与提权方案.md) · [按钮合并](19-按钮合并.md) · [暖色改版](20-暖色改版.md) · [按档位授权](21-档位即准备.md) · [日常使用检查](22-日常使用检查.md)
- **闲置动效**　[精简布局](23-闲置态.md) · [半隐藏](24-半隐藏闲置态.md) · [第一版连续过渡](25-闲置过渡动画.md)

</details>

[历史任务说明](codex-prompts/) · [验收回执](trigger/) · [原始实测数据](evidence/)

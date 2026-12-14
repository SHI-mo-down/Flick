<p align="center">
  <img src="assets/branding/flick-256.png" width="76" height="76" alt="">
</p>

<h1 align="center">FLICK · 拂</h1>

<p align="center">
  贴在 Windows 屏幕边缘的小挂件，随时看 CPU、内存和剪贴板摘要，一键清理内存。
</p>

<p align="center">
  <a href="https://github.com/SHI-mo-down/Flick/releases/latest"><strong>下载最新版</strong></a> ·
  <a href="#快速开始">快速开始</a> ·
  <a href="#日常操作">日常操作</a> ·
  <a href="#清理档位">清理档位</a> ·
  <a href="docs/README.md">文档索引</a>
</p>

![FLICK 设置窗口和右侧竖轨。图中选中彻底档，竖轨显示剪贴板字符数、CPU 和内存占用。](assets/shots/overview.png)

竖轨每秒更新。鼠标离开 **8 秒** 后，它会收进屏幕边缘，只露出两组六格仪表。移回鼠标即可展开。

## 快速开始

**Windows 10 / 11 · x64**　两种版本都自带 .NET 10，无需另装运行时。日常使用推荐安装版。

| 下载 v0.1.0 | 如何使用 |
| --- | --- |
| [安装版 EXE](https://github.com/SHI-mo-down/Flick/releases/download/v0.1.0/FLICK-0.1.0-win-x64-setup.exe) | 双击安装，从开始菜单启动。设置保存在当前用户目录 |
| [便携版 ZIP](https://github.com/SHI-mo-down/Flick/releases/download/v0.1.0/FLICK-0.1.0-win-x64-portable.zip) | 完整解压到可写目录，双击 `Flick.exe`。设置随文件夹迁移 |

[版本说明](https://github.com/SHI-mo-down/Flick/releases/tag/v0.1.0) · [SHA-256 校验清单](https://github.com/SHI-mo-down/Flick/releases/download/v0.1.0/SHA256SUMS.txt)

> **签名提示**　v0.1.0 的主程序和安装程序未签名，Windows SmartScreen 可能提示「Windows 已保护你的电脑」或「未知发布者」。请确认下载来源并核对校验值。若来源存疑，请勿运行。

首次启动后，竖轨默认停靠在屏幕右侧。想免授权试用清理功能，可以右键竖轨，进入「设置」并选择「温和」。

<details>
<summary><strong>更新、迁移和卸载</strong></summary>

- **安装版**　安装在当前用户的 `%LOCALAPPDATA%\FLICK`。先退出 FLICK，再运行新版安装程序即可更新。可从 Windows「设置 → 应用」卸载，个人设置保留在 `%APPDATA%\FLICK\settings.json`。
- **便携版**　请让 `Flick.portable` 与 `Flick.exe` 在同一目录。更新时先退出，再将新包解压到原目录，保留 `settings.json`。迁移时复制整个文件夹即可。
- **系统设置**　两个版本共用当前账户的开机自启项和管理员清理任务。若启用过，移除程序前请先关闭「开机自启」并右键选择「撤销管理员授权」。迁移便携版时也请先关闭自启，再从新位置开启。
- **下载校验**　在下载目录用 PowerShell 运行 `Get-FileHash .\FLICK-0.1.0-win-x64-* -Algorithm SHA256`，与上方清单核对。哈希只能确认文件是否一致，无法证明发布者身份。

</details>

<details>
<summary><strong>开发者从源码运行</strong></summary>

在 Windows x64 上安装 .NET 10 SDK，用 PowerShell 打开项目根目录。

```powershell
dotnet run -c Release `
  --project .\src\Flick.App
```

[源码安装脚本](scripts/install.ps1) 会停止正在运行的 Flick 进程并将构建产物写入安装版所在目录，适合开发调试。制作发行包请看[打包说明](docs/README.md#制作发行包)。

</details>

## 日常操作

| 操作 | 方法 |
| --- | --- |
| 查看读数 | 鼠标悬停在 CPU 或内存分组上，查看占用百分比 |
| 移动竖轨 | 拖动仪表，靠近屏幕左侧或右侧时松手，竖轨会自动贴边 |
| 打开设置 | 右键选择「设置」，或拖到屏幕中央，看到「松开打开设置」后松手 |
| 清理内存 | 点击底部的 **FLICK**。清理在后台运行，按钮显示已用秒数 |
| 回看结果 | 悬停在 **FLICK** 上，查看本次运行中最近一次清理的档位、耗时和结果 |
| 隐藏竖轨 | 单击系统托盘中的 FLICK 图标，再次单击可恢复显示 |
| 暂停提示 | 右键竖轨或托盘图标，选择「暂停剪贴板提示」 |
| 退出程序 | 右键竖轨或托盘图标，选择「退出 FLICK」 |

**剪贴板隐私**　开启提示后，FLICK 在本机读取剪贴板，显示字符数、文件数量或「图片」。它不保存复制内容或剪贴板历史。暂停后，顶部显示「已暂停」。

## 清理档位

新配置默认选择「彻底」。只有「温和」无需管理员权限。每提高一档，都会在上一档的基础上增加操作。

| 档位 | 清理范围 | 预计耗时 |
| --- | --- | ---: |
| 温和 | 收缩符合条件的后台进程工作集 | 不到 1 秒 |
| 标准 | 另清理低优先级备用内存 | 1–3 秒 |
| 彻底 | 再清理全局工作集、写回修改页并收缩文件缓存 | 4–11 秒 |
| 极彻底 | 额外清空全部备用内存 | 约 60 秒 |

> **怎样看待清理结果？** 按钮显示清理前后系统可用内存的净变化，其他程序也会影响这个数字。备用内存原本就可用，清空后可能显示「无净增」。清理工作集后，切回应用时可能需要重新载入数据。

首次使用管理员档位或更新清理组件时，Windows 可能请求授权。想移除授权，可右键选择「撤销管理员授权」。详见[管理员授权与清理结果](docs/26-分档与非阻塞.md)。

## 深入了解

- [竖轨与设置动效](docs/27-竖轨与设置动效.md) · 查看收起过程、交互参数和逐帧实测。
- [文档与设计索引](docs/README.md) · 浏览源码入口、设计原型、历史方案和验收记录。
- [程序源码](src/Flick.App/) · [构建与验收脚本](scripts/) · [图标资源](assets/branding/)

混合 DPI 多屏之间的拖动与裁切、全屏游戏和视频下的自动隐藏与恢复，仍待进一步实测。

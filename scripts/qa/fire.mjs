#!/usr/bin/env node
/**
 * scripts/qa/fire.mjs — 任务完成触发器（哨兵协议）
 *
 * 用法:
 *   node scripts/qa/fire.mjs <task-id> <探针文件...>
 *
 * 设计原则：不信任任何口头/日志声明。只有本脚本把全部硬检查跑通，
 * 才会写 docs/trigger/<task-id>.done.json 并打印 TRIGGER_FIRED。
 * 任何一项失败 → exit 1，绝不写哨兵。
 *
 * 任务表见下方 TASKS。每个页面可指定：内容标记、截图视口、是否要求"渲染尺寸精确等于设计尺寸"。
 */

import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { pathToFileURL } from 'node:url';

const ROOT = path.resolve(import.meta.dirname, '..', '..');
const P = (rel) => path.join(ROOT, rel);

// ------------------------------------------------------------------ 任务定义
const STATE4 = ['idle', 'expand', 'clip', 'busy'];

const TASKS = {
  // ---------------------------------------------------------------- v1：四套风格
  'style-mockups-v1': {
    pages: [
      { html: 'design/mockups/a-fluent.html', shot: 'assets/shots/a-fluent.png', w: 1280, h: 900, dsf: 2, label: 'A 原生 Fluent', states: STATE4 },
      { html: 'design/mockups/b-hud.html', shot: 'assets/shots/b-hud.png', w: 1280, h: 900, dsf: 2, label: 'B 暗黑 HUD', states: STATE4 },
      { html: 'design/mockups/c-capsule.html', shot: 'assets/shots/c-capsule.png', w: 1280, h: 900, dsf: 2, label: 'C 暖奶油胶囊', states: STATE4 },
      { html: 'design/mockups/d-swiss.html', shot: 'assets/shots/d-swiss.png', w: 1280, h: 900, dsf: 2, label: 'D 瑞士纸感', states: STATE4 },
    ],
    extras: [{ html: 'design/compare.html', shot: 'assets/shots/compare.png', w: 1280, h: 900, dsf: 2 }],
    distinct: true,
    report: 'docs/04-codex-交付报告.md',
  },

  // ---------------------------------------------------------------- v2：D 系方块进度条
  'swiss-v2': {
    pages: [
      {
        html: 'design/d-swiss-v2/variants-a.html', shot: 'assets/shots/d-var-a.png',
        w: 1280, h: 900, dsf: 2, label: 'D1-D3 变体',
        variants: ['d1-rule', 'd2-block', 'd3-column'],
      },
      {
        html: 'design/d-swiss-v2/variants-b.html', shot: 'assets/shots/d-var-b.png',
        w: 1280, h: 900, dsf: 2, label: 'D4-D6 变体',
        variants: ['d4-mirror', 'd5-matrix', 'd6-night'],
      },
      {
        // 真实尺寸渲染：必须恰好 1920x1080 像素，不允许缩放
        html: 'design/d-swiss-v2/desktop.html', shot: 'assets/shots/d-desktop.png',
        w: 1920, h: 1080, dsf: 1, label: '真实桌面 1:1', exact: [1920, 1080],
      },
      {
        html: 'design/d-swiss-v2/interactive.html', shot: 'assets/shots/d-interactive.png',
        w: 1280, h: 900, dsf: 2, label: '可交互流程',
        states: ['idle', 'expand', 'busy', 'result', 'clip'],
      },
    ],
    extras: [],
    distinct: true,
    report: 'docs/05-codex-交付报告-方块版.md',
    // 每个变体区块里都必须同时出现 CPU 与内存两条方块进度条
    meterRequirement: true,
  },

  // ---------------------------------------------------------------- v3：竖排细轨 + Claude 暖色
  'claude-rail-v3': {
    pages: [
      {
        html: 'design/claude-rail/rail-a.html', shot: 'assets/shots/c-rail-a.png',
        w: 1280, h: 900, dsf: 2, label: 'V1-V3 竖轨',
        variants: ['v1-slim', 'v2-wide', 'v3-card'],
      },
      {
        html: 'design/claude-rail/rail-b.html', shot: 'assets/shots/c-rail-b.png',
        w: 1280, h: 900, dsf: 2, label: 'V4-V6 竖轨',
        variants: ['v4-dual', 'v5-layered', 'v6-night'],
      },
      {
        html: 'design/claude-rail/desktop.html', shot: 'assets/shots/c-desktop.png',
        w: 1920, h: 1080, dsf: 1, label: '真实桌面 1:1', exact: [1920, 1080],
      },
      {
        html: 'design/claude-rail/interactive.html', shot: 'assets/shots/c-interactive.png',
        w: 1280, h: 900, dsf: 2, label: '可交互流程',
        states: ['idle', 'expand', 'busy', 'result', 'clip'],
      },
    ],
    extras: [],
    distinct: true,
    report: 'docs/06-codex-交付报告-Claude轨.md',
    meterRequirement: true,
    vertical: true,      // 方块必须竖排
    clipCount: true,     // 每个变体都要有剪贴板字数
    palette: ['#D97757', '#FAF9F5'],   // 必须真的用 Claude 暖色板
  },

  // ---------------------------------------------------------------- v4：极简竖轨（无展开页）
  'rail-v4': {
    pages: [
      {
        html: 'design/rail-v4/rail-a.html', shot: 'assets/shots/r-rail-a.png',
        w: 1280, h: 900, dsf: 2, label: 'V1-V3 极简竖轨',
        variants: ['v1-six', 'v2-eight', 'v3-counted'],
      },
      {
        html: 'design/rail-v4/rail-b.html', shot: 'assets/shots/r-rail-b.png',
        w: 1280, h: 900, dsf: 2, label: 'V4-V6 极简竖轨',
        variants: ['v4-counted-eight', 'v5-night', 'v6-solid'],
      },
      {
        html: 'design/rail-v4/desktop.html', shot: 'assets/shots/r-desktop.png',
        w: 1920, h: 1080, dsf: 1, label: '真实桌面 1:1', exact: [1920, 1080],
      },
      {
        html: 'design/rail-v4/interactive.html', shot: 'assets/shots/r-interactive.png',
        w: 1280, h: 900, dsf: 2, label: '可交互流程',
        states: ['idle', 'busy', 'result'],
      },
    ],
    extras: [],
    distinct: true,
    report: 'docs/07-codex-交付报告-极简竖轨.md',
    meterRequirement: true,
    vertical: true,
    clipCount: true,
    palette: ['#D97757', '#FAF9F5', '#B23A2E'],   // 珊瑚橘 + 暖米白 + 满格深红
    segments: [6, 8],            // 每个变体的格数只能是 6 或 8
    forbid: ['data-state="expand"'],   // 本轮明确不做展开页
  },

  // ---------------------------------------------------------------- v5：拖动 / 中央触发 / 设置页 的交互探索
  'settings-explore': {
    pages: [
      {
        html: 'design/settings/settings-a.html', shot: 'assets/shots/s-a.png',
        w: 1280, h: 900, dsf: 2, label: '设置页 A',
        states: ['dragging', 'zone', 'zone-hot', 'settings'],
        controls: ['autostart', 'clipboard', 'quit'],
      },
      {
        html: 'design/settings/settings-b.html', shot: 'assets/shots/s-b.png',
        w: 1280, h: 900, dsf: 2, label: '设置页 B',
        states: ['dragging', 'zone', 'zone-hot', 'settings'],
        controls: ['autostart', 'clipboard', 'quit'],
      },
      {
        html: 'design/settings/settings-c.html', shot: 'assets/shots/s-c.png',
        w: 1280, h: 900, dsf: 2, label: '设置页 C',
        states: ['dragging', 'zone', 'zone-hot', 'settings'],
        controls: ['autostart', 'clipboard', 'quit'],
      },
      {
        html: 'design/settings/motion.html', shot: 'assets/shots/s-motion.png',
        w: 1280, h: 900, dsf: 2, label: '动效分镜',
        states: ['dragging', 'zone', 'zone-hot', 'settings'],
      },
    ],
    extras: [],
    distinct: true,
    report: 'docs/09-交互设计探索.md',
    palette: ['#D97757', '#FAF9F5'],
  },

  // ---------------------------------------------------------------- v1.1：拖动 / 热区 / 设置页 / 自启
  'settings-impl': {
    kind: 'code',
    project: 'src/Flick.App',
    files: [
      'src/Flick.App/HotZoneWindow.xaml',
      'src/Flick.App/HotZoneWindow.xaml.cs',
      'src/Flick.App/SettingsWindow.xaml',
      'src/Flick.App/SettingsWindow.xaml.cs',
      'src/Flick.App/Services/AutoStart.cs',
      'src/Flick.App/Services/AppSettings.cs',
      'docs/11-v1.1-实现说明.md',
    ],
    contains: [
      ['src/Flick.App/SettingsWindow.xaml', 'AutostartToggle', '设置页缺少开机自启开关'],
      ['src/Flick.App/SettingsWindow.xaml', 'ClipboardToggle', '设置页缺少剪贴板开关'],
      ['src/Flick.App/SettingsWindow.xaml', 'QuitButton', '设置页缺少退出按钮'],
      ['src/Flick.App/SettingsWindow.xaml', '#D97757', '设置页没用珊瑚橘'],
      ['src/Flick.App/SettingsWindow.xaml', '#FAF9F5', '设置页没用纸色底'],
      ['src/Flick.App/Services/AutoStart.cs', 'CurrentVersion', '自启没写注册表 Run 键'],
      ['src/Flick.App/Services/AutoStart.cs', 'Run', '自启没写注册表 Run 键'],
      ['src/Flick.App/Services/AppSettings.cs', 'AppData', '设置没存到 %APPDATA%'],
      ['src/Flick.App/MainWindow.xaml.cs', '设置', '右键菜单里没有「设置」入口'],
    ],
    build: 'src/Flick.App',
    artifact: 'src/Flick.App/bin/Release/net10.0-windows/Flick.exe',
  },

  // ---------------------------------------------------------------- v1.3：UI 精修（缩小 + 提对比）
  'ui-v2': {
    kind: 'code',
    project: 'src/Flick.App',
    files: [
      'design/refine/rail.html',
      'src/Flick.App/MainWindow.xaml',
      'src/Flick.App/MainWindow.xaml.cs',
      'docs/13-UI精修说明.md',
    ],
    contains: [
      ['src/Flick.App/MainWindow.xaml', 'ApplyDockCorners', ''],
      ['src/Flick.App/MainWindow.xaml.cs', 'ApplyDockCorners', '贴边直角逻辑被删掉了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'CellCount = 6', '格子数不是 6'],
    ],
    render: {
      html: 'design/refine/rail.html', shot: 'assets/shots/refine.png',
      w: 900, h: 700, dsf: 2, label: 'UI 参考稿',
    },
    maxWidth: 54,
    build: 'src/Flick.App',
    artifact: 'src/Flick.App/bin/Release/net10.0-windows/Flick.exe',
  },

  // ---------------------------------------------------------------- v1.4：浅槽 + 上膛触发
  'ui-v3': {
    kind: 'code',
    project: 'src/Flick.App',
    files: [
      'design/refine/rail.html',
      'src/Flick.App/MainWindow.xaml',
      'src/Flick.App/MainWindow.xaml.cs',
      'docs/14-上膛交互说明.md',
    ],
    contains: [
      ['src/Flick.App/MainWindow.xaml.cs', 'ApplyDockCorners', '贴边直角逻辑被删了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'CellCount = 6', '格子数不是 6'],
    ],
    notContains: [
      ['src/Flick.App/MainWindow.xaml.cs', '_hotZone.Present(', '热区浮层还在显示，按要求应该去掉'],
    ],
    lightColor: 'src/Flick.App/MainWindow.xaml.cs',
    maxWidth: 54,
    render: {
      html: 'design/refine/rail.html', shot: 'assets/shots/refine-v3.png',
      w: 900, h: 700, dsf: 2, label: '上膛态参考稿',
    },
    build: 'src/Flick.App',
    artifact: 'src/Flick.App/bin/Release/net10.0-windows/Flick.exe',
  },

  // ---------------------------------------------------------------- v1.5：分档清理 + 性能 + 上膛加强
  'perf-tiers': {
    kind: 'code',
    project: 'src/Flick.App',
    files: [
      'design/refine/rail.html',
      'src/Flick.App/Services/MemoryCleaner.cs',
      'src/Flick.App/SettingsWindow.xaml',
      'src/Flick.App/MainWindow.xaml.cs',
      'docs/15-分档清理与性能.md',
    ],
    contains: [
      ['src/Flick.App/Services/MemoryCleaner.cs', 'NtSetSystemInformation', '全局内存接口没实现'],
      ['src/Flick.App/Services/MemoryCleaner.cs', 'runas', '提权链路没实现'],
      ['src/Flick.App/SettingsWindow.xaml', 'CleanModeSelector', '设置页没有分档选择器'],
      ['src/Flick.App/MainWindow.xaml.cs', 'ApplyDockCorners', '贴边直角逻辑被删了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'CellCount = 6', '格子数不是 6'],
    ],
    notContains: [
      ['src/Flick.App/MainWindow.xaml.cs', '_hotZone.Present(', '热区浮层又回来了'],
    ],
    lightColor: 'src/Flick.App/MainWindow.xaml.cs',
    maxWidth: 54,
    build: 'src/Flick.App',
    artifact: 'src/Flick.App/bin/Release/net10.0-windows/Flick.exe',
  },

  // ---------------------------------------------------------------- v1.6：打磨（选择器/菜单/托盘/上膛预览）
  'polish': {
    kind: 'code',
    project: 'src/Flick.App',
    files: [
      'src/Flick.App/SettingsWindow.xaml',
      'src/Flick.App/MainWindow.xaml.cs',
      'src/Flick.App/TrayIcon.cs',
      'docs/16-打磨说明.md',
    ],
    contains: [
      ['src/Flick.App/SettingsWindow.xaml', 'CleanModeSelector', '分档选择器不见了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'FLICK_ARMED', '上膛预览开关没加'],
      ['src/Flick.App/TrayIcon.cs', 'Shell_NotifyIcon', '托盘没实现'],
      ['src/Flick.App/MainWindow.xaml.cs', 'ApplyDockCorners', '贴边直角逻辑被删了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'CellCount = 6', '格子数不是 6'],
    ],
    notContains: [
      ['src/Flick.App/SettingsWindow.xaml', 'ComboBox', '设置页还有系统默认下拉框'],
      ['src/Flick.App/MainWindow.xaml.cs', 'new ContextMenu()', '右键菜单还是系统默认'],
      ['src/Flick.App/MainWindow.xaml.cs', '_hotZone.Present(', '热区浮层又回来了'],
    ],
    lightColor: 'src/Flick.App/MainWindow.xaml.cs',
    maxWidth: 54,
    build: 'src/Flick.App',
    artifact: 'src/Flick.App/bin/Release/net10.0-windows/Flick.exe',
  },

  // ---------------------------------------------------------------- v1.7：设置页重做 + 一次性提权
  'settings-v2': {
    kind: 'code',
    project: 'src/Flick.App',
    files: [
      'design/refine/settings.html',
      'src/Flick.App/SettingsWindow.xaml',
      'src/Flick.App/Services/ElevatedClean.cs',
      'docs/18-设置页与提权方案.md',
    ],
    contains: [
      ['src/Flick.App/SettingsWindow.xaml', 'CleanModeSelector', '分档选择器不见了'],
      ['src/Flick.App/SettingsWindow.xaml', '#D97757', '设置页没用珊瑚橘'],
      ['src/Flick.App/SettingsWindow.xaml', '#FAF9F5', '设置页没用纸色底'],
      ['src/Flick.App/Services/ElevatedClean.cs', 'schtasks', '计划任务方案没实现'],
      ['design/refine/settings.html', 'data-settings-refine="1"', '参考稿缺少标记'],
      ['src/Flick.App/MainWindow.xaml.cs', 'ApplyDockCorners', '贴边直角逻辑被删了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'CellCount = 6', '格子数不是 6'],
    ],
    notContains: [
      ['src/Flick.App/SettingsWindow.xaml', 'ComboBox', '设置页还有系统默认下拉框'],
      ['src/Flick.App/MainWindow.xaml.cs', '_hotZone.Present(', '热区浮层又回来了'],
    ],
    lightColor: 'src/Flick.App/MainWindow.xaml.cs',
    maxWidth: 54,
    render: {
      html: 'design/refine/settings.html', shot: 'assets/shots/settings-v2.png',
      w: 900, h: 700, dsf: 2, label: '设置页参考稿',
    },
    build: 'src/Flick.App',
    artifact: 'src/Flick.App/bin/Release/net10.0-windows/Flick.exe',
  },

  // ---------------------------------------------------------------- v1.8：按钮合并
  'settings-v3': {
    kind: 'code',
    project: 'src/Flick.App',
    files: [
      'src/Flick.App/SettingsWindow.xaml',
      'design/refine/settings.html',
      'docs/19-按钮合并.md',
    ],
    contains: [
      ['src/Flick.App/SettingsWindow.xaml', 'CleanModeSelector', '分档选择器不见了'],
      ['design/refine/settings.html', 'data-settings-refine', '参考稿标记丢了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'ApplyDockCorners', '贴边直角逻辑被删了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'CellCount = 6', '格子数不是 6'],
    ],
    notContains: [
      ['src/Flick.App/SettingsWindow.xaml', '释放自身内存', '设置页还留着多余的按钮'],
      ['src/Flick.App/SettingsWindow.xaml', 'ComboBox', '又用回系统下拉框了'],
      ['src/Flick.App/MainWindow.xaml.cs', '_hotZone.Present(', '热区浮层又回来了'],
    ],
    lightColor: 'src/Flick.App/MainWindow.xaml.cs',
    maxWidth: 54,
    render: {
      html: 'design/refine/settings.html', shot: 'assets/shots/settings-v3.png',
      w: 900, h: 700, dsf: 2, label: '设置页参考稿 v3',
    },
    build: 'src/Flick.App',
    artifact: 'src/Flick.App/bin/Release/net10.0-windows/Flick.exe',
  },

  // ---------------------------------------------------------------- v1.9：暖色 + 橘色按钮
  'settings-warm': {
    kind: 'code',
    project: 'src/Flick.App',
    files: [
      'src/Flick.App/SettingsWindow.xaml',
      'design/refine/settings.html',
      'docs/20-暖色改版.md',
    ],
    contains: [
      ['src/Flick.App/SettingsWindow.xaml', 'CleanModeSelector', '分档选择器不见了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'ApplyDockCorners', '贴边直角逻辑被删了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'CellCount = 6', '格子数不是 6'],
    ],
    notContains: [
      ['src/Flick.App/SettingsWindow.xaml', 'ComboBox', '又用回系统下拉框了'],
      ['src/Flick.App/SettingsWindow.xaml', '释放自身内存', '设置页还留着多余的按钮'],
      ['src/Flick.App/MainWindow.xaml.cs', '_hotZone.Present(', '热区浮层又回来了'],
    ],
    lightColor: 'src/Flick.App/MainWindow.xaml.cs',
    maxWidth: 54,
    render: {
      html: 'design/refine/settings.html', shot: 'assets/shots/settings-warm.png',
      w: 900, h: 700, dsf: 2, label: '暖色参考稿',
    },
    build: 'src/Flick.App',
    artifact: 'src/Flick.App/bin/Release/net10.0-windows/Flick.exe',
  },

  // ---------------------------------------------------------------- v2.0：档位即准备（删授权按钮）
  'mode-auto': {
    kind: 'code',
    project: 'src/Flick.App',
    files: [
      'src/Flick.App/SettingsWindow.xaml',
      'src/Flick.App/MainWindow.xaml.cs',
      'design/refine/settings.html',
      'docs/21-档位即准备.md',
    ],
    contains: [
      ['src/Flick.App/SettingsWindow.xaml', 'CleanModeSelector', '分档选择器不见了'],
      ['src/Flick.App/MainWindow.xaml.cs', '撤销管理员授权', '菜单里没有撤销授权的入口'],
      ['src/Flick.App/MainWindow.xaml.cs', 'ApplyDockCorners', '贴边直角逻辑被删了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'CellCount = 6', '格子数不是 6'],
    ],
    notContains: [
      ['src/Flick.App/SettingsWindow.xaml', '启用彻底清理', '授权按钮还在'],
      ['src/Flick.App/SettingsWindow.xaml', '已启用 · ', '授权按钮还在'],
      ['src/Flick.App/SettingsWindow.xaml', 'ComboBox', '又用回系统下拉框了'],
      ['src/Flick.App/MainWindow.xaml.cs', '_hotZone.Present(', '热区浮层又回来了'],
    ],
    lightColor: 'src/Flick.App/MainWindow.xaml.cs',
    maxWidth: 54,
    render: {
      html: 'design/refine/settings.html', shot: 'assets/shots/settings-mode.png',
      w: 900, h: 700, dsf: 2, label: '档位即准备参考稿',
    },
    build: 'src/Flick.App',
    artifact: 'src/Flick.App/bin/Release/net10.0-windows/Flick.exe',
  },

  // ---------------------------------------------------------------- v2.1：闲置态
  'idle-mode': {
    kind: 'code',
    project: 'src/Flick.App',
    files: [
      'src/Flick.App/MainWindow.xaml.cs',
      'design/refine/idle.html',
      'docs/23-闲置态.md',
    ],
    contains: [
      ['src/Flick.App/MainWindow.xaml.cs', 'Idle', '没有闲置态实现'],
      ['src/Flick.App/MainWindow.xaml.cs', 'ApplyDockCorners', '贴边直角逻辑被删了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'CellCount = 6', '格子数不是 6'],
      ['src/Flick.App/MainWindow.xaml.cs', 'TrayIcon', '托盘逻辑被删了'],
    ],
    notContains: [
      ['src/Flick.App/SettingsWindow.xaml', 'ComboBox', '又用回系统下拉框了'],
      ['src/Flick.App/MainWindow.xaml.cs', '_hotZone.Present(', '热区浮层又回来了'],
    ],
    lightColor: 'src/Flick.App/MainWindow.xaml.cs',
    maxWidth: 54,
    render: {
      html: 'design/refine/idle.html', shot: 'assets/shots/idle-state.png',
      w: 900, h: 700, dsf: 2, label: '闲置态参考稿',
    },
    build: 'src/Flick.App',
    artifact: 'src/Flick.App/bin/Release/net10.0-windows/Flick.exe',
  },

  // ---------------------------------------------------------------- v2.2：半身嵌入屏幕的闲置态
  'idle-v2': {
    kind: 'code',
    project: 'src/Flick.App',
    files: [
      'src/Flick.App/MainWindow.xaml',
      'src/Flick.App/MainWindow.xaml.cs',
      'design/refine/idle.html',
      'docs/24-半隐藏闲置态.md',
    ],
    contains: [
      ['src/Flick.App/MainWindow.xaml.cs', 'Idle', '没有闲置态实现'],
      ['src/Flick.App/MainWindow.xaml.cs', 'ApplyDockCorners', '贴边直角逻辑被删了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'CellCount = 6', '格子数不是 6'],
      ['src/Flick.App/MainWindow.xaml.cs', 'TrayIcon', '托盘逻辑被删了'],
    ],
    notContains: [
      ['src/Flick.App/SettingsWindow.xaml', 'ComboBox', '又用回系统下拉框了'],
      ['src/Flick.App/MainWindow.xaml.cs', '_hotZone.Present(', '热区浮层又回来了'],
    ],
    lightColor: 'src/Flick.App/MainWindow.xaml.cs',
    maxWidth: 54,
    render: {
      html: 'design/refine/idle.html', shot: 'assets/shots/idle-v2.png',
      w: 900, h: 700, dsf: 2, label: '半隐藏参考稿',
    },
    build: 'src/Flick.App',
    artifact: 'src/Flick.App/bin/Release/net10.0-windows/Flick.exe',
  },

  // ---------------------------------------------------------------- v2.3：闲置过渡动画
  'idle-motion': {
    kind: 'code',
    project: 'src/Flick.App',
    files: [
      'src/Flick.App/MainWindow.xaml.cs',
      'design/refine/idle-motion.html',
      'docs/25-闲置过渡动画.md',
    ],
    contains: [
      ['src/Flick.App/MainWindow.xaml.cs', 'FLICK_MOTION_LOG', '没有动作探针'],
      ['src/Flick.App/MainWindow.xaml.cs', 'Idle', '没有闲置态实现'],
      ['src/Flick.App/MainWindow.xaml.cs', 'ApplyDockCorners', '贴边直角逻辑被删了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'CellCount = 6', '格子数不是 6'],
    ],
    notContains: [
      ['src/Flick.App/SettingsWindow.xaml', 'ComboBox', '又用回系统下拉框了'],
      ['src/Flick.App/MainWindow.xaml.cs', '_hotZone.Present(', '热区浮层又回来了'],
    ],
    lightColor: 'src/Flick.App/MainWindow.xaml.cs',
    maxWidth: 54,
    render: {
      html: 'design/refine/idle-motion.html', shot: 'assets/shots/idle-motion.png',
      w: 900, h: 700, dsf: 2, label: '过渡时间线参考稿',
    },
    build: 'src/Flick.App',
    artifact: 'src/Flick.App/bin/Release/net10.0-windows/Flick.exe',
  },

  // ---------------------------------------------------------------- v2.4：四档 + 非阻塞
  'modes-async': {
    kind: 'code',
    project: 'src/Flick.App',
    files: [
      'src/Flick.App/Services/MemoryCleaner.cs',
      'src/Flick.App/Services/ElevatedClean.cs',
      'src/Flick.App/MainWindow.xaml.cs',
      'src/Flick.App/SettingsWindow.xaml',
      'design/refine/settings.html',
      'docs/26-分档与非阻塞.md',
    ],
    contains: [
      ['src/Flick.App/Services/MemoryCleaner.cs', 'Extreme', '没有极彻底档'],
      ['src/Flick.App/Services/ElevatedClean.cs', 'IsTaskInstalled', 'worker 检测逻辑不见了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'Idle', '闲置态被删了'],
      ['src/Flick.App/MainWindow.xaml.cs', 'TrayIcon', '托盘逻辑被删了'],
      ['src/Flick.App/SettingsWindow.xaml', 'CleanModeSelector', '分档选择器不见了'],
    ],
    notContains: [
      ['src/Flick.App/SettingsWindow.xaml', 'ComboBox', '又用回系统下拉框了'],
      ['src/Flick.App/MainWindow.xaml.cs', '_hotZone.Present(', '热区浮层又回来了'],
    ],
    lightColor: 'src/Flick.App/MainWindow.xaml.cs',
    maxWidth: 54,
    render: {
      html: 'design/refine/settings.html', shot: 'assets/shots/settings-modes.png',
      w: 900, h: 700, dsf: 2, label: '四档参考稿',
    },
    build: 'src/Flick.App',
    artifact: 'src/Flick.App/bin/Release/net10.0-windows/Flick.exe',
  },
};

// ------------------------------------------------------------------ 基础工具
const taskId = process.argv[2];
const probes = process.argv.slice(3);
const task = TASKS[taskId];

if (!task) {
  console.error(`未知 task-id: ${taskId}\n可用: ${Object.keys(TASKS).join(', ')}`);
  process.exit(2);
}

const errors = [];
let checks = 0;
const ok = (m) => { checks++; console.log('  [ok]   ' + m); };
const bad = (m) => { checks++; errors.push(m); console.log('  [FAIL] ' + m); };

function findBrowser() {
  const cands = [
    'C:/Program Files/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
    'C:/Program Files/Microsoft/Edge/Application/msedge.exe',
  ];
  for (const c of cands) if (fs.existsSync(c)) return c;
  return null;
}

function shoot(browser, htmlRel, outRel, w, h, dsf) {
  const out = P(outRel);
  fs.mkdirSync(path.dirname(out), { recursive: true });
  if (fs.existsSync(out)) fs.rmSync(out);
  const url = pathToFileURL(P(htmlRel)).href;
  const args = [
    '--headless=new',
    '--disable-gpu',
    '--no-first-run',
    '--no-default-browser-check',
    '--hide-scrollbars',
    `--force-device-scale-factor=${dsf}`,
    `--window-size=${w},${h}`,
    '--virtual-time-budget=2500',
    '--screenshot=' + out,
    url,
  ];
  try {
    execFileSync(browser, args, { stdio: 'pipe', timeout: 120000 });
  } catch (e) {
    return { ok: false, err: String(e && e.message).slice(0, 300) };
  }
  if (!fs.existsSync(out)) return { ok: false, err: '截图文件未生成' };
  return { ok: true, out };
}

function pngInfo(file) {
  const b = fs.readFileSync(file);
  if (b.subarray(0, 8).toString('hex') !== '89504e470d0a1a0a') return { bad: 'PNG 魔数错误' };
  if (b.length < 40) return { bad: 'PNG 过短' };
  return { w: b.readUInt32BE(16), h: b.readUInt32BE(20), bytes: b.length };
}

const OFFLINE_BLACKLIST = [
  /fonts\.googleapis\.com/i,
  /fonts\.gstatic\.com/i,
  /cdn\.jsdelivr\.net/i,
  /unpkg\.com/i,
  /cdnjs\.cloudflare\.com/i,
  /<script[^>]+src\s*=/i,
  /<link[^>]+href\s*=\s*["']https?:/i,
  /@import\s+url/i,
];

function checkHtml(rel, spec) {
  if (!fs.existsSync(P(rel))) { bad(`${rel} 不存在`); return null; }
  const src = fs.readFileSync(P(rel), 'utf8');
  if (src.length < 4000) { bad(`${rel} 内容过短 (${src.length} 字节)`); return null; }
  if (!/<!doctype html/i.test(src)) { bad(`${rel} 缺少 doctype`); return null; }
  if (!/<style/i.test(src)) { bad(`${rel} 缺少内联样式`); return null; }
  for (const re of OFFLINE_BLACKLIST) {
    if (re.test(src)) { bad(`${rel} 含外链资源（离线不可渲染）: ${re}`); return null; }
  }
  for (const s of spec.states || []) {
    if (!new RegExp(`data-state\\s*=\\s*["']${s}["']`, 'i').test(src)) {
      bad(`${rel} 缺少 data-state="${s}"`); return null;
    }
  }
  for (const v of spec.variants || []) {
    if (!new RegExp(`data-variant\\s*=\\s*["']${v}["']`, 'i').test(src)) {
      bad(`${rel} 缺少 data-variant="${v}"`); return null;
    }
  }
  for (const c of spec.controls || []) {
    if (!new RegExp(`data-control\\s*=\\s*["']${c}["']`, 'i').test(src)) {
      bad(`${rel} 设置页缺少控件 data-control="${c}"`); return null;
    }
  }
  if (spec.controls) ok(`${rel} 设置控件齐全 (${spec.controls.join(', ')})`);
  if (spec.variants && task.meterRequirement) {
    // 每个变体区块内必须有 CPU 与内存两条方块进度条
    const cpu = (src.match(/data-meter\s*=\s*["']cpu["']/gi) || []).length;
    const mem = (src.match(/data-meter\s*=\s*["']mem["']/gi) || []).length;
    const need = spec.variants.length;
    if (cpu < need || mem < need) {
      bad(`${rel} 方块进度条不足：CPU ${cpu}/${need}，内存 ${mem}/${need}（每个变体都要有）`);
      return null;
    }
    ok(`${rel} 方块进度条覆盖 CPU ${cpu} / 内存 ${mem}（变体 ${need} 个）`);
  }
  if (spec.variants && task.vertical) {
    const need = spec.variants.length * 2;   // 每个变体 CPU + 内存各一条竖排
    const axis = (src.match(/data-axis\s*=\s*["']vertical["']/gi) || []).length;
    if (axis < need) {
      bad(`${rel} 竖排方块不足：${axis}/${need}（每个变体的 CPU 与内存都必须 data-axis="vertical"）`);
      return null;
    }
    ok(`${rel} 竖排方块 ${axis} 条`);
  }
  if (spec.variants && task.clipCount) {
    const clip = (src.match(/data-clip-count/gi) || []).length;
    if (clip < spec.variants.length) {
      bad(`${rel} 剪贴板字数区不足：${clip}/${spec.variants.length}`);
      return null;
    }
    ok(`${rel} 剪贴板字数区 ${clip} 处`);
  }
  if (task.palette) {
    for (const hex of task.palette) {
      if (!new RegExp(hex, 'i').test(src)) {
        bad(`${rel} 缺少 Claude 色板色 ${hex}`);
        return null;
      }
    }
    ok(`${rel} 色板齐全 (${task.palette.join(' ')})`);
  }
  if (task.segments && spec.variants) {
    const found = [...src.matchAll(/data-segments\s*=\s*["'](\d+)["']/gi)].map((m) => Number(m[1]));
    if (!found.length) { bad(`${rel} 没有任何 data-segments 声明`); return null; }
    const illegal = [...new Set(found)].filter((n) => !task.segments.includes(n));
    if (illegal.length) {
      bad(`${rel} 格数 ${illegal.join('/')} 不在允许值 ${task.segments.join('/')} 内`);
      return null;
    }
    ok(`${rel} 格数声明 ${[...new Set(found)].sort().join('/')}，共 ${found.length} 条`);
  }
  if (task.forbid) {
    for (const f of task.forbid) {
      if (src.includes(f)) { bad(`${rel} 出现了本轮明确禁止的东西：${f}`); return null; }
    }
    ok(`${rel} 未出现禁止项 (${task.forbid.join(', ')})`);
  }
  ok(`${rel} 静态检查通过 (${(src.length / 1024).toFixed(1)} KB)`);
  return src;
}

// ------------------------------------------------------------------ 主流程
console.log(`\n=== fire.mjs :: task=${taskId} ===`);
console.log(`probes: ${probes.length}\n`);

for (const p of probes) {
  if (!fs.existsSync(P(p))) bad(`探针文件缺失: ${p}`);
  else ok(`探针存在: ${p}`);
}

const browser = findBrowser();
if (!browser) bad('找不到 Chrome / Edge，无法做渲染探针');
else ok(`浏览器: ${browser}`);

// ------------------------------------------------------------------ 代码类任务
if (task.kind === 'code') {
  for (const f of task.files) {
    if (!fs.existsSync(P(f))) bad(`缺少文件: ${f}`);
    else ok(`文件存在: ${f}`);
  }

  for (const [file, needle, msg] of task.contains) {
    if (!fs.existsSync(P(file))) { bad(`${msg}（${file} 不存在）`); continue; }
    const src = fs.readFileSync(P(file), 'utf8');
    if (!src.includes(needle)) bad(`${msg || `缺少 ${needle}`}：${file} 里找不到 «${needle}»`);
    else ok(`${path.basename(file)} 含 «${needle}»`);
  }

  for (const [file, needle, msg] of task.notContains || []) {
    if (!fs.existsSync(P(file))) continue;
    const src = fs.readFileSync(P(file), 'utf8');
    if (src.includes(needle)) bad(`${msg}：${file} 里仍有 «${needle}»`);
    else ok(`${path.basename(file)} 已不含 «${needle}»`);
  }

  // 空槽必须是浅色：按 WCAG 相对亮度判断
  if (task.lightColor) {
    const src = fs.readFileSync(P(task.lightColor), 'utf8');
    let rgb = null;
    const m1 = src.match(/SunkenBrush[^\n]*FromRgb\(0x([0-9A-Fa-f]{2}),\s*0x([0-9A-Fa-f]{2}),\s*0x([0-9A-Fa-f]{2})\)/);
    const m2 = src.match(/SunkenBrush[^\n]*#([0-9A-Fa-f]{6})/);
    if (m1) rgb = [m1[1], m1[2], m1[3]].map((h) => parseInt(h, 16));
    else if (m2) rgb = [0, 2, 4].map((i) => parseInt(m2[1].slice(i, i + 2), 16));
    if (!rgb) bad('找不到 SunkenBrush 的颜色');
    else {
      const f = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); };
      const L = 0.2126 * f(rgb[0]) + 0.7152 * f(rgb[1]) + 0.0722 * f(rgb[2]);
      const hex = '#' + rgb.map((v) => v.toString(16).padStart(2, '0')).join('').toUpperCase();
      if (L < 0.45) bad(`空槽 ${hex} 太深（相对亮度 ${L.toFixed(2)} < 0.45），用户要求浅色`);
      else ok(`空槽 ${hex} 是浅色（相对亮度 ${L.toFixed(2)}）`);
    }
  }

  // 尺寸闸门：卡片宽度必须收回到 56 DIP 以内
  if (task.maxWidth) {
    const xaml = fs.readFileSync(P('src/Flick.App/MainWindow.xaml'), 'utf8');
    const m = xaml.match(/Width="(\d+(?:\.\d+)?)"/);
    if (!m) bad('MainWindow.xaml 里找不到 Width');
    else {
      const winW = Number(m[1]);
      const cardW = winW - 2 * 10;   // 两侧各 10 DIP 阴影留白
      if (cardW > task.maxWidth) bad(`卡片宽 ${cardW} DIP 超过上限 ${task.maxWidth}`);
      else ok(`卡片宽 ${cardW} DIP ≤ ${task.maxWidth}`);
    }
  }

  if (task.render) {
    const r = task.render;
    if (!fs.existsSync(P(r.html))) bad(`${r.label} 参考稿不存在`);
    else if (browser) {
      const res = shoot(browser, r.html, r.shot, r.w, r.h, r.dsf);
      if (!res.ok) bad(`${r.label} 渲染失败: ${res.err}`);
      else {
        const info = pngInfo(P(r.shot));
        if (info.bad || info.bytes < 20000) bad(`${r.label} 截图异常`);
        else ok(`${r.label} 渲染通过 ${info.w}x${info.h}`);
      }
    }
  }

  if (task.build) {
    console.log(`\n  构建 ${task.build} …`);
    try {
      execFileSync('dotnet', ['build', '-c', 'Release', '-v', 'q', '--nologo'],
        { cwd: P(task.build), stdio: 'pipe', timeout: 300000 });
      ok('dotnet build 通过（0 错误）');
    } catch (e) {
      const out = String(e.stdout || '') + String(e.stderr || '');
      bad('dotnet build 失败：\n' + out.split('\n').filter((l) => /error|错误/i.test(l)).slice(0, 6).join('\n'));
    }
  }

  if (task.artifact) {
    if (!fs.existsSync(P(task.artifact))) bad(`编译产物不存在: ${task.artifact}`);
    else ok(`编译产物存在: ${task.artifact}`);
  }

  console.log('\n' + '-'.repeat(52));
  if (errors.length) {
    console.log(`TRIGGER_NOT_FIRED  失败 ${errors.length} 项 / 共 ${checks} 项检查`);
    for (const e of errors) console.log('  - ' + e);
    process.exit(1);
  }
  const receipt = {
    task_id: taskId,
    fired_at: new Date().toISOString(),
    checks,
    probes,
    kind: 'code',
    build: task.build,
    artifact: task.artifact,
    script: 'scripts/qa/fire.mjs',
  };
  const outRel = `docs/trigger/${taskId}.done.json`;
  fs.mkdirSync(P('docs/trigger'), { recursive: true });
  fs.writeFileSync(P(outRel), JSON.stringify(receipt, null, 2), 'utf8');
  console.log(`全部 ${checks} 项检查通过`);
  console.log(`TRIGGER_FIRED ${outRel}`);
  process.exit(0);
}

const hashes = [];

for (const spec of task.pages) {
  checkHtml(spec.html, spec);
  if (!browser) continue;
  const r = shoot(browser, spec.html, spec.shot, spec.w, spec.h, spec.dsf);
  if (!r.ok) { bad(`${spec.label} 截图失败: ${r.err}`); continue; }
  const info = pngInfo(P(spec.shot));
  if (info.bad) { bad(`${spec.label} 截图损坏: ${info.bad}`); continue; }

  const expW = spec.w * spec.dsf;
  const expH = spec.h * spec.dsf;
  if (info.w !== expW || info.h !== expH) {
    bad(`${spec.label} 渲染尺寸 ${info.w}x${info.h}，应为 ${expW}x${expH}`);
    continue;
  }
  if (spec.exact && (info.w !== spec.exact[0] || info.h !== spec.exact[1])) {
    bad(`${spec.label} 必须是 1:1 真实尺寸 ${spec.exact.join('x')}，实际 ${info.w}x${info.h}`);
    continue;
  }
  if (info.bytes < 30000) { bad(`${spec.label} 截图疑似空白 (${info.bytes} 字节)`); continue; }

  const h = crypto.createHash('sha256').update(fs.readFileSync(P(spec.shot))).digest('hex');
  hashes.push({ name: spec.label, h });
  ok(`${spec.label} 渲染通过 ${info.w}x${info.h} ${(info.bytes / 1024).toFixed(0)}KB sha=${h.slice(0, 12)}`);
}

for (const spec of task.extras || []) {
  checkHtml(spec.html, spec);
  if (!browser) continue;
  const r = shoot(browser, spec.html, spec.shot, spec.w, spec.h, spec.dsf);
  if (!r.ok) { bad(`${spec.html} 截图失败: ${r.err}`); continue; }
  const info = pngInfo(P(spec.shot));
  if (info.bad || info.bytes < 30000) { bad(`${spec.html} 截图异常`); continue; }
  ok(`${spec.html} 渲染通过 ${info.w}x${info.h}`);
}

if (task.distinct && hashes.length >= 2) {
  if (new Set(hashes.map((x) => x.h)).size < hashes.length) {
    bad('多张渲染结果重复——疑似复制粘贴同一套界面改色');
  } else {
    ok(`${hashes.length} 张渲染结果互不相同`);
  }
}

if (task.report) {
  if (!fs.existsSync(P(task.report))) bad(`缺少交付报告 ${task.report}`);
  else ok('交付报告存在');
}

// ------------------------------------------------------------------ 判定
console.log('\n' + '-'.repeat(52));
if (errors.length) {
  console.log(`TRIGGER_NOT_FIRED  失败 ${errors.length} 项 / 共 ${checks} 项检查`);
  for (const e of errors) console.log('  - ' + e);
  process.exit(1);
}

const receipt = {
  task_id: taskId,
  fired_at: new Date().toISOString(),
  checks,
  probes,
  artifacts: task.pages.map((p) => ({ html: p.html, png: p.shot, viewport: [p.w, p.h], dsf: p.dsf })),
  screenshots_sha256: Object.fromEntries(hashes.map((x) => [x.name, x.h])),
  script: 'scripts/qa/fire.mjs',
};
const outRel = `docs/trigger/${taskId}.done.json`;
fs.mkdirSync(P('docs/trigger'), { recursive: true });
fs.writeFileSync(P(outRel), JSON.stringify(receipt, null, 2), 'utf8');

console.log(`全部 ${checks} 项检查通过`);
console.log(`TRIGGER_FIRED ${outRel}`);

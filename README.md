<p align="center">
  <img src="docs/icon.png" width="96" alt="一隅 Nook 图标：极简墙角与光影">
</p>

<h1 align="center">一隅 · Nook</h1>

<p align="center"><em>专为 Windows 桌面小副屏打造的信息看板、自动歌词屏与触控面板。</em></p>

<p align="center">
  <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D4?style=flat-square&logo=windows" alt="Windows 10/11">
  <img src="https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet" alt=".NET 10">
  <img src="https://img.shields.io/badge/Version-1.0.0-4FC3F7?style=flat-square" alt="v1.0.0">
  <img src="https://img.shields.io/badge/License-MIT-81C784?style=flat-square" alt="MIT License">
</p>

<p align="center">
  <img src="docs/screenshots/hero-lyrics.png" alt="一隅 (Nook) 双栏毛玻璃歌词屏预览" width="100%">
</p>

桌面 5.5 英寸小副屏坐远了看不清字，调大系统缩放又容易让普通窗口上下截断。**一隅 (Nook)** 基于开源项目 [Shoji](https://github.com/Taheri-meisam/shoji) 打造，针对 Windows 平台与中文环境进行了瘦身、全量简体中文化与视觉重构：开机自动全屏常驻副屏，**默认展示信息看板，放歌自动切到歌词屏，玩游戏自动切到性能监控，还能滑动切换到触控快捷面板**。

> 欢迎前往 [Releases 页面](https://github.com/Teyvat0/nook/releases/latest) 直接下载免环境安装包或便携版。

---

## 下载与安装

前往 [GitHub Releases](https://github.com/Teyvat0/nook/releases/latest) 下载最新版本（所有版本均为自包含打包，**无需预装 .NET 10**）：

| 版本 | 文件 | 使用方式 |
|------|------|----------|
| **安装版** | `Nook-Setup.exe` | 运行后选择安装（无需管理员权限，默认安装至 `%LOCALAPPDATA%\Programs\Nook`） |
| **绿色便携版** | `Nook-portable.zip` | 解压即用，内置 `portable` 标记，配置与日志保存在程序同级 `data\` 目录 |
| **单文件版** | `Nook.exe` | 独立自包含单文件程序，可直接运行 |

- 首次运行若 Windows SmartScreen 提示未签名，点击 **「更多信息 → 仍要运行」** 即可。
- 每个 Release 均附带 `SHA256SUMS.txt` 校验文件，可用于核对下载完整性。

---

## 核心特性

### 1. 场景自动切换，不用手动切页
- **默认优先级**：`游戏监控`（全屏游戏）→ `正在听歌`（后台播放音乐即触发）→ `离开屏保`（闲置 10 分钟切到大时钟）。
- 也支持按前台应用、时间段自定义规则，或配合昼夜主题自动切换。

### 2. 重设计的双栏毛玻璃歌词屏
- **左右 2:3 分栏**：左侧高清大封面（`480px` 解码 + 柔和投影）、歌名歌手、进度条与居中圆形强调色播放主按钮；右侧居中呼吸感 5 行歌词、上下渐隐遮罩与柔和光晕高亮。
- **双源歌词**：优先请求 **网易云音乐公开歌词接口**（`music.163.com`），未命中自动回退 **lrclib.net**，右上角直接标出当前歌词来源。
- **解决网易云不传进度条**：针对 SMTC 不上报时间线的播放器内置本地计时推算，并将歌词接口返回的总时长同步回左侧播放卡片进度条，支持 `±1s / ±5s` 触控微调对时。
- **实时字号调节**：右下角常驻 **`A−` | `100%` | `A+`** 胶囊按钮，支持 **7 档字号（`75%–175%`）** 即时生效并自动记住。
- **专辑氛围光**：双卡采用微透明玻璃质感，透出底层经高斯模糊处理的专辑封面氛围色。

### 3. 为中文与国内环境深度定制
- **全量简体中文**：内置 `zh-cn.json` 语言包，覆盖全部界面、设置项、状态指示灯、日期格式与默认快捷按钮。
- **清晰中文字体**：全局字体回退链优化为 `PingFang SC, MiSans, Microsoft YaHei UI`，远距离阅读更舒服。
- **国内直连友好**：Ping 监控默认目标改为 `223.5.5.5`；天气地理编码启用中文；手机局域网 Web 副屏移除国内访问超时的 Google Fonts 外链。
- **纯 Windows 精简**：移除 Linux 代码、打包脚本以及纯海外/智能家居模块（电价、Twitch、行情 ticker、Home Assistant、MQTT），结构更轻量。

### 4. 低占用与小副屏友好
- **性能大幅优化**：仅刷新当前可见页，隐藏页立即停止 30fps 仪表定时器。
- **主屏弹出设置**：设置面板与初始化向导强制在**主屏工作区居中打开**，避免在小副屏上窗口过大、上下出边无法拖动。
- **内置小副屏预设**：提供 `5.5 寸大字 (miniscreen)` 等多套布局预设，也可长按任意磁贴直接在副屏上调整大小与样式。

---

## 界面预览

以下截图均在 `1280×720` 逻辑分辨率（对应 5.5 寸 `1920×1080 @ 150%` 缩放副屏）下使用内置演示数据由 WPF 引擎真实离屏渲染生成。

### 信息看板（Midnight 主题）
<img src="docs/screenshots/page-main.png" alt="一隅 信息看板页" width="100%">

### 游戏监控（Hypercar 主题）
<img src="docs/screenshots/page-gaming.png" alt="一隅 游戏监控页" width="100%">

### 触控面板与专注计时（Aurora 主题）
<img src="docs/screenshots/page-deck.png" alt="一隅 触控操控页" width="100%">

### 多主题风格预览

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/theme-tokyo.png" alt="Tokyo Neon 主题"><br>
      <b>Tokyo Neon（赛博霓虹）</b>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/theme-sakura.png" alt="Sakura 主题"><br>
      <b>Sakura（浅色和风）</b>
    </td>
  </tr>
</table>

---

## 内置模块一览

| 分类 | 模块 | 说明 |
|------|------|------|
| **系统与硬件** | `clock`、`cpu`、`gpu`、`memory`、`power`、`network`、`ping`、`disks`、`drivehealth`、`temps`、`fans`、`system`、`battery` | 实时监控负载、温度、功耗、网速、延迟、磁盘空间与 SMART 健康度等（部分温度/风扇/FPS 需管理员权限与 PawnIO） |
| **游戏与诊断** | `fps`、`recap`、`incidents`、`processes`、`taskmanager`、`history`、`status`、`overview` | 实时帧率与 1% Low、游戏战报、异常飞行记录仪、动态进程排行与历史曲线 |
| **音乐与娱乐** | `media`、`lyrics`、`photos`、`mirror` | 全局媒体控制、双栏同步歌词屏、本地相框轮播与窗口/区域镜像 |
| **操控与效率** | `deck`、`mixer`、`timer`、`activity`、`calendar`、`agenda`、`worldclock` | 触控快捷按钮面板、分应用音量混合器、番茄钟、应用活跃统计与日历日程 |
| **开发与联网** | `weather`、`forecast`、`aiusage`、`localmodels`、`tasks`、`github`、`websites`、`webvalue`、`notifications` | 天气与逐小时预报、Claude Code / Codex 用量统计、Ollama/LM Studio 本地模型监控、GitHub CI/PR、站点监控、自定义 JSON 数值与内存级通知预览 |

> 默认安装数据目录为 `%APPDATA%\Nook`，支持**便携模式**（在程序旁创建名为 `portable` 的空文件即可）。涉及令牌、私有日历链接等敏感配置均保存于 **Windows 凭据管理器**。

---

## 从源码构建与打包

### 环境要求
- **Windows 10 / 11**（x64）
- **.NET 10 SDK**（`net10.0-windows10.0.19041.0`）

### 运行测试
```powershell
dotnet test tests/Shoji.Tests/Shoji.Tests.csproj -c Release --nologo
```

### 打包生成 exe 与便携版
```powershell
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

打包完成后会在 `dist\` 目录生成：
- `dist\Nook-Setup.exe` — 安装版（默认安装到 `%LOCALAPPDATA%\Programs\Nook`）
- `dist\Nook.exe` — 单文件独立运行版
- `dist\Nook-portable.zip` — 便携压缩包

> 如需读取 CPU 温度、风扇转速、功耗或游戏 FPS，可在设置中开启「以管理员身份开机启动」，并按提示安装驱动组件。

---

## 隐私说明

所有硬件采集与显示均在本机完成，无遥测或广告。详见 [PRIVACY.md](PRIVACY.md)。

## 开源协议与致谢

- 本项目基于 [Taheri-meisam/shoji](https://github.com/Taheri-meisam/shoji)（版权所有 © 2026 Meisam Taheri）进行 Windows 纯净化、简体中文化、国内适配与音乐/歌词交互重构。
- 沿用上游 **MIT License** 开源，完整许可文本见 [LICENSE](LICENSE)。
- 字体许可文件位于 `src/Shoji/Fonts/` 目录（Barlow、Barlow Condensed、Caveat、JetBrains Mono、Michroma、Orbitron 均为 SIL OFL 1.1）。

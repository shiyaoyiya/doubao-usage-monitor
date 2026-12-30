<p align="center">
  <img src="docs/images/icon.png" width="110" alt="DoubaoUsageMonitor icon">
</p>

<h1 align="center">DoubaoUsageMonitor</h1>

<p align="center">在豆包桌面客户端输入框底行，常驻显示当前工作模式会话的上下文用量。</p>

<p align="center">
  <a href="https://github.com/shiyaoyiya/doubao-usage-monitor/releases/latest"><img src="https://img.shields.io/github/v/release/shiyaoyiya/doubao-usage-monitor" alt="release"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-4a90e2" alt="platform">
  <img src="https://img.shields.io/badge/.NET-8.0-512bd4" alt=".NET">
  <a href="LICENSE"><img src="https://img.shields.io/github/license/shiyaoyiya/doubao-usage-monitor" alt="license"></a>
</p>

## 简介

**DoubaoUsageMonitor（豆包用量悬浮条）** 是一个常驻 Windows 系统托盘的桌面小工具，用来查看豆包桌面客户端「工作模式」当前会话的上下文用量。

它会在豆包输入框底行嵌入一个可点击的用量胶囊（例如 `38.8% · 116.5K/300K`），点击后展开用量明细面板。读取数据的过程可以做到**完全静默**，不会自动弹出技能菜单或官方用量窗口。

> 本项目是非官方第三方工具，与字节跳动 / 豆包官方无关。程序只在本机读取客户端本地状态，不联网、不上传任何数据。

## 截图

| 输入框底行胶囊 | 用量明细面板 |
| --- | --- |
| ![输入框底行胶囊](docs/images/pill.png) | ![用量明细面板](docs/images/panel.png) |

| 托盘仪表盘图标 | 自动接管提示 |
| --- | --- |
| ![托盘图标](docs/images/icon.png) | ![自动接管提示](docs/images/toast.png) |

## 功能特性

- **输入框底行嵌入**：胶囊跟随豆包窗口位置，自动贴合输入框底部功能栏；窗口变窄时自动压缩为紧凑样式。
- **用量明细**：点击胶囊展开面板，显示上下文用量进度条、对话消息 / 系统提示词 / 工具及子智能体 / 技能四项占比、可用额度与赠送信息、更新时间，并支持「立即刷新」。
- **静默读取（推荐）**：通过本机调试端口（CDP）读取豆包消息 store 中的 `ext.context_window_usage` 数据，切换会话、收发消息时都不会弹出技能菜单或官方用量弹窗。
- **自动保持静默**：勾选后，正常打开豆包（没有调试端口）时插件会自动带调试端口重启豆包一次；之后切会话、发消息全程静默。设置会持久化保存，重启电脑后依然有效。
- **按需读取回退**：如果没有启用静默模式，点击胶囊或托盘「立即刷新」时会短暂借用官方「技能 → 用量」窗口读取一次并自动关闭；不会在后台自动弹窗。
- **托盘常驻**：白色仪表盘托盘图标，右键菜单包含立即刷新、启用静默读取、自动保持静默、开机自启、暂停跟随、退出等选项。
- **开机自启**：托盘菜单勾选「开机自启」后写入当前用户注册表 Run 项，无需额外安装器。
- **深浅色跟随**：胶囊与面板会跟随系统主题切换浅色/深色样式。
- **单文件免安装**：`win-x64` 自包含单文件 exe，不需要单独安装 .NET 运行时。

## 安装与使用

### 系统要求

- Windows 10 / 11 x64
- 豆包桌面客户端（工作模式）；当前版本基于豆包 `2.41.16` 适配

### 快速开始

1. 前往 [Releases](https://github.com/shiyaoyiya/doubao-usage-monitor/releases/latest) 下载 `DoubaoUsageMonitor.exe`，放到一个固定目录（例如 `C:\Tools\DoubaoUsageMonitor\`）后双击运行。
2. 程序启动后常驻系统托盘（白色仪表盘图标），并尝试在豆包输入框底行显示用量胶囊。第一次运行可能需要等待几秒让豆包窗口就绪。
3. **启用静默读取（推荐）**：
   - 右键托盘图标，勾选 **「自动保持静默（豆包正常打开时自动接管）」**。勾选后插件会自动带调试端口重启豆包一次（豆包窗口会短暂关闭并自动重新打开），之后切会话、发消息都保持静默读取。
   - 如果只想临时启用一次，可以点击 **「启用静默读取（重启豆包一次）」**。
   - 建议同时勾选 **「开机自启」**，这样重启电脑后插件也会自动运行并接管。
4. 点击输入框底行的用量胶囊即可展开明细面板；点击面板右下角「立即刷新」可手动刷新当前会话用量。

> **注意**：启用静默读取时豆包会被重启一次。请先确认输入框里没有尚未发送的重要草稿。

### 托盘菜单说明

| 菜单项 | 说明 |
| --- | --- |
| 立即刷新 | 立即读取当前会话用量。静默模式下不会弹窗；按需模式下会短暂打开官方用量窗口。 |
| 启用静默读取（重启豆包一次） | 带 `--remote-debugging-port=9222` 参数重启豆包，开启静默读取。 |
| 自动保持静默（豆包正常打开时自动接管） | 可选且持久化。勾选后，检测到豆包正常启动（没有调试端口）会自动接管并重启一次；失败会停止自动重试并给出提示。 |
| 开机自启 | 可选，写入/删除当前用户注册表的 Run 启动项。 |
| 自动读取（旧方式，会短暂弹出官方窗） | 兼容旧行为：定时通过界面自动化打开官方弹窗读取；不推荐日常使用。 |
| 暂停跟随 | 暂时隐藏胶囊并停止刷新。 |
| 退出 | 退出插件并移除托盘图标。 |

### 设置保存位置

- 自动保持静默：`%APPDATA%\DoubaoUsageMonitor\settings.json`（内容形如 `{"AutoSilent":true}`）
- 开机自启：`HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run`
- 调试日志（仅在带 `--debug` 参数启动时写入）：`%TEMP%\DoubaoUsageMonitor.log`

## 工作原理

```text
┌──────────────────────────────┐
│       DoubaoUsageMonitor     │
│  ┌────────────────────────┐  │
│  │ MainController         │  │  轮询窗口位置 / 主题 / 当前会话
│  └──────────┬─────────────┘  │
│             │                │
│   静默模式  │  回退按需模式  │
│             ▼                ▼
│        CdpReader          UiaReader
│             │                │
│             ▼                ▼
│  豆包 doubao-chat 页面   官方「技能 → 用量」弹窗
│  消息 store 中的          （仅点击时触发，读完关闭）
│  context_window_usage
└──────────────────────────────┘
```

- **窗口跟随**：通过 Win32 / UI Automation 找到豆包主窗口，定位输入框底部功能栏的空白区域，把 WPF 透明胶囊窗口贴靠到该位置；同时监听系统主题和窗口位置变化。
- **静默读取**：通过 `http://127.0.0.1:9222/json/list` 找到 `doubao://doubao-chat/...` 页面，连接该页面 CDP；动态获取页面 webpack `require`，查找消息 store 模块，再按当前会话 ID 读取最后一条包含 `ext.context_window_usage` 的消息。
- **会话识别**：从豆包侧边栏当前激活会话项的 `AutomationId`（`conversation_<id>`）读取会话 ID，再映射到消息 store；没有活动会话或新会话没有助手回复时显示 `上下文 —`。
- **自动接管**：后台轮询检查本机 `9222` 调试端口。如果勾选了「自动保持静默」且豆包正在运行但没有调试端口，就调用重启流程：关闭豆包进程 → 以 `--remote-debugging-port=9222 --remote-allow-origins=*` 重新启动 → 如果调试启动失败则自动退回普通启动并停止重试。
- **数据口径**：上下文总量 = `system_prompt + messages + skills + tools`，百分比 = 总量 / `total_window_size`；与官方「用量」面板一致。

## 从源码构建

需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（Windows）。

```powershell
dotnet publish DoubaoUsageMonitor.csproj `
  -c Release -r win-x64 `
  -p:SelfContained=true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o publish
```

构建完成后输出 `publish\DoubaoUsageMonitor.exe`（约 145 MB，自包含 .NET 运行时）。

### 开发与调试参数

- `--debug`：写入日志到 `%TEMP%\DoubaoUsageMonitor.log`
- `--cdp-test [--out <file>]`：探测一次静默读取并输出结果
- `--restart-doubao-debug [--out <file>]`：带调试端口重启豆包并探测
- `--notify-test`：预览自定义提示条
- `--selftest` / `--anchoronly [--out <file>]`：检查窗口锚点与 UI 自动化采集

也可以通过环境变量 `DOUBAO_CDP_PORT` 指定调试端口（默认 `9222`）。

## 兼容性与已知限制

- 本工具依赖豆包桌面客户端的内部消息 store 结构、UIA 控件布局和 Chromium 调试协议。**豆包客户端升级后如果读取失效，需要重新适配**。失效时静默模式会自动回退为按需读取，不会影响豆包正常使用。
- 目前只针对 Windows 版豆包桌面客户端的工作模式优化，不保证其他版本、其他模式或其他平台可用。
- 自动接管会重启豆包一次；重启期间豆包界面会短暂关闭，插件会尽量自动重新打开豆包。
- 静默读取时调试端口仅用于本机回环访问（`127.0.0.1:9222`）；如介意占用调试端口，可在托盘关闭自动保持静默，改用按需读取。
- 「可用额度」「赠送」等字段与官方弹窗一致，静默模式下若本地消息中没有对应数据会显示 `—`。

## 常见问题

**Q：胶囊显示「上下文 —」怎么办？**
A：先确认豆包已经打开且当前会话有助手回复；点击胶囊打开面板后点「立即刷新」；如果仍未恢复，右键托盘勾选「自动保持静默」或点击「启用静默读取（重启豆包一次）」。

**Q：重启电脑后还需要重新设置吗？**
A：不需要。「自动保持静默」保存在 `%APPDATA%\DoubaoUsageMonitor\settings.json`，开机自启勾选保存在当前用户注册表；只要两者都开着，开机后插件会自动启动，并在正常打开豆包时自动接管。

**Q：为什么我正常打开豆包时它被重启了一次？**
A：这是「自动保持静默」的接管流程：需要给豆包加上本机调试端口才能在不弹窗的情况下读取用量。如果不想自动重启，可在托盘取消勾选「自动保持静默」，改为按需读取。

**Q：切换会话时会不会弹出技能面板或官方用量窗？**
A：启用静默读取后不会。只有未启用静默模式、手动点击胶囊或托盘「立即刷新」时，按需模式才会短暂打开官方用量窗口并自动关闭。

## License

[MIT](LICENSE)
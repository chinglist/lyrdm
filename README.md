# LyRDM · 远程桌面管理器

**简体中文** | [English](#english)

> **下载即用**：
> - [Gitee Releases（国内推荐）](https://gitee.com/super-pea-shooter/lyrdm/releases)
> - [GitHub Releases](https://github.com/chinglist/lyrdm/releases/latest)
>
> 免安装，解压 `LYRDM.zip` 后运行 `LyRDM.Wpf.exe` 即可（需 **64 位 Windows**、.NET Framework 4.7.2；SSH 终端需 WebView2 Runtime）

一款 Windows 平台上的远程桌面与 SSH 连接管理器，基于 **C# / WPF / .NET Framework 4.7.2**。它不只是一个"连接远程桌面的工具"，核心解决的是**连接多了以后杂乱难管**的问题：把所有 RDP 和 SSH 连接收进一个窗口，卡片式总览、多标签会话、一键独立窗口，内置 SFTP 文件管理面板，点鼠标就够了。

当前版本：**v2.1.0**（完整更新记录见 Gitee / GitHub Releases）。

## 为什么不用 Windows 自带的 mstsc

`mstsc` 每开一个连接就是一个独立窗口，开十个就是桌面上十个窗口，来回切换很容易蒙。LyRDM 的思路是：

- **总览清晰**：所有连接以卡片形式展示，名称、地址、备注、缩略图一眼看全，不用猜哪个窗口是哪台机器。
- **多标签会话**：多个远程桌面 / SSH 终端在同一个窗口的标签页里切换，当前在哪个、开了哪些一目了然。
- **远程文件一站管理**：SSH 会话内可直接拉出 SFTP 文件面板，上传、下载、在线编辑、右键管理远端文件。
- **灵活显示**：想分屏就把会话弹成独立窗口，想大屏就全屏显示，鼠标点一下即可。
- **不用记地址**：新建一次，之后搜索、点击即连。

## 功能特性

### 远程桌面（RDP）
- 连接的新建 / 编辑 / 删除，按名称、地址、备注、用户名搜索过滤
- 多标签远程桌面会话，支持会话弹成独立窗口、全屏显示
- 每个连接自动生成桌面缩略图，连接后回写并显示
- 跨屏 / DPI 变化时自动校正远端分辨率，SmartSizing 接近 1:1
- 启动自动检测 CredSSP `AllowEncryptionOracle` 策略并给出提示
- 连接前二次确认（可选，按连接单独设置）

### SSH 终端
- 基于 **WebView2 + 本地 xterm.js** 的多标签交互式终端，支持中文显示与中文输入法
- 支持用户名密码认证、私钥认证及私钥口令（Passphrase，使用 Windows DPAPI 加密保存）
- 支持窗口大小拉伸时自动同步远端 PTY 行列尺寸
- **HostKey TOFU 安全校验**：首次连接弹窗确认指纹后保存；后续指纹不一致时明确告警（默认拒绝或更新并继续），指纹存于 `%LocalAppData%\LyRDM\known_hosts.json`
- 界面支持简体中文 / 英文切换（设置中切换）

### SFTP 文件面板（SSH 会话内）
- 远程目录浏览、多文件上传、文件下载，独立 SFTP 通道流式分块传输，带实时进度与取消
- **拖拽上传 / 拖拽下载**：文件可直接从面板拖到桌面或资源管理器指定文件夹；拖拽下载统一通过 1KB 嗅探定位文件确认目标目录后直接流式写入，支持同名覆盖询问 / 自动重命名
- **远程在线编辑与打开方式**：将远端文件下载到本地临时目录，使用 Windows 默认关联程序或系统“打开方式”对话框选择本地编辑器（记事本、VS Code 等均可）；监听 `Ctrl+S` 保存后静默防抖 2 秒自动回传覆盖到服务器
- **完整右键菜单**：编辑、打开方式、复制、剪切、粘贴、重命名、下载、刷新、删除
  - 复制 / 粘贴严格限定在**同一台服务器内部**，跨服务器粘贴直接拒绝并保留剪贴板
  - 服务器内复制调用远端本机 `cp -a`（保留权限、自动避让同名），剪切走元数据重命名，均**不在网络中搬运文件数据**

## 项目结构

```
LyRDM.sln
├── LyRDM/                     # 早期 WinForms 原型（.NET Framework 4.7.2），保留供参考
└── LyRDM.Wpf/                 # 主程序（net472、x64）
    ├── Views/
    │   ├── MainWindow.xaml(.cs)               # 主窗口、连接卡片列表
    │   ├── Session/                           # RdpWindow、SshWindow、SessionPopoutWindow（多标签会话）
    │   └── Dialogs/                           # EditConnectionWindow（新建/编辑）、SettingsWindow、HostKeyWindow 等
    ├── Controls/              # ConnectionCard、SftpPanel（文件面板）、SshTerminalControl（WebView2 终端）
    ├── Config/                # ConfigManager、ConfigModel
    ├── Security/              # HostKeyManager（TOFU 指纹）、SecretProtector（DPAPI）、CredSspHelper
    ├── Ssh/                   # SshClientFactory（SSH.NET 统一创建入口）
    ├── Assets/                # 本地 xterm 前端资源（index.html、xterm.js、addon-fit.js）
    ├── Resources/             # 中英文词条（Strings.resx / Strings.en-US.resx）
    ├── libs/                  # RDP ActiveX 依赖 DLL
    └── config.json            # 连接配置（运行时生成，勿提交真实凭据）
```

## 编译与运行

环境要求：

- **64 位 Windows** + .NET Framework 4.7.2（Visual Studio 2019 及以上，或 .NET SDK + MSBuild）
- 程序编译目标为 **x64**
- SSH 终端依赖 **Microsoft Edge WebView2 Runtime**（Windows 10/11 通常已预装，未安装时按系统提示安装即可）

```bash
# 编译主程序（Release）
dotnet build LyRDM.Wpf/LyRDM.Wpf.csproj -c Release

# 输出目录
LyRDM.Wpf/bin/Release/net472/
```

编译后直接运行 `LyRDM.Wpf.exe`，无需安装。发布包 `LYRDM.zip` 已包含运行所需的全部依赖：

- `AxMSTSCLib.dll`、`MSTSCLib.dll`（RDP ActiveX）
- `Newtonsoft.Json.dll`、`Renci.SshNet.dll`（配置序列化与 SSH/SFTP）
- `Microsoft.Web.WebView2.Core.dll`、`Microsoft.Web.WebView2.Wpf.dll`、`Microsoft.Web.WebView2.WinForms.dll`、`WebView2Loader.dll`（WebView2 终端）
- `Assets/`（本地 xterm 终端页面）、`en-US/`（英文语言卫星程序集）

首次运行若提示 SmartScreen / "未知发布者"，属正常现象（程序未购买代码签名证书）。右键 exe → 属性 → 勾选"解除锁定"，或用 `Unblock-File` 解除即可。

## 配置说明

配置保存在程序目录 `config.json`，主要字段如下：

| 字段 | 说明 |
|------|------|
| `id` | 连接唯一标识（GUID） |
| `name` | 连接名称 |
| `protocol` | 协议：`rdp` 或 `ssh` |
| `address` | 地址，格式 `主机:端口`，如 `192.168.1.10:3389` 或 `127.0.0.1:22` |
| `un` | 用户名 |
| `pwd` | 密码 |
| `sshAuthType` | SSH 认证方式：`password` 或 `key` |
| `sshKeyPath` | SSH 私钥文件本地路径（`sshAuthType` 为 `key` 时使用） |
| `sshKeyPass` | SSH 私钥口令的 DPAPI 密文 Base64（不存明文） |
| `remark` | 备注 |
| `conectCheck` | 连接前是否二次确认 |
| `thumbnail` | 缩略图相对路径（连接后自动生成） |

> 注意：普通登录密码目前以明文保存在 `config.json`，私钥口令经 DPAPI 加密；请勿将含真实凭据的 `config.json` 提交到公开仓库。官方发布压缩包中**不包含** `config.json`，首次运行会自动生成空配置。

## 常见问题

**1. 连接时报错"发生身份验证错误。要求的函数不受支持"，甚至程序崩溃**

这是 CredSSP 加密 Oracle 修正策略不匹配导致的。程序启动时会自动检测本机的 `AllowEncryptionOracle` 值并提示，用户可选择自动设置为 2（需要管理员权限，会降低系统安全性，请自行判断）。

也可手动设置：

```
HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System\CredSSP\Parameters
新建 DWORD (32位) 值：AllowEncryptionOracle = 2
```

设置后需重启程序或重新登录生效。

**2. exe 无法启动或 SSH 终端黑屏**

检查 exe 同目录是否有 `AxMSTSCLib.dll`、`MSTSCLib.dll`、`Renci.SshNet.dll`、`WebView2Loader.dll` 及 `Assets` 文件夹（建议直接使用官方 Release 压缩包解压运行）。若 SSH 终端区域无法加载，请确认本机已安装 **Microsoft Edge WebView2 Runtime**。

**3. 连接 SSH 时提示指纹不一致 / 被拒绝**

这是 HostKey 安全保护在起作用，说明服务器当前公钥指纹与 `%LocalAppData%\LyRDM\known_hosts.json` 中保存的不一致。请先通过服务器控制台或带外方式核实公钥是否因重装系统、WSL 重建等原因变化，再决定是否“更新并继续”。若地址更换但服务器未重装，也可使用 `127.0.0.1:22` 连接本机 WSL。

**4. 远程桌面模糊 / 有灰边**

程序会按控件实际客户区物理像素设置远端分辨率，并保持 SmartSizing 接近 1:1。若仍模糊，检查是否处于多屏不同 DPI 场景，切换窗口位置后会自动校正。

## 许可

本项目为开源项目，可自由使用、修改和分发。

---

# English

# LyRDM · Remote Desktop & SSH Manager

> **Download & run**:
> - [Gitee Releases](https://gitee.com/super-pea-shooter/lyrdm/releases)
> - [GitHub Releases](https://github.com/chinglist/lyrdm/releases/latest)
>
> No installation required — extract `LYRDM.zip` and run `LyRDM.Wpf.exe` (**64-bit Windows** + .NET Framework 4.7.2 required; SSH terminal requires WebView2 Runtime).

A remote desktop (RDP) and SSH connection manager for Windows, built with **C# / WPF / .NET Framework 4.7.2**. Its core purpose is to solve the clutter of **managing too many connections**: put RDP and SSH into one card-based window with multi-tab sessions, one-click pop-out windows, and a built-in SFTP file panel.

Current version: **v2.1.0** (see Releases for full release notes).

## Features

### Remote Desktop (RDP)
- Create / edit / delete connections; search by name, address, remarks, or username
- Multi-tab sessions with pop-out windows and full-screen mode
- Automatic desktop thumbnails, cross-monitor / DPI resolution correction (SmartSizing close to 1:1)
- CredSSP `AllowEncryptionOracle` startup check and optional pre-connect confirmation

### SSH Terminal
- Multi-tab interactive terminal powered by **WebView2 + local xterm.js**, with Chinese display and IME input support
- Password and private-key authentication (encrypted Passphrase stored via Windows DPAPI)
- Automatic PTY resize on window resize
- **HostKey TOFU verification**: confirm on first connect, strict mismatch warning on fingerprint change (stored in `%LocalAppData%\LyRDM\known_hosts.json`)
- Simplified Chinese / English UI switching in Settings

### SFTP File Panel (inside SSH sessions)
- Directory browsing, multi-file upload / download with streaming chunks, progress reporting, and cancellation
- **Drag & drop upload / download**: drag remote files straight to the desktop or any Explorer folder; probe-based drop targeting writes directly to the destination folder with overwrite prompts / auto-rename
- **Remote edit & Open With**: download to a local temp folder, edit with Windows default app or Windows "Open With" dialog (Notepad, VS Code, etc.); pressing `Ctrl+S` triggers silent 2-second debounced upload back to the server
- **Full context menu**: Edit, Open With, Copy, Cut, Paste, Rename, Download, Refresh, Delete
  - Copy / paste is strictly limited to **the same server** (cross-server paste is rejected and clipboard kept)
  - In-server copy runs native `cp -a` on the host (preserving permissions and auto-avoiding name collisions); cut uses metadata rename — **no file data is transferred over the network**

## Project Structure

```
LyRDM.sln
├── LyRDM/                     # Early WinForms prototype, kept for reference
└── LyRDM.Wpf/                 # Main WPF app (net472, x64)
    ├── Views/                 # MainWindow, Session windows, Dialog windows
    ├── Controls/              # ConnectionCard, SftpPanel, SshTerminalControl
    ├── Config/                # ConfigManager, ConfigModel
    ├── Security/              # HostKeyManager, SecretProtector, CredSspHelper
    ├── Ssh/                   # SshClientFactory (SSH.NET)
    ├── Assets/                # Local xterm.js assets
    └── Resources/             # zh-CN / en-US string resources
```

## Build & Run

Requirements:
- **64-bit Windows** + .NET Framework 4.7.2 (Visual Studio 2019+, or .NET SDK + MSBuild)
- Target platform: **x64**
- **Microsoft Edge WebView2 Runtime** for the SSH terminal (preinstalled on most Windows 10/11 systems)

```bash
dotnet build LyRDM.Wpf/LyRDM.Wpf.csproj -c Release
# Output: LyRDM.Wpf/bin/Release/net472/
```

The official `LYRDM.zip` contains the exe and all required DLLs (`AxMSTSCLib.dll`, `MSTSCLib.dll`, `Newtonsoft.Json.dll`, `Renci.SshNet.dll`, `Microsoft.Web.WebView2.*.dll`, `WebView2Loader.dll`), `Assets/`, and `en-US/`. It does **not** include `config.json` — an empty one is created automatically on first launch.

If SmartScreen / "Unknown publisher" appears on first launch, right-click the exe → Properties → check **Unblock**, or run `Unblock-File`.

## Configuration Notes

Configuration is stored in `config.json` next to the exe (`un` = username, `pwd` = password, `protocol` = `rdp` or `ssh`, `sshAuthType` = `password` or `key`, `sshKeyPath` = private key path, `sshKeyPass` = DPAPI-encrypted passphrase). Plain passwords are currently stored unencrypted in `config.json`; do not commit real credentials to public repositories.

## License

This project is open source and free to use, modify, and distribute.

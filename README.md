# LyRDM · 远程桌面管理器

**简体中文** | [English](#english)

> **下载即用**：[最新版本 Releases](https://github.com/chinglist/lyrdm/releases/latest) ·
> 免安装，解压后运行 `LyRDM.Wpf.exe` 即可（需 .NET Framework 4.7.2）
>
> Gitee 镜像：[gitee.com/super-pea-shooter/lyrdm](https://gitee.com/super-pea-shooter/lyrdm)

一款 Windows 平台上的远程桌面连接管理器，基于 **C# / WPF / .NET Framework 4.7.2**。它不只是一个"连接远程桌面的工具"，核心解决的是**连接多了以后杂乱难管**的问题：把所有远程桌面收进一个窗口，卡片式总览、多标签会话、一键独立窗口，点鼠标就够了。

## 为什么不用 Windows 自带的 mstsc

`mstsc` 每开一个连接就是一个独立窗口，开十个就是桌面上十个窗口，来回切换很容易蒙。LyRDM 的思路是：

- **总览清晰**：所有连接以卡片形式展示，名称、地址、备注、缩略图一眼看全，不用猜哪个窗口是哪台机器。
- **多标签会话**：多个远程桌面在同一个窗口的标签页里切换，当前在哪个、开了哪些一目了然。
- **灵活显示**：想分屏就把会话弹成独立窗口，想大屏就全屏显示，鼠标点一下即可。
- **不用记地址**：新建一次，之后搜索、点击即连。

## 功能特性

- 连接的新建 / 编辑 / 删除，按名称、地址、备注、用户名搜索过滤
- 每个连接自动生成桌面缩略图，连接后回写并显示
- 多标签远程桌面会话，支持会话弹成独立窗口、全屏显示
- 连接前二次确认（可选，按连接单独设置）
- 跨屏 / DPI 变化时自动校正远端分辨率
- 配置自动保存在程序目录 `config.json`，损坏时自动备份
- 蓝白工作台风格界面，自绘无边框窗口

## 项目结构

```
LyRDM.sln
├── LyRDM/              # 早期 WinForms 原型（.NET Framework 4.7.2），保留供参考
├── LyRDM.Wpf/          # 主程序（当前维护版本）
│   ├── MainWindow.xaml / .cs        # 主窗口、连接卡片列表
│   ├── ConnectionCard.xaml / .cs    # 连接卡片
│   ├── RdpWindow.xaml / .cs         # 远程桌面会话（多标签）
│   ├── SessionPopoutWindow.xaml/.cs # 独立会话窗口
│   ├── EditConnectionWindow.xaml/.cs# 新建/编辑连接
│   ├── ConfigManager.cs / ConfigModel.cs
│   ├── Styles.xaml                  # 主题资源
│   ├── libs/                        # RDP ActiveX 依赖 DLL
│   └── config.json                  # 连接配置
```

## 编译与运行

环境要求：

- Windows + .NET Framework 4.7.2（Visual Studio 2019 及以上，或 .NET SDK + MSBuild）
- 32/64 位均可

```bash
# 编译主程序
dotnet build LyRDM.Wpf/LyRDM.Wpf.csproj -c Release

# 输出目录
LyRDM.Wpf/bin/Release/net472/
```

编译后直接运行 `LyRDM.Wpf.exe`，无需安装。确保以下 DLL 与 exe 在同一目录：

- `AxMSTSCLib.dll`
- `MSTSCLib.dll`
- `Newtonsoft.Json.dll`

首次运行若提示 SmartScreen / "未知发布者"，属正常现象（程序未购买代码签名证书）。右键 exe → 属性 → 勾选"解除锁定"，或用 `Unblock-File` 解除即可。

## 配置说明

配置保存在 `config.json`，字段如下：

| 字段 | 说明 |
|------|------|
| `id` | 连接唯一标识（GUID） |
| `name` | 连接名称 |
| `address` | 地址，格式 `主机:端口`，如 `192.168.1.10:3389` |
| `un` | 用户名 |
| `pwd` | 密码 |
| `remark` | 备注 |
| `conectCheck` | 连接前是否二次确认 |
| `thumbnail` | 缩略图相对路径（连接后自动生成） |

> 注意：密码以明文保存在 `config.json`，请勿将含真实凭据的配置文件提交到公开仓库。

## 常见问题

**1. 连接时报错"发生身份验证错误。要求的函数不受支持"，甚至程序崩溃**

这是 CredSSP 加密 Oracle 修正策略不匹配导致的。程序启动时会自动检测本机的 `AllowEncryptionOracle` 值并提示，用户可选择自动设置为 2（需要管理员权限，会降低系统安全性，请自行判断）。

也可手动设置：

```
HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System\CredSSP\Parameters
新建 DWORD (32位) 值：AllowEncryptionOracle = 2
```

设置后需重启程序或重新登录生效。

**2. exe 无法启动**

检查 exe 同目录是否有 `AxMSTSCLib.dll`、`MSTSCLib.dll`。若缺失，从 `LyRDM.Wpf/libs/` 复制到输出目录。

**3. 远程桌面模糊 / 有灰边**

程序会按控件实际客户区物理像素设置远端分辨率，并保持 SmartSizing 接近 1:1。若仍模糊，检查是否处于多屏不同 DPI 场景，切换窗口位置后会自动校正。

## 许可

本项目为开源项目，可自由使用、修改和分发。

---

# English

# LyRDM · Remote Desktop Manager

> **Download & run**: [Latest release](https://github.com/chinglist/lyrdm/releases/latest) —
> no installation required, just extract and run `LyRDM.Wpf.exe` (requires .NET Framework 4.7.2)

A remote desktop connection manager for Windows, built with **C# / WPF / .NET Framework 4.7.2**. It is more than a "tool to open an RDP connection" — its core purpose is to solve the clutter that comes with **managing too many connections**: put every remote desktop into one window with a card-based overview, multi-tab sessions, and one-click pop-out windows. A few mouse clicks are all it takes.

## Why not use the built-in mstsc?

Every `mstsc` connection opens as its own window — open ten connections and you get ten windows on your desktop, making it easy to lose track when switching back and forth. LyRDM takes a different approach:

- **Clear overview**: All connections are shown as cards with name, address, remarks, and thumbnail at a glance — no guessing which window belongs to which machine.
- **Multi-tab sessions**: Switch between multiple remote desktops in tabs within a single window, so you always know where you are and what is open.
- **Flexible display**: Pop a session out into its own window for split-screen work, or go full screen for a larger view — one click each.
- **No need to memorize addresses**: Add a connection once, then just search and click to connect.

## Features

- Create / edit / delete connections; search and filter by name, address, remarks, or username
- Automatic desktop thumbnails generated after connecting and shown on the card
- Multi-tab RDP sessions with pop-out windows and full-screen mode
- Optional confirmation prompt before connecting (configurable per connection)
- Automatic remote resolution correction across monitors / DPI changes
- Configuration saved automatically to `config.json` in the program directory, with automatic backup on corruption
- Blue-and-white workbench-style UI with custom borderless windows

## Project Structure

```
LyRDM.sln
├── LyRDM/              # Early WinForms prototype (.NET Framework 4.7.2), kept for reference
├── LyRDM.Wpf/          # Main application (current maintained version)
│   ├── MainWindow.xaml / .cs        # Main window, connection card list
│   ├── ConnectionCard.xaml / .cs    # Connection card
│   ├── RdpWindow.xaml / .cs         # RDP session (multi-tab)
│   ├── SessionPopoutWindow.xaml/.cs # Detached session window
│   ├── EditConnectionWindow.xaml/.cs# Create / edit connection
│   ├── ConfigManager.cs / ConfigModel.cs
│   ├── Styles.xaml                  # Theme resources
│   ├── libs/                        # RDP ActiveX dependency DLLs
│   └── config.json                  # Connection configuration
```

## Build & Run

Requirements:

- Windows + .NET Framework 4.7.2 (Visual Studio 2019 or later, or .NET SDK + MSBuild)
- 32-bit or 64-bit

```bash
# Build the main application
dotnet build LyRDM.Wpf/LyRDM.Wpf.csproj -c Release

# Output directory
LyRDM.Wpf/bin/Release/net472/
```

After building, run `LyRDM.Wpf.exe` directly — no installation required. Make sure the following DLLs are in the same directory as the exe:

- `AxMSTSCLib.dll`
- `MSTSCLib.dll`
- `Newtonsoft.Json.dll`

If Windows SmartScreen / "Unknown publisher" appears on first launch, that is expected (the app has no code-signing certificate). Right-click the exe → Properties → check "Unblock", or run `Unblock-File`.

## Configuration

Configuration is stored in `config.json`:

| Field | Description |
|-------|-------------|
| `id` | Unique connection ID (GUID) |
| `name` | Connection name |
| `address` | Address in `host:port` format, e.g. `192.168.1.10:3389` |
| `un` | Username |
| `pwd` | Password |
| `remark` | Remarks |
| `conectCheck` | Whether to ask for confirmation before connecting |
| `thumbnail` | Relative path to the thumbnail (generated automatically after connecting) |

> Note: Passwords are stored in plain text in `config.json`. Do not commit configuration files containing real credentials to public repositories.

## FAQ

**1. Connecting fails with "An authentication error has occurred. The function requested is not supported", or the app crashes**

This is caused by a mismatch in the CredSSP Encryption Oracle Remediation policy. On startup, the app detects the local `AllowEncryptionOracle` value and prompts you; you may choose to set it to 2 automatically (requires administrator rights and lowers system security — use your own judgment).

You can also set it manually:

```
HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System\CredSSP\Parameters
Create DWORD (32-bit) value: AllowEncryptionOracle = 2
```

Restart the app or sign in again for the change to take effect.

**2. The exe fails to start**

Check that `AxMSTSCLib.dll` and `MSTSCLib.dll` are next to the exe. If missing, copy them from `LyRDM.Wpf/libs/` to the output directory.

**3. The remote desktop looks blurry / has gray borders**

The app sets the remote resolution according to the actual physical pixels of the control's client area and keeps SmartSizing close to 1:1. If it is still blurry, check whether you are in a multi-monitor setup with different DPI settings; moving the window to another monitor triggers automatic correction.

## License

This project is open source and free to use, modify, and distribute.
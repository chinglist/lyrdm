# LyRDM · 远程桌面管理器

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
├── LyRDM/              # 早期 WinForms 原型，保留供参考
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
└── LyRDM.ThemeDemo/    # 主题预览工程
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

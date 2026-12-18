<p align="center"><img src="docs/kite.png" width="86" alt="纸鸢快传图标"></p>
<h1 align="center">纸鸢快传 · LanKite</h1>
<p align="center">同一个局域网，勾选收件人，拖一次就能发给大家。</p>
<p align="center"><b>Windows 10 / 11</b>　·　安装版与便携版　·　无账号　·　MIT</p>
<p align="center"><b><a href="https://github.com/Zenchronix/LanKite/releases/download/v1.0.2/LanKite-1.0.2-Setup.msi">下载 Windows 安装包</a></b>　·　<a href="https://github.com/Zenchronix/LanKite/releases/download/v1.0.2/LanKite-1.0.2-Windows.zip">免安装 ZIP</a>　·　<a href="https://github.com/Zenchronix/LanKite/releases/latest">发布说明与校验文件</a></p>
<p align="center"><a href="README.en.md">English</a>　·　<a href="#第一次使用">第一次使用</a>　·　<a href="#找不到对方">连接帮助</a>　·　<a href="#构建与测试">从源码构建</a></p>

![纸鸢快传多选与独立传输进度，示例数据](docs/multicast.png)

开会前要把课件发给五个人？让大家打开纸鸢快传，勾选名字，拖入文件，核对名单后点「群发给 5 台」。每个人独立决定是否接收。有人暂时离线，稍后单独重试即可。

- **临时分享**　无需添加好友。接收方可以接收、拒绝或屏蔽陌生设备。
- **多人传输**　支持多人向同一台电脑发起请求，也可一对多发送。每个目标单独显示进度、取消和重试。最多并行发送 4 份，其余排队。
- **常用设备**　核对两端配对码后，可以单独为自己的电脑开启文件自动接收。文字和剪贴板截图仍需确认。
- **本地收发**　应用直接连接局域网中的设备，支持文件、文件夹、文字与截图。无需互联网或中转服务器。

## 第一次使用

1. 每台电脑都需要运行 Windows 10 或 11，安装 .NET Framework 4.8 或更新的 4.x 版本。
2. 下载 [Windows 安装包](https://github.com/Zenchronix/LanKite/releases/download/v1.0.2/LanKite-1.0.2-Setup.msi)，安装后从开始菜单打开「纸鸢快传」。安装程序仅为当前用户安装。也可下载 [免安装 ZIP](https://github.com/Zenchronix/LanKite/releases/download/v1.0.2/LanKite-1.0.2-Windows.zip)，全部解压到固定目录后双击 `LanKite.exe`。
3. 两种版本均未进行 Windows 代码签名。请从项目 [Releases](https://github.com/Zenchronix/LanKite/releases/latest) 下载并用同名 `.sha256` 文件核对校验值。
4. 确认昵称和接收文件夹，点「开始使用」。开启「附近可见」会向局域网广播昵称和设备指纹，关闭则暂停收发。需要检查程序位置或网络权限时，点「查看帮助」。
5. 其他人也打开「附近可见」，在左侧勾选设备，拖入文件，核对收件人后发送。未配对时可通过对方「设置」中的指纹片段辅助确认。重要文件请先配对。

<details>
<summary>查看首次引导和连接帮助</summary>

<img src="docs/welcome.png" width="510" alt="设置昵称、接收文件夹和附近可见性">
<img src="docs/connection.png" width="510" alt="查看网络和程序位置建议">

</details>

## 日常操作

| 想做什么 | 操作 |
| --- | --- |
| 临时发给一个人 | 直接拖到左侧对应设备，仅发给该设备 |
| 发给多个人 | 勾选多台或全选，把文件拖入中央区域，核对名单后群发 |
| 先选文件再选人 | 拖到中央暂存，勾选收件人，点击中央区域继续。Esc 可移除 |
| 发文字、截图或文件 | Ctrl + V 粘贴，Ctrl + N 写文字，Ctrl + O 选文件 |
| 找到接收的文件 | 点「查看位置」在资源管理器中选中刚收到的文件或文件夹。主窗口右上角和托盘菜单都能打开接收文件夹 |
| 只让自己的设备接收 | 先通过「配对与管理」核对双方 8 位数字，再在接收端「设置」中按设备开启文件自动接收 |
| 暂时不让别人发现 | 在右上角选择「仅已配对」或「暂停收发」。后者停止新请求，已开始的传输继续 |
| 后台运行 | 点 × 隐藏到系统托盘。单击图标恢复，右击可完全退出 |

接收文件保存到本机，重名时自动改名。文字和传输记录只在本次会话中保留，退出前请复制需要保留的文字。更新程序时先从托盘退出，然后在原路径替换程序。

## 找不到对方

1. 确认所有电脑接入同一个可以互访的 IPv4 子网。Wi-Fi 和网线可以混用。访客网络、企业策略或无线客户端隔离可能阻止连接。
2. 在欢迎页点「查看帮助」或在主窗口点「使用帮助」，查看当前网络类型及专用网络应用规则。检测结果仅供参考，不能证明网络一定可达。软件不改动系统网络或防火墙设置。
3. 只在信任的网络上使用专用配置。若曾拒绝防火墙提示，打开「Windows 安全中心 → 防火墙和网络保护 → 允许应用通过防火墙 → 更改设置」。确认程序路径后，仅勾选「专用」。没有权限时请联系管理员。不要关闭防火墙或将公用热点标成专用网络。[微软网络设置说明](https://support.microsoft.com/en-us/windows/experience/connectivity-networking/essential-network-settings-and-tasks-in-windows) · [允许应用通过防火墙的说明](https://support.microsoft.com/en-us/windows/security/firewall/risks-of-allowing-apps-through-windows-firewall)
4. 双方先切换到「附近可见」并刷新。广播不可用时，点「通过 IP 连接」输入对方窗口左下角的完整地址。双方都使用「仅已配对」时需要手动连接。
5. 自动发现使用 UDP 48761 / 48762，传输默认使用 TCP 48761，冲突时切换到空闲端口。若地址中有冒号和端口号，复制时请一并保留。请勿将端口映射到公网。

## 隐私与限制

- 首次启动会在 `%LOCALAPPDATA%\LanKite` 创建独立设备身份，私钥由当前 Windows 用户的 DPAPI 保护。不要将配置目录或设备凭据分享给别人。
- 临时设备的昵称和发现信息没有身份保证。配对时须通过可信方式比较数字。传输使用双向 TLS 1.2，文件逐个校验 SHA-256。详情见 [SECURITY.md](SECURITY.md)。
- 本版面向中文 Windows 用户，不支持跨公网中转、移动端、断点续传或后台自动更新。传输失败后重试会重新发送，请先检查对方是否已保存。
- 单次最多 20,000 项、64 层目录。文字最多 4 MiB，剪贴板图片最多 64 MiB。部分云文件、符号链接和目录联接不支持。大文件受磁盘空间和 Windows 路径长度限制。

## 构建与测试

在 Windows 上用 PowerShell 7 的 STA 模式运行。使用系统 .NET Framework 编译器与 WPF，无第三方 NuGet 依赖。

```powershell
pwsh -NoProfile -STA -File .\build.ps1 -Test -Package
```

- `bin\LanKite.exe` 为单文件程序，`bin\LanKite-1.0.2-Windows.zip` 是用户下载包，同目录有 SHA-256 校验文件。
- 如需生成当前用户安装包，请将 [WiX Toolset 3.14.1](https://github.com/wixtoolset/wix3/releases/tag/wix3141rtm) 的 `wix314-binaries.zip` 解压到工具目录，执行 `pwsh -NoProfile -STA -File .\build-msi.ps1 -WixBin C:\Tools\wix`。将工具路径换为实际目录。安装包和校验文件也生成在 `bin` 下。
- `-Test` 使用隔离的临时设备身份与回环地址，覆盖并发接收、配对权限、路径校验、冲突端口、首次引导、五目标群发、拒收及单独重试。界面预览使用演示数据。
- 发版前建议用至少三台真实电脑测试自动发现、跨网卡连接、防火墙提示、群发与大文件。可在 [测试清单](docs/testing.md) 逐项核对。

## 参与项目

界面在 `src/Main.xaml`、`Welcome.xaml`、`App.cs`、`Actions.cs`、`Dialogs.cs` 和 `Guide.cs`。设备发现、配对及会话在 `Network.cs`，文件校验与保存逻辑在 `Model.cs` 和 `Transfer.cs`。欢迎提交带复现步骤的 Issue 或附测试的改进。请先遮挡截图中的个人信息。

[MIT 许可证](LICENSE)

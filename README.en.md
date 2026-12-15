# LanKite · 纸鸢快传

Send files to one person or a group on the same local network. LanKite is a Windows app with a Simplified Chinese interface. No account or cloud relay is required.

![A group transfer with separate progress for each recipient](docs/multicast.png)

**[Windows installer](https://github.com/Zenchronix/LanKite/releases/download/v1.0.1/LanKite-1.0.1-Setup.msi)** · [Portable ZIP](https://github.com/Zenchronix/LanKite/releases/download/v1.0.1/LanKite-1.0.1-Windows.zip) · [Release notes and checksums](https://github.com/Zenchronix/LanKite/releases/latest)

## Quick start

1. On each Windows 10/11 PC with .NET Framework 4.8, install the MSI for the current user and open LanKite from the Start menu, or extract the portable ZIP to a stable folder and run **LanKite.exe**. Both packages are unsigned. Check the matching SHA-256 file on the release page.
2. Choose a nickname and a writable inbox. Turn off **附近可见** to start paused, or leave it on and click **开始使用** to enable discovery. **查看帮助** opens network and folder guidance without losing your edits. Use a trusted private network. Allow only the correct app on the Private firewall profile. Keep the firewall enabled.
3. Select recipients on the left and drag files into the center. Confirm the list before sending. Dropping on a single recipient sends only to that device.
4. **接收** accepts an offer, **拒绝** declines it, and **重试** retries just one transfer. Use **接收文件夹** to open the inbox.

**附近可见** broadcasts a name and device fingerprint on the local network. For sensitive transfers, use **配对与管理** and compare the eight digits on both screens. File auto-accept is opt-in per paired device. **仅已配对** stops broadcasts and restricts connections to paired devices. **暂停收发** pauses new requests. Use **通过 IP 连接** with the exact address shown on the other PC if discovery fails.

## Build

Run `pwsh -NoProfile -STA -File .\build.ps1 -Test -Package` on Windows. The script uses the .NET Framework C# compiler, WPF, and local test fixtures. Packages and SHA-256 checksums are written to `bin`. See [testing](docs/testing.md) and [security](SECURITY.md).

Licensed under [MIT](LICENSE).

For a per-user MSI, extract the [WiX Toolset 3.14.1 binaries](https://github.com/wixtoolset/wix3/releases/tag/wix3141rtm) and run `pwsh -NoProfile -STA -File .\build-msi.ps1 -WixBin C:\Tools\wix` with the actual tool directory.

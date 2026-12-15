# LanKite · 纸鸢快传

Send files to one person or a group on the same local network. LanKite is a portable Windows app with a Simplified Chinese interface. No account or cloud relay is required.

![A group transfer with separate progress for each recipient](docs/multicast.png)

**[Download for Windows · v1.0.1](https://github.com/Zenchronix/LanKite/releases/download/v1.0.1/LanKite-1.0.1-Windows.zip)** · [Latest release](https://github.com/Zenchronix/LanKite/releases/latest) · [SHA-256](https://github.com/Zenchronix/LanKite/releases/download/v1.0.1/LanKite-1.0.1-Windows.zip.sha256)

## Quick start

1. Use the Windows ZIP from a trusted release or build from source. Extract to a stable folder, then run **LanKite.exe** on each Windows 10/11 PC with .NET Framework 4.8.
2. Choose a nickname and a writable inbox. Turn off **附近可见** to start paused, or leave it on and click **开始使用** to enable discovery. **查看帮助** opens network and folder guidance without losing your edits. Use a trusted private network. Allow only the correct app on the Private firewall profile. Keep the firewall enabled.
3. Select recipients on the left and drag files into the center. Confirm the list before sending. Dropping on a single recipient sends only to that device.
4. **接收** accepts an offer, **拒绝** declines it, and **重试** retries just one transfer. Use **接收文件夹** to open the inbox.

**附近可见** broadcasts a name and device fingerprint on the local network. For sensitive transfers, use **配对与管理** and compare the eight digits on both screens. File auto-accept is opt-in per paired device. **仅已配对** stops broadcasts and restricts connections to paired devices. **暂停收发** pauses new requests. Use **通过 IP 连接** with the exact address shown on the other PC if discovery fails.

## Build

Run `pwsh -NoProfile -STA -File .\build.ps1 -Test -Package` on Windows. The script uses the .NET Framework C# compiler, WPF, and local test fixtures. Packages and SHA-256 checksums are written to `bin`. See [testing](docs/testing.md) and [security](SECURITY.md).

Licensed under [MIT](LICENSE).

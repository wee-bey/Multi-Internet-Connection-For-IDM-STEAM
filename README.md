# DualLink

**Use Ethernet and Wi-Fi together for compatible downloads on Windows.**

DualLink is a small, portable Windows app that spreads separate download connections across selected Ethernet and Wi-Fi adapters. It includes **Setup now** to configure Internet Download Manager (IDM) and Steam, plus **Restore settings** to put back the settings saved before setup.

No external bonding server, subscription, network driver, or Windows-wide proxy configuration is required.

**[Download DualLink 1.1.0 for Windows](https://github.com/wee-bey/Multi-Internet-Connection-For-IDM-STEAM/releases/download/v1.1.0/DualLink-Portable.zip)** · [Release details](https://github.com/wee-bey/Multi-Internet-Connection-For-IDM-STEAM/releases/tag/v1.1.0)

> This is a working prototype. IDM downloads and a Steam game download have used both connections in local tests. Steam compatibility is experimental, and a particular speed improvement is not guaranteed.

## What it can do

- Select active Ethernet and Wi-Fi adapters and view traffic on each connection.
- Distribute new download connections across selected adapters, favoring the one with the fewest in progress.
- Configure installed IDM and Steam using **Setup now**.
- Save previous settings on the receiving PC and restore them later.
- Switch to one selected adapter for sites that reject downloads from multiple public IP addresses.
- Keep HTTPS encrypted end to end through a local proxy tunnel.

DualLink distributes **connections**, rather than splitting the packets of one connection across multiple services. Multi-part downloads can use both services; a single connection still uses one adapter. Connecting Ethernet and Wi-Fi to the same internet service usually does not add internet capacity.

## Requirements

- Windows 10 or Windows 11 with .NET Framework 4.8.
- Two or more working IPv4 internet connections for a potential combined-speed benefit, ideally from separate internet services.
- IDM and/or Steam already installed. DualLink does not install either app.
- Administrator approval if Steam's installation folder requires it.

## Get started

1. Download **DualLink-Portable.zip** from the release link above and extract it.
2. Connect your Ethernet and Wi-Fi services.
3. Exit IDM and Steam, including their icons near the Windows clock.
4. Open **DualLink.exe** and leave the adapters you want to use checked.
5. Click **Setup now**. If Windows requests administrator approval for the Steam settings, approve it to finish that part of setup.
6. Reopen IDM or Steam and start a download.

**Keep DualLink open while the configured apps use it.** You can minimize its window. It does not start automatically with Windows.

Setup skips apps it cannot find and does not forcibly stop downloads. Already configured apps are left as they are and do not need to close for a repeated setup. If an installed app is not detected, open that app once, exit it, and try again.

## Settings that setup changes

| App | Changes |
| --- | --- |
| IDM | Manual HTTP and HTTPS proxy at `127.0.0.1:17891`; HTTP/HTTPS proxy enabled; FTP proxy and SOCKS disabled; proxy bypass exceptions cleared; maximum download connections set to 32. |
| Steam | Native HTTP proxy set to `http://127.0.0.1`, port `17891`, with local connections excluded. |

Steam's setting also affects its Store and other online features. Settings apply after reopening the app. The Steam file operation requests elevation only when needed; IDM settings stay with the Windows user who opened DualLink.

## Restore normal use

Exit IDM and Steam, then click **Restore settings** before closing DualLink. This restores the settings saved before setup. Repeating setup does not replace the original backup.

Backups stay on the PC where setup ran:

- IDM: `%LOCALAPPDATA%\DualLink\idm-before-setup.xml`
- Steam: `<Steam installation>\config\proxyconfig.duallink-backup.xml`

Restore stops if it detects later manual edits that would be overwritten. Its message points to the backup. An app already configured for DualLink is left unchanged without creating a new backup; the restore button is disabled when there are no saved settings.

To turn off the proxy manually:

- **IDM:** Options → Proxy / Socks → **No proxy/socks** → OK.
- **Steam:** Big Picture → Settings → Internet → HTTP Proxy → Configure → turn **Enable HTTP Proxy** off, save, and restart Steam.

If you previously used a different proxy, restore that configuration instead of selecting a direct connection.

## Compatibility and limitations

| Feature | Status |
| --- | --- |
| IDM segmented HTTP/HTTPS downloads | Tested locally through both internet connections. |
| Steam game downloads | Experimental; tested locally using Steam's native HTTP proxy. Some HTTP content servers failed while HTTPS servers worked. |
| Other download apps | May work if they support a manual HTTP proxy and multiple connections; not validated. |
| Xbox / Microsoft Store downloads | Not supported by automatic setup. |
| FTP, SOCKS, UDP/QUIC, non-web ports | Not supported. |
| One connection using both line speeds | Not supported. |
| Automatic recovery of an interrupted transfer | Depends on the downloading app reconnecting. |

The proxy supports HTTP GET/HEAD downloads and HTTPS CONNECT tunnels on ports 80 and 443, using IPv4 and system DNS. It listens only on `127.0.0.1:17891` on the same PC. It does not intercept Windows-wide traffic, install certificates, or change routes.

Performance depends on server limits, individual link speeds, download segmentation, and whether the destination accepts requests from different public IPs. Steam or IDM updates may change compatibility. The app is unsigned.

## Troubleshooting

**Downloads stop after closing DualLink:** reopen DualLink, or restore/disable the target app's proxy setting.

**Only one adapter is busy:** the app or server may be using too few connections. Try a segmented IDM download. New connections use the current selection; existing connections retain their original adapter.

**A site rejects the download:** pause it, select one adapter, then resume. Unchecking **Combine selected connections** uses the first checked adapter.

**An adapter is connected but has no internet:** new connections move to another selected adapter after 1.5 seconds. After two failures in a row for the same server, that adapter is skipped for up to 30 seconds and then tried again.

**An adapter disappears or its address changes:** restart DualLink to refresh adapter detection.

**The local proxy cannot start:** close another copy of DualLink or check whether another program uses port 17891.

**Steam setup asks for permission or reports an error:** exit Steam completely and retry. If the administrator request was declined, that part of setup remains incomplete.

## Build from source

The app uses C# and Windows Forms with the Windows .NET Framework libraries. No NuGet packages or separate .NET SDK are needed.

From PowerShell in this repository:

```powershell
.\Build.ps1
```

The executable is written to `build\DualLink.exe`. Alternatively, use the Framework compiler directly:

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ /target:winexe /out:DualLink.exe /win32manifest:DualLink.manifest /r:System.Windows.Forms.dll /r:System.Drawing.dll DualLink.cs
```

Use the `Framework` folder instead of `Framework64` on 32-bit Windows. Include the supplied manifest so protected file writes are not silently redirected by Windows.

## Validation

Run the isolated setup/restore and proxy checks with:

```powershell
.\Build.ps1 -Check
```

The check creates and removes a temporary registry key under `HKCU\Software\DualLink\SelfTest-*` and leaves scratch files inside `build\setup-checks-*`. It does not change the real IDM or Steam settings. The proxy checks use only this PC's loopback addresses.

Local validation for version 1.1:

- 27 setup/restore checks passed: repeat setup, original registry types, missing values/files, exact Steam file restoration, later manual edits, invalid backups, write failures, and running-app checks.
- HTTP and HTTPS reached the internet through two distinct public IP addresses.
- Four parallel ranges assembled into exactly the same 2 MiB file as a reference download.
- An actual 21.7 MiB IDM download used both adapters and matched its publisher's checksum.
- A Steam game download transferred more than 111 MB through the proxy; both adapters received data simultaneously.

These checks are functional validation on one PC, not a controlled speed benchmark. The protected Steam/UAC path has not been validated on another PC.

Report problems through [GitHub Issues](https://github.com/wee-bey/Multi-Internet-Connection-For-IDM-STEAM/issues), including the app version, Windows version, target download app, and steps to reproduce. Remove personal addresses or account information from logs before posting.

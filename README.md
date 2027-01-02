# FreeW3 Browser

*Free privacy browser for Windows, from Basic to Pro.*

**FreeW3 stands for a free World Wide Web. No crypto, no wallet, no token.**

FreeW3 is a free privacy browser for Windows 10 and 11, built on Microsoft Edge WebView2. In **Basic** it is a calm, simple browser. In **Pro** you see and decide what goes over the network.

> **This is a hobby project in beta.** Nobody has independently reviewed its security. Do not keep anything in it that you have no other copy of, and do not rely on it if your safety depends on it.

## Download
Get the MSI from [Releases](https://github.com/enasnimai/FreeW3/releases). Windows 64-bit only.

**Windows may warn you.** The installer has no certificate that Windows knows yet, so you can see "Windows protected your PC" with an unknown publisher. If you downloaded it from the link above, choose **More info**, then **Run anyway**. Later updates are checked by FreeW3 itself against its own signature.

**This repository is the only official source.** [TRADEMARK.md](TRADEMARK.md) explains how to check that your copy is genuine.

## What it does
- **Ad blocker**, protection against trackers and third-party cookies, and a private mode
- **VPN for this browser only**, with WireGuard or a proxy. If it drops, traffic stops. You can start it with clean cookies
- **VPN windows:** another VPN in its own window, with its own engine and cookies, also per favorite or folder
- **Encrypted DNS** for when the VPN is off, with the service you choose
- **Gatekeeper** that shows which servers the closed browser engine contacts by itself, and lets you block them
- **Firewall** per site, type and port, which keeps websites away from your home network
- **Translates pages on your own PC**; the text goes nowhere
- **Downloads encrypted straight away** and a **lock** with password, USB key and recovery code
- **Password vault** and **encrypted backups**, also to your Synology NAS, Nextcloud or WebDAV server, or to your Google Drive (OneDrive is planned)
- **Fingerprint protection** and permissions per site
- **The AI you choose, or none:** Claude, ChatGPT, Gemini, Copilot, Mistral, Grok or one at your own address, with a limit per month. FreeW3 prepares a question; only you send it
- **18 network tools**, an **SSH terminal**, a pdf editor, torrents and IRC
- **Checks programs** before you trust them, without starting them
- **Favorites** that you can tidy up and sync with your own Nextcloud
- Edits photos, with layers and Photoshop files in the built-in miniPaint, shows archives and 3D models, and edits Word and Excel files in a tab
- **Player** for almost every film and song, with recording, own subtitles and an equalizer
- ZetaOffice, VLC, Tor Browser and LibreOffice are optional: choose them in the installer or add them later. They stay in the folder of FreeW3; nothing is installed in Windows
- **Updates itself** after you say yes; every version is checked against a signature
- **Help** that explains every part (F1)

[CHANGELOG.md](CHANGELOG.md) lists what changed in each version.

## Limitations
- The engine is Microsoft's. It uses SmartScreen to ask whether addresses are dangerous; you can turn that off. FreeW3 passes the connections of the engine through its own gatekeeper, so you can see and block the servers it talks to, but nobody outside Microsoft can check what happens inside. According to Microsoft, an app cannot turn off all diagnostic data of WebView2.
- WebRTC (video calls) and Microsoft's installer do not pass through the gatekeeper.
- FreeW3 does not make you anonymous. The fingerprint protection makes recognizing you harder, not impossible. For anonymity, use Tor Browser.
- The firewall does not see every connection: WebSockets to other sites and traffic from some background scripts are missing.
- Your virus scanner checks downloads up to 64 MB in memory, but cannot look into the encrypted files later. No check proves that a file is safe.
- Nothing protects you on a PC that is already infected while FreeW3 is open.
- Without a VPN, your internet provider sees which servers you connect to, also with encrypted DNS. The DNS service you choose sees the names you look up.
- What you ask an AI goes to that service, including the text of the page you ask about.

## Found a bug or a vulnerability?
Report a bug in [Issues](../../issues). Want to help? See [CONTRIBUTING.md](CONTRIBUTING.md). Do not include passwords, addresses or log files with personal data. Please do not report a vulnerability in public; see [SECURITY.md](SECURITY.md).

## Building it yourself
You need Windows, the .NET 10 SDK and, for the MSI, WiX Toolset 5.0.2 with WixToolset.UI.wixext 5.0.2.

```powershell
dotnet run --project .\TransparentBrowser.Tests\TransparentBrowser.Tests.csproj   # tests
dotnet run --project .\TransparentBrowser\TransparentBrowser.csproj               # run
```

Every change on `main` runs the tests and builds the MSI with GitHub Actions. On branches starting with `test/`, a script operates the real program on Windows. The folders are still called TransparentBrowser, after the old name of the project. Comments in the source code are in Dutch.

## License
FreeW3 is licensed under the [GNU General Public License v3.0](LICENSE). The licenses of the components used are in [THIRD-PARTY-LICENSES.txt](THIRD-PARTY-LICENSES.txt), and the versions of what is included in the source in [vendor-versions.json](vendor-versions.json). The name and logo are not covered by that license: a modified version must use a different name and icon, see [TRADEMARK.md](TRADEMARK.md). FreeW3 is not affiliated with Microsoft or with any of the AI services.

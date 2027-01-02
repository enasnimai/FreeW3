# Changelog

## 0.29.0
- **A window with another VPN**, next to your normal one. Click the VPN button, VPN windows, and add a WireGuard file or a proxy. Each window has its own engine and its own cookies, and everything in it goes only through that VPN, downloads too. When you close it, everything in it is erased; downloads and favorites go to your main window. At most three at once, unless you allow more.
- **A VPN per favorite or folder:** in Manage favorites you choose which VPN a favorite opens with. If that VPN is no longer in FreeW3, the page does not open, instead of opening over your normal connection. Right-click a link to open it in a VPN window.
- **Sleeping tabs:** a tab you did not look at for an hour goes to sleep and uses less memory. The page stays as you left it, also a form you were filling in. Tabs with sound, a download or access to your camera or microphone stay awake. Right-click a tab to keep a site awake; change the time in Settings.
- **What FreeW3 does on this site**, in plain words, with one click on the button before the address: encrypted or not, blocked ads and trackers, the firewall, cookies of other companies and more.
- The Lock button now says what it does: it hides FreeW3. Cookies and sign-ins on disk are only encrypted when you close FreeW3.

## 0.28.0
- **Encrypted DNS** without a VPN: choose Quad9, Mullvad, AdGuard, Cloudflare or your own address in Settings, Security. Your internet provider then no longer sees which names you look up. It is off until you choose one. If the service does not answer, FreeW3 says so and never falls back by itself. Names on your home network stay there.
- **Clean cookies with the VPN:** when you turn the VPN on, FreeW3 asks whether to start with clean cookies, so that a site cannot recognize you from before. Sites that you protected in Cookies keep their cookies. You can choose a fixed answer in VPN settings.
- **Only English as your language while the VPN is on**, if you want. You find it in VPN settings.
- **Websites no longer see your exact versions** of Edge and Windows, only which Edge, and Windows 10 or 11.
- **Print** keeps a pdf in FreeW3: Ctrl+P asks whether you want paper or a pdf in Files. A print button on a website now shows the printers of Windows. Microsoft Print to PDF in that list still puts a readable file on your PC.
- **Firewall** has three parts instead of one long page, and the search boxes show what they are for. Thanks to djrien-ai.
- The User-Agent is no longer in Settings, only in about:config. Filling it in makes you easier to recognize. The download folder only shows if downloads go to your PC.

## 0.27.2
- **Save as on a page** now asks how, in a window of FreeW3: pdf, web page (one html file with the pictures in it), a picture of the whole page, or text only. It stays encrypted in Files, and you can open it straight away.
- **Save image as** and **Save link as** go to Files without a Windows window. In 0.27.1, saving an image could save the whole page instead.

## 0.27.1
- **The installer asks which AI FreeW3 may use**, on a new installation. None is the choice until you pick another one, and you can turn on an AI later in Settings. An update changes nothing in what you chose.
- **Save as on a page** (right-click) saved to your PC, even with "Keep downloads in FreeW3" on. The page now goes encrypted to Files, as a pdf that you can open in FreeW3.
- **Hidden Pro panel:** the bar on the right that brings it back is now clear to see, with a coloured edge and the text Show Pro panel.

## 0.27.0
- **Engine traffic, strictness:** choose how much FreeW3 blocks of what Microsoft's engine does by itself: Normal, Strict or Only what is needed. Engine updates and withdrawn certificates always stay open.
- **ZetaOffice has its own address** inside FreeW3. It cannot reach other documents you have open.
- An unexpected error in one button no longer closes FreeW3 with everything you have open. If it keeps going wrong, FreeW3 still stops.
- **Messages and questions** now look like FreeW3 instead of old Windows. If the lock closes while a question or window is open, it disappears too, and comes back after unlocking.
- **Calmer bars:** a button that is on now has a coloured icon and edge instead of a full colour. Full colour is only for something that needs you, such as an update.
- **Settings in categories**, with a search box (Ctrl+F). The settings themselves have not changed.
- **Update question at every start and unlock.** FreeW3 did not look again within ten minutes, waited for the whole download before asking, and did not try again when the VPN connected later.
- **The AI you choose:** Claude, ChatGPT, Gemini, Copilot, Mistral, Grok, an AI at your own address such as Ollama, or none. Through the website with your own account, or with a key and the answer in FreeW3 itself. You can choose another AI per task, and set a limit per month in questions, euro or both. FreeW3 still only prepares a question; you send it.
- **Layers and more for photos:** a button in the photo editor opens miniPaint inside FreeW3, with layers, masks, selections, brushes, a healing brush and many effects. It opens and saves Photoshop files, has no internet access, and leaves your original as it was.
- **Traffic:** a blocked line now has a red label BLOCKED in front, also for what the engine does by itself. Before, those looked the same as allowed ones.
- **Hide the Pro panel:** next to Detach there is now a button Hide. Pro stays on and keeps recording; a narrow bar on the right brings the panel back.
- **Synology NAS** in Connections, for your encrypted backups, with the steps for your NAS. A NAS or Nextcloud on your home network is now reached directly, also with the VPN on. If it uses its own certificate, FreeW3 shows it, asks you once, and then refuses any other.
- **First start:** FreeW3 opens the start page, and a small window in the corner shows the progress of the extra programs you chose in the installer. Before, it jumped to the Components tab.
- **Tor Browser** only appears in the Toolbox and the menus once you have added it. You find it in Components.
- **A connection you disconnected could come back** after a restart, because an old second copy stayed on your PC. That copy is now erased at the first start. If you disconnected a Nextcloud or WebDAV server before, look under Settings, Backup, Connections.
- Operations on the engine now wait for one another, and closing no longer hangs when the engine does not answer. Thanks to djrien-ai.

## 0.26.1
- **Torrents and the VPN, important:** requests to http and https trackers went around the VPN and showed the tracker your real IP address. They now go through the VPN, like everything else. If you used torrents with the VPN on, update now.
- **Torrents find people through the VPN.** DHT and udp trackers now work through a WireGuard VPN, so a magnet link alone is enough. The free servers of Proton VPN block torrents; FreeW3 now tells you.
- **Right-click a torrent** for everything you can do with it at that moment. Files and trackers have such a menu too.
- **Trackers per torrent:** change the whole list at once, also for a magnet link that has not found anyone yet, and while torrents are stopped.

## 0.26.0
- **Files open in the right place at once.** Open a film, song, document, photo or archive from Files, Downloads or Torrents and FreeW3 picks the component. Is it missing, then one button adds it and your file opens by itself. If nothing helps, FreeW3 offers to export the file, at your own risk.
- **Player:** ten seconds back and forward, volume up to 200%, and a button **Advanced**: record a part, save a picture, repeat a part, one frame further, speed from 0.25 to 4 times, sound and subtitles earlier or later, your own subtitle file, shape and crop, brightness, contrast and colour, and an equalizer. Recordings and pictures go encrypted to Files. The space around the image is now always black.
- **Photos:** brightness, contrast, colour, sharpness, arrows, text, blur, and **Black out**, which really removes what is underneath.
- **Torrents:** limits for speed and number are on the page itself, every torrent can have a high, normal or low priority, and FreeW3 explains it when nobody is found after a minute. The buttons no longer fall off a narrow window.
- **Updates:** FreeW3 looks for a new version at every start and after unlocking, and asks whether you want it: **Update now**, **Later** or **Skip this version**. Nothing is installed without your yes.
- **Installer:** a second screen offers extra components. With Secure, ZetaOffice and VLC are ticked; you decide. FreeW3 downloads them at its first start, through the VPN if that is on.
- **Components stay inside FreeW3.** Sandboxie was the only one that was installed in Windows itself, with a driver and Start menu shortcuts. FreeW3 no longer offers it. If FreeW3 added it before, you can remove it completely under Toolbox, Components. If you installed Sandboxie yourself, FreeW3 can still use it.

## 0.25.1
- **Sort any list** by clicking a column title: A to Z, Z to A, then the normal order again. Sizes, dates and numbers sort by value.
- **Traffic, right-click:** every line now has a menu. Block or allow a server for the engine, show only or hide a server, look it up, or copy the line. Lines of the engine and of FreeW3 itself showed an empty menu before.
- **Traffic, filters:** choose the type of content, only third parties, what the engine does by itself or what FreeW3 does. Search with `host:` and `page:`, and clear all filters at once.

## 0.25.0
This version is about security. Thanks to djrien-ai for the careful reports.
- **Updates itself.** FreeW3 looks once a day, downloads a new version and checks its signature. It is installed when you click Update.
- **Gatekeeper:** all connections of the closed Microsoft engine now pass through FreeW3. In Pro, Toolbox, Engine traffic shows which servers it contacts by itself, and you can block them. Usage data (telemetry) is blocked by default. **Ask Claude** on that page prepares a question about what can be blocked; you send it and decide yourself, and sites you may have visited are left out.
- Crash reports of the engine no longer go to Microsoft.
- **VPN:** Microsoft's installer goes around the VPN. FreeW3 no longer starts it by itself while the VPN is on.
- A website can no longer reach your router by pointing an ordinary name at your home network.
- Video calls no longer show sites the addresses of your home network. You can turn this off in about:config.
- Sites on shared hosts such as github.io now count as separate sites, for the firewall, cookies and fingerprint protection.
- Archives are opened with libarchive 3.8.9, built from source, which fixes known vulnerabilities.
- Settings asks before unsaved changes are lost. Large uploads no longer take up memory twice in Step by step.

## 0.24.0
- **Stronger ad blocker.** FreeW3 now uses the filter lists of uBlock Origin as well, and its scripts against stubborn ads and sites that detect ad blockers. If you chose your own lists, nothing is added.
- **Toolbox:** one menu for everything, with headings. Cookies, Firewall, Network, passwords, translating, SSH, torrents, IRC, Tor Browser and components are in it. Drag anything to the bar, the firewall with its slider too. The button with the squares is gone.
- **Fingerprint protection** now also covers background scripts of a site (workers), except the rare kind that several tabs share.
- The title bar shows the real version number.

## 0.23.0
- **Translate pages** on your own PC with Firefox's translator (Ctrl+Shift+Y). The text goes nowhere. You can add and update languages. DeepL or your own LibreTranslate server is possible, but off until you set it up, and FreeW3 asks you for every site.
- **Word, Excel, PowerPoint and OpenDocument** files open in a tab with ZetaOffice, and you can edit them there. No readable copy on your disk, and macros never run.
- **Downloads are encrypted straight away.** No ordinary copy on your disk first, except when a site leaves no other way. You can keep browsing, and a broken connection continues where it stopped.
- **Check a program** before you trust it: signature, contents and virus scanner, without starting it. You can also run it in isolation with Sandboxie, on Windows Home too, and see what it did.
- Your virus scanner looks along with new downloads.
- **Favorites:** merge duplicates, check for dead and moved pages, and sync with the app Bookmarks on your own Nextcloud, together with Floccus in other browsers.
- **Torrents:** watch or listen while they are still downloading.
- Fixed: the torrent list sometimes counted downloads twice.

## 0.22.0
- **Fingerprint protection:** every site sees a slightly different PC, and FreeW3 presents itself as ordinary Edge. You can turn it off per site. Background scripts (workers) are not covered yet.
- **Get a free VPN:** help in three steps. FreeW3 recognizes the downloaded WireGuard file and stores it encrypted.
- **Tor Browser** as an optional component, with **Open in Tor Browser** for a page or link.
- **Own filters** are now edited in a tab and work right away.
- **Reopen closed tabs** with Ctrl+Shift+T or a right-click on the plus. In Settings you can have FreeW3 start with the tabs of last time.
- **Site permissions:** camera, microphone, location, notifications and more are asked in a bar, with one list to change them.
- **More files open in FreeW3:** 7z, rar, tar and gz, photos (heic, tiff and the previews in raw files) and 3D models (stl, 3mf, obj, ply, glb, gcode).
- **Backup to Google Drive, OneDrive or your own Nextcloud/WebDAV server** from the new Connections tab. A backup is encrypted before it leaves your PC, and FreeW3 only sees its own files there. A connection needs a lock.
- **Check this PC:** a fresh scanner from Microsoft, or a scan outside Windows.
- **Installer:** choose shortcuts and Secure or Relaxed, and start FreeW3 or read the introduction at the end.
- Fixed: adding VLC failed, because its server refused FreeW3.
- "Do Not Track" and "Global Privacy Control" are now a setting and off by default, because they make you easier to recognize.

## 0.21.1
**This is beta v1.**

- FreeW3 is now entirely in English: program, start page, help and installer. Websites still follow the language of Windows.
- The name shown is now **FreeW3 Browser**.
- In about:config, the names that started with `motor.` now start with `engine.`. Settings you changed are kept.
- The list of encrypted files, the passwords and the lock now have a second copy and recover by themselves after a crash or power cut. FreeW3 never deletes encrypted files when that list is missing.
- **Downloads show clear progress:** a bar at the top with percentage, size, speed and time left, and buttons to pause, resume and stop. Also in Files, on the Files button and on the taskbar.
- **Full screen** now really fills the whole screen: videos on websites, the VLC player (button, F or double-click) and the browser itself (F11).
- Saving passwords now needs a lock. FreeW3 asks you to set one first.
- The Reset button is now called **Reset this site**. In History you can **clear the cache** of all sites, or erase everything at once.
- Every installer now comes with a signed statement from GitHub, so you can check that it is genuine. See [TRADEMARK.md](TRADEMARK.md).

## 0.21.0
- Tools you drag to the bar stay there in Basic too.
- **Reset** button, to the left of Update: erases cookies, cache and stored data of the open site and loads it again. Other sites stay as they are.
- **Block ad** in the right-click menu: only this, the whole group, or everything from that advertiser. Undo it at the Adblock button.
- **Save video** in the right-click menu, for ordinary files and open streams. The video goes straight into Files, encrypted. Protected videos and live broadcasts are not possible.
- **Password vault** with a key button to fill in and save, and comparison with Chrome and Edge in both directions.
- **Torrents** extended: queue, limits, schedule, choosing files, seeding until a goal, trackers, peers, graph, RSS, blocklist and creating torrents.
- **Devices on your network:** right-click a device for SSH, remote desktop, its web page, a port test or Wake-on-LAN.
- **Turning Privacy off** closes all tabs and windows of the private session and erases their history. What was open before comes back.
- Office files from the container are no longer put on disk in readable form to edit them.

## 0.20.0
- **Backup:** settings, favorites, rules, history, SSH servers, extensions and files in one encrypted file with its own password. FreeW3 verifies every backup. You can also restore it on another PC.
- **Self-update:** only versions with the right signature are accepted. Not active yet.

## 0.19
- **Firewall in detail:** choose yourself what is denied, with rules per site, target, type and port.
- **SSH terminal**, **about:config** and a searchable **Help** (F1).
- Own background on the start page, and the GPL-3.0 license.

## 0.18
- **VLC** as an optional component, **torrents** and **IRC**, each in a tab.

## 0.17
- **Container:** downloads stay encrypted inside FreeW3, each with its own key.
- **Lock** with password, USB key or PIN, tied to the TPM chip, with a recovery code.
- **Editor** for scripts and text, and viewers for images, video, music and zip.

## 0.16
- **Pdf editing**, **LibreOffice** as an optional component, and **Erase ME!** to remove the program and all its data.

## 0.1 to 0.15
Development versions: ad blocker, VPN for this browser only, private mode, Pro Mode with network panel and Claude, network tools, cookies, favorites, history and extensions.

# Nieuw in 0.21: wachtwoordkluis, reclame blokkeren, video opslaan, torrentscherm en Privacy uit.
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class M { [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint f,int x,int y,uint d,UIntPtr e);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
'@
[void][M]::SetProcessDPIAware()
$A = [System.Windows.Automation.AutomationElement]; $T = [System.Windows.Automation.TreeScope]
$exe = "$env:ProgramFiles\FreeW3\FreeW3.exe"
$data = "$env:LOCALAPPDATA\FreeW3"
function Say($t) { Write-Host "UI| $t" }
function Win($title) { foreach ($w in $A::RootElement.FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition)) { if ($w.Current.Name -like $title) { return $w } } }
function Main { Win 'FreeW3 *' }
function El($root, $prop, $value) { $root.FindFirst($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($prop, $value))) }
function Id($root, $id) { El $root $A::AutomationIdProperty $id }
function Nm($root, $n) { El $root $A::NameProperty $n }
function Click($e) { if (-not $e) { Say 'FOUT element niet gevonden'; return }; if (-not $e.Current.IsEnabled) { Say "FOUT uitgeschakeld: $($e.Current.Name)"; return }
  $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Status { (Id (Main) 'StatusText').Current.Name }
function Address { (Id (Main) 'AddressBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value }
function Go($u) { (Id (Main) 'AddressBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($u); Click (Nm (Main) 'Go') }
function Buttons { ('AdBlockButton','VpnButton','PrivacyButton','StrictModeButton','EngineButton','BackButton','ForwardButton','FavoriteButton' | % { $b = Id (Main) $_; "$($b.Current.Name)[$($b.Current.IsEnabled)]" }) -join ' ' }
function Pro($aan) { $b = Id (Main) 'StrictModeButton'; if (($b.Current.Name -eq 'Pro: ON') -ne $aan) { Click $b; sleep 2 } }
function Shot($name) {
  $b = [System.Windows.Forms.SystemInformation]::VirtualScreen; $bmp = New-Object Drawing.Bitmap $b.Width, $b.Height
  $g = [Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b.X, $b.Y, 0, 0, $bmp.Size)
  $enc = [Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | ? MimeType -eq 'image/jpeg'
  $p = New-Object Drawing.Imaging.EncoderParameters 1; $p.Param[0] = New-Object Drawing.Imaging.EncoderParameter ([Drawing.Imaging.Encoder]::Quality), 45L
  $ms = New-Object IO.MemoryStream; $bmp.Save($ms, $enc, $p); $s = [Convert]::ToBase64String($ms.ToArray())
  for ($i = 0; $i -lt $s.Length; $i += 4000) { Write-Host "IMG|$name|$($s.Substring($i, [Math]::Min(4000, $s.Length - $i)))" }
}
function Drag($x1, $y1, $x2, $y2) { [void][M]::SetCursorPos($x1, $y1); sleep -m 200; [M]::mouse_event(2,0,0,0,[UIntPtr]::Zero); for ($i=1;$i -le 10;$i++) { [void][M]::SetCursorPos($x1+($x2-$x1)*$i/10, $y1+($y2-$y1)*$i/10); sleep -m 40 }; [M]::mouse_event(4,0,0,0,[UIntPtr]::Zero); sleep 1 }



function Muis($x, $y) { [void][M]::SetCursorPos([int]$x, [int]$y); sleep -m 200; [M]::mouse_event(2,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(4,0,0,0,[UIntPtr]::Zero); sleep 1 }
function MuisOp($e) { $r = $e.Current.BoundingRectangle; Muis ($r.X + $r.Width / 2) ($r.Y + $r.Height / 2) }
function Dlg($name, $n = 20) { for ($i=0; $i -lt $n; $i++) { $d = El $A::RootElement $A::NameProperty $name; if ($d) { return $d }; sleep -m 500 } }
function DWin($name, $n = 20) { $c = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $name)), (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window))); for ($i=0; $i -lt $n; $i++) { $d = $A::RootElement.FindFirst($T::Descendants, $c); if ($d) { return $d }; sleep -m 500 } }
function Val($w, $id, $v) { $x = (Id $w $id).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern); if ($PSBoundParameters.ContainsKey('v')) { $x.SetValue($v) } else { $x.Current.Value } }


$enc = New-Object Text.UTF8Encoding $false
function Tabs { $l = Id (Main) 'TabList'; @($l.FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition)).Count }
function Logs { Get-ChildItem "$data\logs\freew3-*.log" -ErrorAction SilentlyContinue | % { [IO.File]::ReadAllText($_.FullName, [Text.Encoding]::UTF8) } }
function Events { @(Get-WinEvent -FilterHashtable @{ LogName = 'FreeW3'; ProviderName = 'FreeW3' } -ErrorAction SilentlyContinue) }
function Zet($json) { New-Item -ItemType Directory -Force $data | Out-Null; [IO.File]::WriteAllText("$data\settings.json", $json, $enc) }
function Weg { Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 3 }

Weg
function Toets($k) { [System.Windows.Forms.SendKeys]::SendWait($k); sleep 1 }
function Lijst { (Id (Main) 'List').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))) | % { $_ } }
function Kies($naam) { $r = Lijst | ? { $_.Current.Name -eq $naam }; if (-not $r) { Say "FOUT $naam niet in de lijst"; return }; $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1 }
function Dialoog($titel, $pad) { $d = Dlg $titel 30; if (-not $d) { Say "FOUT geen venster $titel"; Shot 'none'; return }; sleep 1; Toets ('^a' + $pad.Replace('~','{~}')); Toets '{ENTER}'; sleep 3 }
function Menu($naam) { $e = $null; for ($i = 0; $i -lt 6 -and -not $e; $i++) { if (-not (El $A::RootElement $A::AutomationIdProperty 'Tool_help')) { Click (Id (Main) 'ToolsButton') }; sleep 1; $e = $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) | ? { $_.Current.AutomationId -match '^(Tool_|FirewallButton)' -and $_.Current.Name -like $naam } | select -First 1 }; if ($e) { Click $e } else { Say "FOUT niet in de Toolbox: $naam" }; sleep 3 }

function Vraag($titel, $id) { $c = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $titel)), (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window))); for ($i=0; $i -lt 30; $i++) { $d = $A::RootElement.FindFirst($T::Descendants, $c); if ($d -and ($k = Id $d $id)) { sleep -m 700; MuisOp $k; sleep 1; return }; sleep -m 500 }; Say "FOUT geen vraag $titel"; Shot "geen-$titel" }
function Item($naam, $n = 16) { $c = New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::MenuItem); for ($i=0; $i -lt $n; $i++) { $m = $A::RootElement.FindAll($T::Descendants, $c) | ? { $_.Current.Name -like $naam } | select -First 1; if ($m) { return $m }; sleep -m 400 }; Say "FOUT geen menu $naam"; Shot 'geen-menu' }
function Items { (($A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::MenuItem)))) | % { $_.Current.Name }) -join ' | ' }
function Rechts($dx, $dy) { $r = (Id (Main) 'BrowserHost').Current.BoundingRectangle; if ($r.Width -lt 10 -or [double]::IsInfinity($r.X)) { $r = (Doc).Current.BoundingRectangle }; [void][M]::SetCursorPos([int]($r.X + $dx), [int]($r.Y + $dy)); sleep -m 300; [M]::mouse_event(8,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(16,0,0,0,[UIntPtr]::Zero); sleep 2 }
function Doc { (Main).FindFirst($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Document))) }
function Titel { $d = Doc; if ($d) { $d.Current.Name } }
function Namen { ((Id (Main) 'TabList').FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -join ' | ' }
Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; Zet '{"HomePage":"http://localhost:8711/leeg","AutoUpdateEngine":false,"SettingsVersion":12,"FilterLists":[],"IctBasics":false,"TorrentOnlyVpn":false,"Torrent":{"Dht":false}}'
$srv = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8711/'); $l.Start(); while ($true) { $c = $l.GetContext(); $q = $c.Request; $r = $c.Response; $r.ContentType = 'text/html'; $r.AddHeader('Cache-Control','no-store')
  $t = switch -wildcard ($q.Url.AbsolutePath) {
    '/login' { '<title>login</title><form onsubmit="return false"><input id=u name=user><input id=p type=password></form><script>setInterval(()=>document.title="["+u.value+"/"+p.value.length+"]",300)</script>' }
    '/reclame' { '<title>r</title><body style="margin:0"><div style="height:160px;display:flex" class="rij">' + ((1..5 | % { "<a class=ad href='http://reclame.example/$_' style='display:block;width:150px;height:150px;background:#c33;margin:2px'>ad$_</a>" }) -join '') + '</div><p>inhoud</p><script>setInterval(()=>document.title="zichtbaar "+[...document.querySelectorAll(".ad")].filter(a=>a.offsetWidth).length,300)</script>' }
    '/video' { '<title>Mijn film</title><h1>video</h1><script>fetch("/film.m3u8")</script>' }
    '/film.m3u8' { $r.ContentType = 'application/vnd.apple.mpegurl'; "#EXTM3U`n#EXTINF:4,`nstuk1.ts`n#EXTINF:4,`nstuk2.ts`n#EXT-X-ENDLIST`n" }
    '/stuk*' { $r.ContentType = 'video/mp2t'; 'FILMDATA' * 5000 }
    default { "<title>$($q.Url.AbsolutePath)</title><h1>$($q.Url.AbsolutePath)</h1>" } }
  $b = [Text.Encoding]::UTF8.GetBytes($t); $r.OutputStream.Write($b,0,$b.Length); $r.Close() } }
$p = Start-Process $exe -PassThru; sleep 22; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); sleep 2
Say "knoppen: reset=$((Id (Main) 'SiteResetButton').Current.IsEnabled) sleutel=$([bool](Id (Main) 'KeyButton'))"; Shot 'n-balk'

Say '== kluis'; $csv = "$env:TEMP\lijst.csv"; [IO.File]::WriteAllText($csv, "name,url,username,password,note`r`nproef,http://localhost:8711/login,jan,geheim-123,`r`nander,https://voorbeeld.be/,piet,kort,`r`napp,android://x@y/,a,b,`r`n", $enc)
Menu 'Passwords'; Say "begin: $((Id (Main) 'StateText').Current.Name)"; Click (Id (Main) 'ImportButton'); Vraag 'Set a lock first' '7'; sleep 1; Say "zonder slot: $((Id (Main) 'StateText').Current.Name)"; Click (Id (Main) 'ImportButton'); Vraag 'Set a lock first' '6'; $w = DWin 'Lock on FreeW3'; sleep 6; Val $w 'FirstBox' 'paard batterij nietje lamp'; Val $w 'SecondBox' 'paard batterij nietje lamp'; Click (Id $w 'NextButton'); sleep 1; (Id $w 'KeptBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); Click (Id $w 'NextButton'); sleep 8; Vraag 'Compare' '1'; Dialoog 'Password list' $csv; $w = DWin 'Differences'; Shot 'n-verschil'; Say "verschil: $(($w.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -join ' / ')"; Click (Nm $w 'Apply'); Vraag 'Erase readable file' '6'; sleep 2
Say "lijst: $((Lijst | % { $_.Current.Name }) -join ' | ') | bestand weg: $(-not (Test-Path $csv)) | leesbaar in map: $(@(Get-ChildItem $data -Filter *.dat | ? { [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($_.FullName)) -match 'geheim-123' }).Count)"; Shot 'n-kluis'
Go 'http://localhost:8711/login'; sleep 4; Click (Id (Main) 'KeyButton'); sleep 1; Say "menu: $(Items)"; Shot 'n-sleutel'; Click (Item 'jan*'); sleep 2; Say "ingevuld: $(Titel) | $(Status)"
Click (Id (Main) 'KeyButton'); Click (Item 'Make and fill*'); sleep 2; Say "sterk: $(Titel) | $(Status)"; Click (Id (Main) 'KeyButton'); Click (Item 'Save what*'); Vraag 'Save password' '6'; Say "bewaard: $(Status)"
Go 'http://localhost:8711/leeg'; sleep 3; Click (Id (Main) 'KeyButton'); Click (Item 'jan*'); sleep 2; Say "geen formulier: $(Status)"

Say '== reclame blokkeren'; Go 'http://localhost:8711/reclame'; sleep 4; Say "voor: $(Titel)"; Rechts 230 60; Toets '{DOWN}'; Toets '{RIGHT}'; Shot 'n-submenu'; Toets '{ENTER}'; sleep 2; Say "alleen dit: $(Titel) | $(Status)"
Rechts 400 60; Toets '{DOWN}'; Toets '{RIGHT}'; Toets '{DOWN}'; Toets '{ENTER}'; sleep 2; Say "groep: $(Titel) | $(Status)"; Shot 'n-blok'; Go 'http://localhost:8711/reclame?2'; sleep 4; Say "na opnieuw laden: $(Titel)"; Say "regels: $((Get-ChildItem $data -Recurse -Filter eigen-filters.txt | Get-Content | ? { $_ -notlike '!*' }) -join ' ; ')"

$k = Id (Main) 'AdBlockButton'; $rk = $k.Current.BoundingRectangle; [void][M]::SetCursorPos([int]($rk.X+30), [int]($rk.Y+15)); [M]::mouse_event(8,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(16,0,0,0,[UIntPtr]::Zero); sleep 1; Click (Item 'Undo last*'); sleep 5; Say "ongedaan: $(Titel) | $(Status)"
Say '== video'; Go 'http://localhost:8711/video'; sleep 4; Rechts 300 250; Toets '{DOWN}'; Toets '{RIGHT}'; Shot 'n-video'; Toets '{ENTER}'; sleep 6; Say "opgeslagen: $(Status)"; Click (Id (Main) 'FilesButton'); sleep 3; Say "bestanden: $((Lijst | % { $_.Current.Name }) -join ' | ') leesbaar: $(@(Get-ChildItem $data -Recurse -File -ErrorAction SilentlyContinue | ? { $_.Length -lt 2MB -and $_.FullName -notlike '*WebView2*' } | ? { try { [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($_.FullName)) -match 'FILMDATA' } catch { $false } }).Count)"

Say '== torrents'; Menu 'Torrents'; sleep 3; Shot 'n-torrent'; Say "status: $((Id (Main) 'StateText').Current.Name)"; $bron = "$env:TEMP\deel"; New-Item -ItemType Directory -Force $bron | Out-Null; [IO.File]::WriteAllText("$bron\een.txt", 'x' * 90000); [IO.File]::WriteAllText("$bron\twee.txt", 'y' * 50000)
Click (Id (Main) 'MakeButton'); $w = DWin 'Create torrent'; Val $w 'MakePath' $bron; Shot 'n-maken'; Click (Id $w 'MakeOk'); Dialoog 'Save torrent file' "$env:TEMP\deel.torrent"; sleep 8; Say "gedeeld: $((Lijst | % { ($_.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -join ', ' }) -join ' | ') | $((Id (Main) 'StateText').Current.Name)"
(Lijst | select -First 1).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 2; foreach ($t1 in 'AboutTab','FilesTab','PeersTab','TrackersTab','SpeedTab','OptionsTab') { (Id (Main) $t1).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 2; Shot "n-$t1" }
Say "bewaard .torrent: $(Test-Path "$env:TEMP\deel.torrent")"
Click (Id (Main) 'SettingsButton'); $w = DWin 'Torrent settings'; foreach ($t1 in 'QueueSettings','SeedSettings','NetworkSettings','ListSettings','SpeedSettings') { (Id $w $t1).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Shot "n-$t1" }; Val $w 'MaxDown' 'abc'; Click (Id $w 'SaveSettings'); sleep 1; Say "fout getal: open=$([bool](DWin 'Torrent settings' 2))"; Val $w 'MaxDown' '1234'; Click (Id $w 'SaveSettings'); sleep 2; Say "bewaard: $(((Get-Content "$data\settings.json" -Raw) | ConvertFrom-Json).Torrent.MaxDown)"
Click (Id (Main) 'FeedsButton'); $w = DWin 'RSS for torrents'; Shot 'n-rss'; $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); sleep 1
Click (Id (Main) 'FileButton'); Dialoog 'Torrent file' "$env:TEMP\deel.torrent"; $w = DWin 'Add torrent'; Shot 'n-kiezen'; Say "kiezen: $(($w.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::CheckBox))) | % { $_.Current.Name }) -join ' / ')"; Click (Id $w 'OkButton'); sleep 2; Say "dubbel: $((Id (Main) 'StateText').Current.Name)"

Say '== privacy uit'; $voor = Namen; Click (Id (Main) 'PrivacyButton'); sleep 16; Click (Nm (Main) 'New tab'); sleep 3; Go 'http://localhost:8711/stiekem'; sleep 4; Say "in privacy: $(Namen)"; Click (Id (Main) 'PrivacyButton'); sleep 16; Say "voor: $voor"; Say "na: $(Namen)"; Shot 'n-privacy'
Weg; Stop-Job $srv; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue # Er staat een slot op.
Get-WinEvent -FilterHashtable @{LogName='Application';ProviderName='.NET Runtime'} -MaxEvents 3 -ErrorAction SilentlyContinue | % { Say "CRASH $($_.Message.Substring(0, [Math]::Min(1500, $_.Message.Length)))" }
Say 'klaar'; exit 0

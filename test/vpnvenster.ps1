# Vensters met een andere VPN, VPN per favoriet, slapende tabbladen en het overzicht van een site.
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
$global:Regels = New-Object Collections.ArrayList
function Say($t) { Write-Host "UI| $t"; [void]$global:Regels.Add("$t") }
function Klaar([string[]]$moet) { $mis = @($moet | ? { $m = $_; -not ($global:Regels | ? { $_ -match $m }) }) + @($global:Regels | ? { $_ -like 'FOUT*' }); if ($mis) { $mis | % { Write-Host "UI| NIET IN ORDE: $_" }; exit 1 }; Write-Host 'UI| in orde'; exit 0 }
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
function Menu($naam) { $e = $null; for ($i = 0; $i -lt 6 -and -not $e; $i++) { if (-not (El $A::RootElement $A::AutomationIdProperty 'Tool_help')) { Click (Id (Main) 'ToolsButton') }; sleep 1; $e = $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) | ? { $_.Current.AutomationId -match '^(Tool_|FirewallButton)' -and $_.Current.Name -like $naam } | select -First 1 }; if ($e) { Click $e } else { Say "FOUT niet in de Toolbox: $naam" }; sleep 3 }
function Dialoog($titel, $pad) { $d = Dlg $titel 30; if (-not $d) { Say "FOUT geen venster $titel"; Shot 'none'; return }; sleep 1; Toets ('^a' + $pad.Replace('~','{~}')); Toets '{ENTER}'; sleep 3 }
function Lijst { (Id (Main) 'List').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))) | % { $_ } }
function Toets($k) { [System.Windows.Forms.SendKeys]::SendWait($k); sleep 1 }
function Naam($id) { $x = Id (Main) $id; if ($x) { $x.Current.Name } }
function Kies($naam) { $r = Lijst | ? { $_.Current.Name -eq $naam } | select -First 1; if (-not $r) { Say "FOUT $naam niet in de lijst"; return }; $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1 }
function Zet2($id, $tekst) { $v = (Id (Main) $id); $v.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); sleep 1; (Nm $v $tekst).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; try { $v.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse() } catch { } }
function Kleur($x, $y) { $b = New-Object Drawing.Bitmap 1, 1; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen([int]$x, [int]$y, 0, 0, $b.Size); $k = $b.GetPixel(0, 0); $b.Dispose(); "$($k.R),$($k.G),$($k.B)" }
function Kader($titel, $n = 40) { $c = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $titel)), (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window))); for ($i=0; $i -lt $n; $i++) { $alle = @($A::RootElement.FindAll($T::Descendants, $c)); $d = $alle | ? { $kind = $_.FindFirst($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::AutomationIdProperty, '65535'))); $kind -and -not $_.FindFirst($T::Descendants, $c) } | select -First 1; if ($d) { return $d }; sleep -m 500 }; $alle | select -First 1 }
function Zet($json) { Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null; [IO.File]::WriteAllText("$data\settings.json", $json, (New-Object Text.UTF8Encoding $false)) }
function Begin { $global:p = Start-Process $exe -PassThru; sleep 25; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); sleep 2 }
function Inst($id) { Click (Nm (Main) 'Settings'); $w = DWin 'Settings'; (Id $w 'CatAll').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Click (Id $w $id); sleep 2 }
function Open1($w, $id, $tekst) { Val $w $id $tekst; Click (Id $w 'OpenButton'); sleep 5 }
function Slot { DWin 'FreeW3 is locked' 60 }

Add-Type -AssemblyName System.Security
New-Item -ItemType Directory -Force C:\vv | Out-Null
Set-Content C:\vv\site.js @'
const http = require('http'), net = require('net'), fs = require('fs');
const log = t => fs.appendFileSync('C:/vv/log.txt', t + '\n');
http.createServer((q, r) => {
  const u = q.url;
  if (u.startsWith('/tik')) { log('tik'); r.end(); return; }
  if (u.startsWith('/bestand')) { log('bestand'); r.setHeader('Content-Disposition', 'attachment; filename="verslag.txt"'); r.setHeader('Content-Type', 'text/plain'); r.end('inhoud '.repeat(20000)); return; }
  if (u.startsWith('/favicon')) { r.statusCode = 404; r.end(); return; }
  log(`pagina ${u} koek=${q.headers.cookie || 'geen'}`);
  if (!q.headers.cookie) r.setHeader('Set-Cookie', 'bezoeker=' + Date.now() + '; Max-Age=99999');
  r.setHeader('Content-Type', 'text/html');
  const tik = u.startsWith('/slaap') ? '<input id=vak autofocus><script>setInterval(() => fetch("/tik?" + Math.random()), 1000); document.title = "Slaper"; vak.value = "half ingevuld";</script>' : '';
  r.end(`<title>Pagina ${u}</title><body style="font:22px sans-serif"><h1>Pagina ${u}</h1>${tik}`);
}).listen(8405, '127.0.0.1');
for (const [naam, poort] of [['A', 1091], ['B', 1092]]) net.createServer(c => { c.on('error', () => {}); c.once('data', () => { c.write(Buffer.from([5, 0])); c.once('data', d => {
  const host = d[3] === 3 ? d.slice(5, 5 + d[4]).toString() : 'adres', port = d.readUInt16BE(d.length - 2); if (host.includes('example')) log(`proxy ${naam} ${host}:${port}`);
  const s = net.connect(8405, '127.0.0.1', () => { c.write(Buffer.from([5, 0, 0, 1, 0, 0, 0, 0, 0, 0])); c.pipe(s); s.pipe(c); }); s.on('error', () => c.destroy()); }); }); }).listen(poort, '127.0.0.1');
'@
$node = Start-Process node -ArgumentList 'C:\vv\site.js' -PassThru -WindowStyle Hidden
function Lees { if (Test-Path C:\vv\log.txt) { $r = @(Get-Content C:\vv\log.txt); Remove-Item C:\vv\log.txt; $r } else { @() } }
function Kind($naam) { Win "$naam * VPN window * FreeW3" }
function GaIn($w, $u) { (Id $w 'AddressBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($u); Click (Nm $w 'Go') }
function StatusVan($w) { (Id $w 'StatusText').Current.Name }
function Sluit($w) { [void]$w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() }
function Id6($d) { $d.FindFirst($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, 'Yes'))) }
function Aantal { @(Get-Process FreeW3 -ErrorAction SilentlyContinue).Count }
function Mappen { @(Get-ChildItem "$data\vpn-windows" -Directory -ErrorAction SilentlyContinue).Count }
function VpnMenu($knop) { Click (Id (Main) 'VpnButton'); sleep 2; $b = Nm $A::RootElement $knop; if (-not $b) { $b = El $A::RootElement $A::AutomationIdProperty $knop }; Click $b }
function Vpns { $lijst = '[{"Id":"aaa","Name":"Anna","Config":"","Proxy":"socks5://127.0.0.1:1091"},{"Id":"bbb","Name":"Bert","Config":"","Proxy":"socks5://127.0.0.1:1092"},{"Id":"ccc","Name":"Cas","Config":"","Proxy":"socks5://127.0.0.1:1097"}]'
  [IO.File]::WriteAllBytes("$data\vpns.dat", [Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($lijst), $null, 'CurrentUser')) }
$basis = '{"SettingsVersion":13,"Container":false,"AutoUpdateEngine":false,"AutoUpdateApp":false,"IctBasics":false,"FilterLists":[],"ShowFavoritesBar":true,"VpnWindowsMost":2,"SleepAfterMinutes":1,"FolderVpns":{"Werk":"bbb"},"Favorites":[{"Title":"Bankje","Url":"http://proef.example/fav","Folder":"","Vpn":"aaa"},{"Title":"Zoek","Url":"http://proef.example/weg","Folder":"","Vpn":"bestaatniet"},{"Title":"Werkje","Url":"http://proef.example/werk","Folder":"Werk","Vpn":""}],"HomePage":"https://start.transparentbrowser.internal/"}'

Say '== een venster met een andere vpn'
Zet $basis; Vpns; Begin
Go 'http://localhost:8405/hoofd'; sleep 6; Go 'http://localhost:8405/hoofd2'; sleep 5; $l = Lees; Say "hoofd heeft koek: $([bool]($l -match 'hoofd2 koek=bezoeker'))"
Click (Id (Main) 'VpnButton'); sleep 2; Shot 'vv-knop'; Click (Nm $A::RootElement 'VPN window Anna'); sleep 28
$k = Kind 'Anna'; Say "venster: $([bool]$k) processen=$(Aantal) mappen=$(Mappen)"; Shot 'vv-venster'
if (-not $k) { Shot 'vv-mis'; Klaar @('zonder venster heeft de rest geen zin') }
Say "band: $((Id $k 'VpnBandText').Current.Name)"
GaIn $k 'http://proef.example/een'; sleep 6; $l = Lees; Say "langs A: $([bool]($l -match '^proxy A proef')) schoon: $([bool]($l -match '/een koek=geen')) status: $(StatusVan $k)"
Say "sleutels weg in dit venster: $(-not (Id $k 'KeyButton')) privacyknop weg: $(-not (Id $k 'PrivacyButton'))"
Click (Nm $k 'Settings'); sleep 2; Say "instellingen hier: $(StatusVan $k)"
Click (Id $k 'ToolsButton'); sleep 2; Say "toolbox hier: ping=$([bool](El $A::RootElement $A::AutomationIdProperty 'Tool_ping')) wachtwoorden=$([bool](El $A::RootElement $A::AutomationIdProperty 'Tool_passwords')) help=$([bool](El $A::RootElement $A::AutomationIdProperty 'Tool_help')) lek=$([bool](El $A::RootElement $A::AutomationIdProperty 'Tool_leak'))"; Click (Id $k 'ToolsButton'); sleep 1
GaIn $k 'http://proef.example/bestand'; sleep 8; Say "download hier: $(StatusVan $k)"; Say "download in hoofd: $(Status)"; Lees | Out-Null
Click (Id $k 'FavoriteButton'); sleep 3; $s = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json; Say "ster: $(@($s.Favorites | ? { $_.Url -eq 'http://proef.example/een' -and $_.Vpn -eq 'aaa' }).Count)"

$ids = @($k.Current.ProcessId); $alle = Get-CimInstance Win32_Process; do { $n = $ids.Count; $ids = @($ids + @($alle | ? { $ids -contains $_.ParentProcessId } | % ProcessId) | select -Unique) } while ($ids.Count -gt $n)
Say "geheugen: venster met 1 pagina $([int](($alle | ? { $ids -contains $_.ProcessId } | % { (Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue).PrivateMemorySize64 } | measure -Sum).Sum / 1MB)) MB in $($ids.Count) processen"

Say '== vpn per favoriet en per map'
Click (Nm (Main) 'Bankje'); sleep 7; $l = Lees; Say "favoriet: A=$([bool]($l -match '^proxy A|/fav')) B=$([bool]($l -match '^proxy B')) vensters=$((Aantal) - 1) pagina=$([bool]($l -match 'pagina /fav'))"
Click (Nm (Main) 'Zoek'); $d = DWin 'VPN window' 10; Say "vpn weg: melding=$([bool]$d) geladen=$([bool]((Lees) -match '/weg'))"; Shot 'vv-weg'; if ($d) { Sluit $d }; sleep 1
Click (Nm (Main) 'Werk'); sleep 2; Click (Nm $A::RootElement 'Werkje'); sleep 28; $b = Kind 'Bert'; $l = Lees; Say "map: venster=$([bool]$b) langs B: $([bool]($l -match '^proxy B proef')) langs A: $([bool]($l -match '^proxy A')) schoon: $([bool]($l -match '/werk koek=geen'))"
VpnMenu 'VPN window Cas'; $d = DWin 'VPN window' 10; Say "hoogstens twee: melding=$([bool]$d) processen=$(Aantal)"; if ($d) { Sluit $d }; sleep 1
Go 'http://localhost:8405/hoofd3'; sleep 5; Say "hoofd houdt koek: $([bool]((Lees) -match 'hoofd3 koek=bezoeker'))"
Click (Id (Main) 'FavoritesButton'); sleep 1; Click (Nm $A::RootElement 'Manage favorites'); sleep 3; Kies (Lijst | ? { $_.Current.Name -like 'Werkje*' } | select -First 1).Current.Name; Shot 'vv-favorieten'
Say "favorietenpagina: vpn=$([bool](Id (Main) 'VpnBox')) map aangevinkt=$((Id (Main) 'WholeFolderBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState)"
VpnMenu 'VpnWindowsButton'; $d = DWin 'VPN windows' 10; Shot 'vv-lijst'; Say "lijst: $([bool]$d)"; if ($d) { Sluit $d }; sleep 1

Say '== sluiten wist alles'
Sluit (Kind 'Anna'); sleep 14; Say "na sluiten A: processen=$(Aantal) mappen=$(Mappen)"
VpnMenu 'VPN window Cas'; sleep 24; $c = Kind 'Cas'; Lees | Out-Null; GaIn $c 'http://proef.example/dicht'; sleep 8; Say "vpn antwoordt niet: geladen=$([bool]((Lees) -match '/dicht')) $(StatusVan $c)"
Sluit (Main); $d = DWin 'Close FreeW3' 10; Say "vraag bij sluiten: $([bool]$d)"; Shot 'vv-sluiten'; if ($d) { Click (Id6 $d) }; for ($i = 0; $i -lt 60 -and (Aantal); $i++) { sleep 1 }; sleep 2; Say "alles dicht: processen=$(Aantal) mappen=$(Mappen)"
Begin; VpnMenu 'VPN window Anna'; sleep 24; Say "weer open: $([bool](Kind 'Anna'))"; $p.Kill(); sleep 14; Say "na crash van hoofd: processen=$(Aantal)"
Begin; sleep 3; Say "resten na herstart: $(Mappen)"

Say '== een bestand dat het hoofdvenster niet kan bewaren'
VpnMenu 'VPN window Anna'; sleep 26; $k = Kind 'Anna'; New-Item -ItemType Directory -Force "$data\bestanden" | Out-Null; icacls "$data\bestanden" /deny "${env:USERNAME}:(OI)(CI)(W)" | Out-Null
GaIn $k 'http://proef.example/bestand'; sleep 8; Say "kon niet bewaren: $(StatusVan $k)"
Sluit (Main); $d = DWin 'Close FreeW3' 10; Say "vraag: $(($d.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | % { $_.Current.Name }) -join ' ' -replace '\s+', ' ')"; Click (Nm $d 'No'); sleep 3; Say "blijft open: processen=$(Aantal)"
icacls "$data\bestanden" /remove:d $env:USERNAME | Out-Null; $v = @(Get-ChildItem "$data\bestanden" -Filter *.bin).Count; GaIn $k 'http://proef.example/bestand'; sleep 1; Sluit (Main); $d = DWin 'Close FreeW3' 10; Click (Id6 $d); for ($i = 0; $i -lt 60 -and (Aantal); $i++) { sleep 1 }; Say "daarna gelukt: processen=$(Aantal) bestand=$(@(Get-ChildItem "$data\bestanden" -Filter *.bin).Count - $v)"; Lees | Out-Null
Begin

Say '== slapende tabbladen'
Go 'http://localhost:8405/slaap'; sleep 5; Say "tikt: $(@(Lees).Count -ge 3)"
Click (Nm (Main) 'New tab'); sleep 4; Lees | Out-Null; sleep 110; Lees | Out-Null; sleep 8; Say "slaapt: tikken=$(@((Lees) -match 'tik').Count)"; Shot 'vv-slaapt'
$tab = (Id (Main) 'TabList').FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.Name -like 'Slaper*' } | select -First 1; MuisOp $tab; sleep 6; $l = Lees; Say "wakker: tikken=$(@($l -match 'tik').Count -ge 2) niet herladen=$(-not ($l -match 'pagina'))"; Shot 'vv-wakker'

Say '== overzicht van de site'
Click (Id (Main) 'SummaryButton'); sleep 2; Shot 'vv-overzicht'; $x = El $A::RootElement $A::AutomationIdProperty 'SummaryTitle'; Say "overzicht: $($x.Current.Name)"; Toets '{ESC}'

Say '== het slot verbergt ook de vpn-vensters'
Zet $basis; Vpns; Begin
Inst 'LockSetButton'; $w = DWin 'Lock on FreeW3'; sleep 6; Val $w 'FirstBox' 'paard batterij nietje lamp'; Val $w 'SecondBox' 'paard batterij nietje lamp'; Click (Id $w 'NextButton'); sleep 1; (Id $w 'KeptBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep 1; Click (Id $w 'NextButton'); sleep 8
VpnMenu 'VPN window Anna'; sleep 26; $k = Kind 'Anna'; GaIn $k 'http://proef.example/slot'; sleep 5; Lees | Out-Null
Toets '^+l'; $w = Slot; Say "slot: scherm=$([bool]$w) vpn-venster zichtbaar=$([bool](Kind 'Anna')) hoofd zichtbaar=$([bool](Win 'FreeW3 Browser*'))"; Shot 'vv-slot'
Open1 $w 'SecretBox' 'paard batterij nietje lamp'; sleep 4; $k = Kind 'Anna'; Say "na openen: vpn-venster=$([bool]$k) hoofd=$([bool](Win 'FreeW3 Browser*'))"
if ($k) { GaIn $k 'http://proef.example/na'; sleep 5; Say "werkt nog: $([bool]((Lees) -match '/na koek=bezoeker'))"; Say "schijf leesbaar: $([bool](Get-ChildItem "$data\vpn-windows" -Recurse -File -ErrorAction SilentlyContinue | ? { $_.Name -in 'settings.json','vpn.dat','geschiedenis.dat' }))" }

Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; $node.Kill()
Klaar @('^hoofd heeft koek: True', '^venster: True processen=2 mappen=1', '^band: VPN window: Anna', '^langs A: True schoon: True', '^sleutels weg in dit venster: True privacyknop weg: True', '^instellingen hier: Settings: use your main', '^download in hoofd: Saved in FreeW3, from the window with Anna: verslag.txt', '^ster: 1', '^toolbox hier: ping=False wachtwoorden=False help=True lek=False', '^geheugen: venster .*MB', '^kon niet bewaren: verslag.*could not be kept', '^vraag: .*only there', '^blijft open: processen=2', '^daarna gelukt: processen=0 bestand=1',
  '^favoriet: A=True B=False vensters=1 pagina=True', '^vpn weg: melding=True geladen=False', '^map: venster=True langs B: True langs A: False schoon: True', '^hoogstens twee: melding=True processen=3', '^hoofd houdt koek: True', '^favorietenpagina: vpn=True map aangevinkt=On', '^lijst: True',
  '^na sluiten A: processen=2 mappen=1', '^vpn antwoordt niet: geladen=False', '^vraag bij sluiten: True', '^alles dicht: processen=0 mappen=0', '^weer open: True', '^na crash van hoofd: processen=0', '^resten na herstart: 0',
  '^tikt: True', '^slaapt: tikken=0', '^wakker: tikken=True niet herladen=True', '^overzicht: localhost', '^slot: scherm=True vpn-venster zichtbaar=False hoofd zichtbaar=False', '^na openen: vpn-venster=True hoofd=True', '^werkt nog: True', '^schijf leesbaar: False')

# Privacy: versleutelde DNS, VPN met schone cookies en Engels, minder versies, en afdrukken.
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
New-Item -ItemType Directory -Force C:\pv | Out-Null
Set-Content C:\pv\site.js @'
const http = require('http'), net = require('net'), fs = require('fs');
const log = t => fs.appendFileSync('C:/pv/log.txt', t + '\n');
http.createServer((q, r) => {
  if (q.url.startsWith('/meld')) { log('pagina ' + decodeURIComponent(q.url.slice(6))); r.end(); return; }
  if (q.url !== '/' && !q.url.startsWith('/?')) { r.statusCode = 404; r.end(); return; }
  const h = q.headers;
  log(`kop taal=${h['accept-language']} koek=${h.cookie || 'geen'} plat=${h['sec-ch-ua-platform-version']} lijst=${h['sec-ch-ua-full-version-list']}`);
  r.setHeader('Accept-CH', 'Sec-CH-UA-Full-Version-List, Sec-CH-UA-Platform-Version');
  if (!h.cookie) r.setHeader('Set-Cookie', 'bezoeker=' + Date.now() + '; Max-Age=99999');
  r.setHeader('Content-Type', 'text/html');
  r.end(`<title>Proef</title><body style="font:20px sans-serif"><h1>Proefpagina</h1><button id=a style="width:400px;height:200px" onclick="print()">druk</button><script>
   const oud = localStorage.getItem('x'); localStorage.setItem('x', 'ja');
   navigator.userAgentData.getHighEntropyValues(['platformVersion','fullVersionList','uaFullVersion']).then(v => fetch('/meld?' + encodeURIComponent('talen=' + navigator.languages.join(',') + ' opslag=' + oud + ' plat=' + v.platformVersion + ' vol=' + v.uaFullVersion + ' ' + JSON.stringify(v.fullVersionList))));
  </script>`);
}).listen(8403, '127.0.0.1');
net.createServer(c => { c.on('error', () => {}); c.once('data', () => { c.write(Buffer.from([5, 0])); c.once('data', d => {
  const host = d[3] === 3 ? d.slice(5, 5 + d[4]).toString() : d[3] === 1 ? [...d.slice(4, 8)].join('.') : '::1', port = d.readUInt16BE(d.length - 2); log('proxy ' + host + ':' + port);
  const s = net.connect(port, host, () => { c.write(Buffer.from([5, 0, 0, 1, 0, 0, 0, 0, 0, 0])); c.pipe(s); s.pipe(c); }); s.on('error', () => c.destroy()); }); }); }).listen(1099, '127.0.0.1');
'@
$node = Start-Process node -ArgumentList 'C:\pv\site.js' -PassThru -WindowStyle Hidden
function Lees($kop) { Say "--- $kop"; if (Test-Path C:\pv\log.txt) { Get-Content C:\pv\log.txt | ? { $_ -notmatch 'proxy' -or $_ -match 'example' } | select -Last 6 | % { Say "  $_" }; Remove-Item C:\pv\log.txt } }

Say '== versleutelde DNS'
ipconfig /flushdns | Out-Null
Zet '{"SettingsVersion":13,"AutoUpdateEngine":false,"AutoUpdateApp":false,"IctBasics":false,"FilterLists":[],"SecureDns":"quad9","HomePage":"https://start.transparentbrowser.internal/"}'; Begin
Go 'https://example.com/'; sleep 8; Say "met quad9: $(Status)"; Shot 'pv-dns'
Say "windows kent example.com: $([bool](Get-DnsClientCache -ErrorAction SilentlyContinue | ? { $_.Entry -like '*example.com*' }))"
Go 'http://localhost:8403/'; sleep 6; Say "thuis met quad9: $(Status)"
Go 'https://bestaat-echt-niet-fw3.com/'; sleep 8; Say "onbekend: $(Status)"
Click (Nm (Main) 'Settings'); sleep 3; $w = DWin 'Settings'; Say "user-agent weg: $(-not (Id $w 'AgentBox')) downloadmap weg: $(-not (Id $w 'DownloadBox'))"; Shot 'pv-instel'
$c = Id $w 'Categories'; $li = $c.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | ? { $_.Current.Name -like 'Security' } | select -First 1; if ($li) { $li.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }; sleep 1; Shot 'pv-dnskeuze'
$d = Id $w 'DnsBox'; if ($d) { $d.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); sleep 1; Shot 'pv-dnslijst'; $x = $d.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))); Say "diensten: $($x.Count)"; $x[5].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Val $w 'DnsAddressBox' 'https://127.0.0.1:9/dns-query'; Shot 'pv-dnseigen' } else { Say 'FOUT geen keuze voor DNS' }
Click (Nm $w 'Save'); sleep 14; Say "kapotte dienst: $(Status)"
Go 'https://www.python.org/'; sleep 10; Say "site bij kapotte dienst: $(Status)"; Shot 'pv-kapot'

Say '== vpn met schone cookies en engels'
Zet '{"SettingsVersion":13,"AutoUpdateEngine":false,"AutoUpdateApp":false,"IctBasics":false,"FilterLists":[],"VpnMode":1,"ProxyAddress":"socks5://127.0.0.1:1099","VpnEnglish":true,"Edge":{"Language":"nl-BE"}}'; Begin
Go 'http://localhost:8403/'; sleep 6; Go 'http://localhost:8403/?2'; sleep 6; Lees 'zonder vpn'
function Schakel($antwoord) { Click (Id (Main) 'VpnButton'); sleep 1; Click (El $A::RootElement $A::AutomationIdProperty 'VpnToggleButton'); sleep 2; if ($antwoord) { $d = DWin 'VPN and cookies' 10; Say "vraag: $([bool]$d)"; Shot 'pv-vraag'; if ($d) { Click (Id $d $antwoord) } }; sleep 20 }
Schakel '2'; Say "na cancel: $((Id (Main) 'VpnButton').Current.Name)"; Lees 'cancel'
Schakel '6'; Say "na yes: $((Id (Main) 'VpnButton').Current.Name) $(Status)"; Go 'http://localhost:8403/?3'; sleep 6; Lees 'met vpn, schoon'; Go 'https://example.com/'; sleep 6; Lees 'langs de vpn'; Go 'http://localhost:8403/?4'; sleep 6; Lees 'vpn, tweede bezoek'
Schakel $null; Go 'http://localhost:8403/?5'; sleep 6; Lees 'vpn uit'
Schakel '7'; Go 'http://localhost:8403/?6'; sleep 6; Lees 'vpn aan, cookies houden'
Zet '{"SettingsVersion":13,"AutoUpdateEngine":false,"AutoUpdateApp":false,"IctBasics":false,"FilterLists":[],"VpnMode":1,"ProxyAddress":"socks5://127.0.0.1:1099","VpnCookies":"clean","ProtectedCookieSites":["localhost"]}'; Begin
Go 'http://localhost:8403/'; sleep 4; Go 'http://localhost:8403/?a'; sleep 4; Lees 'beschermd, voor'
foreach ($r in 1..3) { Schakel $null; Go 'http://localhost:8403/?b'; sleep 5; $na = Get-Content C:\pv\log.txt; Say "beschermd ${r}: koek terug=$([bool]($na -match 'koek=bezoeker')) koek verloren=$([bool]($na -match 'koek=geen')) opslag weg=$([bool]($na -match 'opslag=null'))"; Remove-Item C:\pv\log.txt; Schakel $null; Go 'http://localhost:8403/?c'; sleep 4; Remove-Item C:\pv\log.txt -ErrorAction SilentlyContinue }
Click (Id (Main) 'VpnButton'); sleep 1; Shot 'pv-vpnknop'; $k = Nm $A::RootElement 'VPN settings'; if (-not $k) { $k = El $A::RootElement $A::AutomationIdProperty 'VpnSettingsButton' }; if ($k) { Click $k; sleep 2; Shot 'pv-vpnvenster'; Toets '{ESC}'; sleep 1 }

Say '== afdrukken'
function Papier($dicht) { $d = $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ClassNameProperty, '#32770'))) | ? { $_.Current.Name -eq 'Print' } | select -First 1; if (-not $dicht) { return [bool]$d }; if ($d) { MuisOp (Nm $d 'Cancel') } }
Go 'http://localhost:8403/?druk'; sleep 6; $m = (Main).Current.BoundingRectangle
Toets '^p'; $w = DWin 'Print' 10; Say "ctrl+p eigen venster: $([bool]$w)"; Shot 'pv-print'
if ($w) { Click (Id $w 'PdfButton'); $s = DWin 'Save page' 10; Say "daarna bewaren: $([bool]$s) pdf=$((Id $s 'PdfChoice').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected)"; Click (Id $s 'SaveButton'); sleep 8; Say "pdf: $((Id $s 'SaveState').Current.Name)"; Click (Id $s 'CloseSaveButton'); sleep 1 }
Toets '^p'; $w = DWin 'Print' 10; if ($w) { Click (Id $w 'PaperButton'); sleep 6; Shot 'pv-papier'; Say "papier: windows-venster=$(Papier)"; Papier $true; sleep 3; Say "gesloten: $(-not (Papier))" }
Muis ($m.X + 200) ($m.Y + 320); sleep 7; Shot 'pv-site'; Say "knop op de site: windows-venster=$(Papier)"; Papier $true; sleep 2

$p.Kill(); $node.Kill()
Klaar @('^met quad9: Loaded', '^windows kent example.com: False', '^thuis met quad9: Loaded', '^onbekend: .*cannot be found', '^user-agent weg: True downloadmap weg: True', '^diensten: 6', '^kapotte dienst: .*encrypted DNS', '^site bij kapotte dienst: .*encrypted DNS', '^vraag: True', '^beschermd 1: koek terug=True koek verloren=False opslag weg=True', '^beschermd 2: koek terug=True koek verloren=False opslag weg=True', '^beschermd 3: koek terug=True koek verloren=False opslag weg=True', '^ctrl\+p eigen venster: True', '^daarna bewaren: True pdf=True', '^pdf: .*stored encrypted', '^papier: windows-venster=True', '^gesloten: True', '^knop op de site: windows-venster=True')
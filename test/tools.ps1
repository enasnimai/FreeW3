# De knop Tools: elk hulpmiddel, slepen naar de werkbalk, land en provider, en de lektest met VPN.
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
function Go($u) { (Id (Main) 'AddressBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($u); Click (Nm (Main) 'Ga') }
function Buttons { ('AdBlockButton','VpnButton','PrivacyButton','StrictModeButton','EngineButton','BackButton','ForwardButton','FavoriteButton' | % { $b = Id (Main) $_; "$($b.Current.Name)[$($b.Current.IsEnabled)]" }) -join ' ' }
function Pro($aan) { $b = Id (Main) 'StrictModeButton'; if (($b.Current.Name -eq 'Pro: AAN') -ne $aan) { Click $b; sleep 2 } }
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
Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 2
New-Item -ItemType Directory -Force $data | Out-Null
[IO.File]::WriteAllText("$data\settings.json", '{"HomePage":"https://example.com/","AutoUpdateEngine":false,"SettingsVersion":10,"PrivacyEnabled":false,"ProMode":true}', $enc)
$p = Start-Process $exe -PassThru; sleep 30; Say "start: $(Status)"
function Any($id, $n = 10) { for ($i=0; $i -lt $n; $i++) { $e = Id $A::RootElement $id; if ($e) { return $e }; sleep -m 400 } }
function Pagina($naam, $n = 20) { for ($i=0; $i -lt $n; $i++) { $e = (Main).FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $naam))) | ? { $_.Current.AutomationId -like 'Page_*' } | select -First 1; if ($e) { return $e }; sleep -m 400 } }
function Dicht { (Id (Main) 'AddressBox').SetFocus(); [System.Windows.Forms.SendKeys]::SendWait('^w'); sleep 1 }
function Rijen($w) { $w.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ClassNameProperty, 'ListViewItem'))) | % { $_.Current.Name } }
function Tool($id, $naam, $in, $wacht, $max = 14) {
  Click (Id (Main) 'ToolsButton'); Click (Any "Tool_$id"); $w = Pagina $naam; if (-not $w) { Say "FOUT venster $naam"; return }
  foreach ($k in $in.Keys) { if ($k -eq 'password') { (Id $w "In_$k").SetFocus(); [System.Windows.Forms.SendKeys]::SendWait($in[$k]) } else { Val $w "In_$k" $in[$k] } }
  $b = Nm $w 'Starten'; if ($b) { Click $b }
  for ($i=0; $i -lt $wacht*2; $i++) { sleep -m 500; if (Nm $w 'Starten') { break } }
  Say "== ${id}: $((Id $w 'StateText').Current.Name)"; Rijen $w | select -First $max | % { Say "   $_" }
  if ($id -in 'ping','dns','tls','leak','connections') { Shot "tool-$id" }
  $s = Nm $w 'Stoppen'; if ($s) { Click $s; sleep 1; Say "   gestopt: $((Id $w 'StateText').Current.Name)" }
  Dicht; sleep -m 500
}
Click (Id (Main) 'ToolsButton'); sleep 2; Shot 'menu'; Say "in het menu: $(($A::RootElement.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.AutomationId -like 'Tool_*' }).Count)"; Click (Id (Main) 'ToolsButton'); sleep 1
$gw = (Get-NetRoute -DestinationPrefix '0.0.0.0/0' | select -First 1).NextHop
Tool 'ping' 'Ping' @{host='127.0.0.1'} 6; Tool 'route' 'Traceroute' @{host='example.com'} 25 6
Tool 'dns' 'DNS-opzoeking' @{host='hln.be';own='8.8.4.4'} 8; Tool 'ports' 'Poorttest' @{host='localhost';ports='130-140,445,3389,5985'} 10
$ip = (Get-NetIPAddress -AddressFamily IPv4 | ? InterfaceAlias -like 'vEthernet*' | select -First 1).IPAddress; Tool 'lan' 'Toestellen in je netwerk' @{net="$ip/28"} 20
Tool 'connections' 'Open verbindingen' @{} 60 6; Tool 'tls' 'Certificaat en TLS' @{host='hln.be'} 25; Tool 'tls' 'Certificaat en TLS' @{host='expired.badssl.com'} 25 4; Tool 'tls' 'Certificaat en TLS' @{host='smtp.gmail.com';port='465'} 25 3
Tool 'http' 'HTTP-headers en redirects' @{host='http://github.com'} 15 40; Tool 'wol' 'Wake-on-LAN' @{mac='00-11-32-AB-CD-EF'} 5; Tool 'subnet' 'Subnetcalculator' @{} 3
Tool 'wifi' 'Wifi in de buurt' @{} 8; Tool 'whois' 'Whois' @{host='www.hln.be'} 15 30; Tool 'whois' 'Whois' @{host='example.com'} 15; Tool 'whois' 'Whois' @{host='8.8.8.8'} 15
Tool 'network' 'Netwerk achter een IP' @{host='1.1.1.1'} 25; Tool 'places' 'Land en provider' @{host='195.130.130.1'} 40; Tool 'password' 'Gelekt wachtwoord' @{password='password123'} 10; Tool 'score' 'Beveiligingsscore van een site' @{host='mozilla.org'} 40
Tool 'speed' 'Snelheid in je netwerk (iperf3)' @{host='127.0.0.1'} 10; Tool 'leak' 'Lektest' @{} 60
Say '== vraag claude'
function Tabs { ((Id (Main) 'TabList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | % { $_.Current.Name }) -join ' | ' }
function Vraag($id, $naam, $in, $mask) { Click (Id (Main) 'ToolsButton'); Click (Any "Tool_$id"); $w = Pagina $naam; foreach ($k in $in.Keys) { Val $w "In_$k" $in[$k] }; Click (Id $w 'AskButton'); sleep 1; Say "zonder resultaat: $((Id $w 'StateText').Current.Name)"; Click (Nm $w 'Starten'); for ($i=0; $i -lt 40; $i++) { sleep -m 500; if (Nm $w 'Starten') { break } }
  if (-not $mask) { (Id $w 'MaskBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }; Shot "vraag-$id"; Click (Id $w 'AskButton'); sleep 10; $c = Get-Clipboard -Raw; Say "$id tabs: $(Tabs) status=$(Status)"; $c.Substring($c.LastIndexOf('<resultaat>')) -split "`n" | % { Say "   $_" }; sleep 1 }
Vraag 'lan' 'Toestellen in je netwerk' @{net="$ip/28"} $true; Shot 'claude-tool'; Click (Id (Main) 'ToolsButton'); Click (Any 'Tool_lan'); sleep 2; $w = Pagina 'Toestellen in je netwerk'; if ($w) { $rij = (Id $w 'Results').FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))) | select -First 1; $rr = $rij.Current.BoundingRectangle; Muis ($rr.X+30) ($rr.Y+10); [M]::mouse_event(8,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(16,0,0,0,[UIntPtr]::Zero); sleep 2; Shot 'lan-menu'; $mi = $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::MenuItem))); Say "toestel $($rij.Current.Name): $(($mi | % { $_.Current.Name }) -join ' | ')"; Click ($mi | ? { $_.Current.Name -like 'SSH*' } | select -First 1); sleep 3; Say "ssh naar: $(Val (Main) 'HostBox')"; [System.Windows.Forms.SendKeys]::SendWait('^w'); sleep 2 } else { Say 'toestelmenu: pagina niet open' }
 Vraag 'subnet' 'Subnetcalculator' @{net='10.20.30.0/24'} $false
Click (Id (Main) 'ToolsButton'); sleep 1; Say "zonder regel op het klembord: knop=$([bool](Id $A::RootElement 'AdviceButton'))"; Click (Id (Main) 'ToolsButton'); sleep 1
Set-Clipboard '`ports host=[IP-1] ports="22, 80"`'; Click (Id (Main) 'ToolsButton'); sleep 1; Shot 'menu-voorstel'; Click (Any 'AdviceButton'); $w = Pagina 'Poorttest'; sleep 1; Say "voorstel: host=$(Val $w 'In_host') ports=$(Val $w 'In_ports') status=$((Id $w 'StateText').Current.Name) gestart=$([bool](Nm $w 'Stoppen'))"; Dicht; Set-Clipboard 'leeg'
Say '== klikken op tabbladen'; function Items { (Id (Main) 'TabList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) }
function Actief { (Items | ? { $_.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected }).Current.Name }
foreach ($n in 0,1,2) { $r = (Items)[$n].Current.BoundingRectangle; Muis ($r.X + 40) ($r.Y + $r.Height/2); sleep 1; Say "klik op $((Items)[$n].Current.Name): actief=$(Actief)" }
Say '== tabblad slepen'; $t0 = Tabs; $lijst = Id (Main) 'TabList'; $items = $lijst.FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))); Say "voor: $t0"
function Mid2($e) { $r = $e.Current.BoundingRectangle; ,@([int]($r.X + 40), [int]($r.Y + $r.Height/2)) }
$a1 = Mid2 $items[1]; $b1 = Mid2 $items[0]; Drag $a1[0] $a1[1] $b1[0] $b1[1]; Say "verplaatst: $(Tabs)"; $items = $lijst.FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
$i = 0; foreach ($x in $items) { if ($x.Current.Name -like '*Example*' -or $x.Current.Name -like 'example.com') { $site = $x }; if ($x.Current.Name -like 'Subnet*') { $tool = $x } }
$a1 = Mid2 $site; Drag $a1[0] $a1[1] ($a1[0]+60) ($a1[1]+330); sleep 3; function Los($naam) { Win "$naam — FreeW3" }; $f = Los 'Example*'; if (-not $f) { $f = Los 'example*' }; Say "los: $([bool]$f) '$($f.Current.Name)' tabs=$(Tabs) adres=$(Val $f 'AddressBox')"; Shot 'los-tab'
(Id $f 'AddressBox').SetFocus(); Val $f 'AddressBox' 'https://example.com/?los'; [System.Windows.Forms.SendKeys]::SendWait('{ENTER}'); sleep 5; Say "surfen in los venster: $(Val $f 'AddressBox') vorige=$((Id $f 'BackButton').Current.IsEnabled)"
Click (Id (Main) 'PrivacyButton'); sleep 15; $f = Los '*xample*'; Say "na herstart van de motor: los=$([bool]$f) adres=$(Val $f 'AddressBox') $(Tabs)"
$f = Los '*xample*'; Click (Id $f 'DockButton'); sleep 4; Say "terug: los=$([bool](Los '*xample*')) $(Tabs) adres=$(Address)"; Shot 'terug-tab'
$items = (Id (Main) 'TabList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))); $tool = $items | ? { $_.Current.Name -like 'Subnet*' } | select -First 1; $a1 = Mid2 $tool; Drag $a1[0] $a1[1] ($a1[0]) ($a1[1]+300); sleep 2; $f = Los 'Subnet*'; Say "tool los: $([bool]$f) rijen=$((Rijen $f | measure).Count)"; $f.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); sleep 2; Say "venster gesloten: $(Tabs) browser draait=$(-not $p.HasExited)"
Click (Id (Main) 'ToolsButton'); Click (Any 'Tool_password'); $w = Pagina 'Gelekt wachtwoord'; sleep 1; Say "claude bij wachtwoord: $([bool](Id $w 'AskButton'))"; Dicht; sleep 1
Say '== tools in tabs'; Click (Id (Main) 'PrivacyButton'); sleep 15; Say "privacy uit: $(Tabs)"; Click (Id (Main) 'ToolsButton'); Click (Any 'Tool_ping'); $w = Pagina 'Ping'; Val $w 'In_host' '127.0.0.1'; Click (Nm $w 'Starten'); sleep 3; Say "tabs: $(Tabs)"; Click (Id (Main) 'PrivacyButton'); sleep 15; $w = Pagina 'Ping'; Say "na herstart van de motor: $(Tabs) loopt nog=$([bool](Nm $w 'Stoppen')) $((Rijen $w | select -Last 1))"; Shot 'toolstab'
Go 'https://example.com/?naast'; sleep 6; Say "adres vanuit tool: $(Tabs) $(Address)"; Click (Id (Main) 'ToolsButton'); Click (Any 'Tool_ping'); sleep 1; Say "tweede keer openen: $(Tabs) $((Rijen (Pagina 'Ping') | select -Last 1))"; Dicht; Say "na sluiten: $(Tabs)"
Say '== vpn-knop'; Click (Id (Main) 'VpnButton'); sleep 1; Say "$((Any 'VpnText').Current.Name -replace '\s+',' ') / $((Any 'VpnToggleButton').Current.Name) / $((Any 'VpnSettingsButton').Current.Name)"; Shot 'vpnpaneel'; (Any 'VpnSettingsButton').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); sleep 2; Shot 'vpninstellingen'; [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); sleep 1
(Id (Main) 'TabList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1
Say "mac bewaard: $((Get-Content "$data\settings.json" -Raw) -match '00-11-32-AB-CD-EF')  wachtwoord op schijf: $([bool](Get-ChildItem $data -Filter *.json | sls 'password123'))"
Say '== slepen'
function Mid($e) { $r = $e.Current.BoundingRectangle; ,@([int]($r.X + $r.Width/2), [int]($r.Y + $r.Height/2)) }
function Snel { ((Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).ToolShortcuts -join ',') + ' | knoppen: ' + (((Main).FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.AutomationId -like 'Snel_*' } | % { $_.Current.Name }) -join ', ') }
function Sleep3($id, $doel, $dx) { Click (Id (Main) 'ToolsButton'); $m = Mid (Any "Tool_$id"); sleep 1; $d = Mid (Id (Main) $doel); Drag $m[0] $m[1] ($d[0] + $dx) $d[1]; sleep 1 }
Sleep3 'ping' 'ToolsButton' 0; Say "ping gesleept: $(Snel)"; Sleep3 'dns' 'Snel_ping' 30; Say "dns erachter: $(Snel)"; Sleep3 'whois' 'Snel_ping' -30; Say "whois vooraan: $(Snel)"; Shot 'snel'
$a1 = Mid (Id (Main) 'Snel_whois'); $b1 = Mid (Id (Main) 'Snel_dns'); Drag $a1[0] $a1[1] ($b1[0]+30) $b1[1]; Say "whois achteraan: $(Snel)"
$a1 = Mid (Id (Main) 'Snel_ping'); Drag $a1[0] $a1[1] ($a1[0]) ($a1[1]+300); Say "ping eraf: $(Snel)"
$a1 = Mid (Id (Main) 'Snel_dns'); [void][M]::SetCursorPos($a1[0], $a1[1]); sleep -m 200; [M]::mouse_event(2,0,0,0,[UIntPtr]::Zero); 1..8 | % { [void][M]::SetCursorPos($a1[0], $a1[1]+$_*30); sleep -m 40 }; Shot 'slepend'; [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); sleep -m 300; [M]::mouse_event(4,0,0,0,[UIntPtr]::Zero); sleep 1; Say "escape: $(Snel)"
Click (Id (Main) 'Snel_dns'); $w = Pagina 'DNS-opzoeking'; Say "snelkoppeling opent: $([bool]$w) voorstel=$(Val $w 'In_host')"; Dicht
Pro $false; sleep 1; Say "basic: $(Snel) | knop Tools: $([bool](Id (Main) 'ToolsButton'))"; Shot 'snel-basic'
$a1 = Mid (Id (Main) 'Snel_whois'); $b1 = Mid (Id (Main) 'Snel_dns'); Drag $a1[0] $a1[1] ($b1[0]-30) $b1[1]; Say "basic, whois vooraan: $(Snel)"
Click (Id (Main) 'Snel_dns'); $w = Pagina 'DNS-opzoeking'; Say "basic, snelkoppeling opent: $([bool]$w)"; Dicht
Say '== land en provider in het netwerkpaneel'; Pro $true; (Id (Main) 'TrafficTab').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 5; Say "expert: $(Status) / $((Id (Main) 'StepButton').Current.Name)"; Go 'https://example.com/?a'; sleep 5; Say "vraagt niets: $(-not (Dlg 'Verzoek beoordelen' 2)) $(Status)"
(Id (Main) 'TrafficList').FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | select -First 6 | % { Say "   $($_.Current.Name)" }
$it = (Id (Main) 'TrafficList').FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.Name -like '*example.com/?a*' } | select -First 1; $it.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; (Val (Main) 'TrafficDetail') -split "`r`n" | select -First 12 | % { Say "   detail: $_" }; Shot 'verbose'
Say '== stap voor stap'; Click (Id (Main) 'StepButton'); Go 'https://example.com/?b'; $d = Dlg 'Verzoek beoordelen'; Say "vraagt: $(Val $d 'UrlBox')"; Click (Nm $d 'Toestaan'); sleep 1; $d = Dlg 'Verzoek beoordelen' 6; if ($d) { Click (Nm $d 'Verder zonder stappen') } else { Click (Id (Main) 'StepButton') }; sleep 2; Say "na: $((Id (Main) 'StrictModeButton').Current.Name) $((Id (Main) 'StepButton').Current.Name)"
Click (Id (Main) 'StepButton'); Go 'https://example.com/onthouden'; $d = Dlg 'Verzoek beoordelen'; (Id $d 'RememberBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); Click (Nm $d 'Annuleren / blokkeren'); sleep 2; Click (Id (Main) 'StrictModeButton'); sleep 2
Say '== geschiedenis'
function Regels { $h = Id (Main) 'HistoryPage'; Rijen $h }
function Soort($n) { $c = Id (Main) 'KindBox'; $c.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); sleep -m 500; $c.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))[$n].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); $c.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse(); sleep 1 }
function Kies($wat) { ((Id (Main) 'HistoryPage').FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ClassNameProperty, 'ListViewItem'))) | ? { $_.Current.Name -like $wat } | select -First 1).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1 }
Click (Id (Main) 'HistoryButton'); sleep 2; Say "$((Id (Main) 'ModeText').Current.Name)"; foreach ($n in 1..4) { Soort $n; Say "soort ${n}: $((Id (Main) 'StateText').Current.Name)"; Regels | select -First 5 | % { Say "   $_" } }; Shot 'gesch-keuzes'
Kies '*onthouden*'; Click (Id (Main) 'RemoveButton'); sleep 1; Say "keuze weg: $((Regels | measure).Count) op schijf: $((Get-Content "$data\permissions.json" -Raw) -replace '\s+','')"
Soort 3; Kies '*Pro-sessie*'; Say "sessie: $((Val (Main) 'DetailBox').Length) tekens"; Shot 'gesch-expert'; Soort 2; Kies '*Subnet*10.20.30*'; Say "tool: $(((Val (Main) 'DetailBox') -split "`r`n" | select -First 3) -join ' / ')"; Click (Id (Main) 'OpenButton'); sleep 2; $w = Pagina 'Subnetcalculator'; Say "opnieuw geopend: net=$(Val $w 'In_net')"
Say "privé op schijf: $(Test-Path "$data\geschiedenis.dat")"
Say '== geschiedenis zonder privacy'; Click (Id (Main) 'PrivacyButton'); sleep 15; Go 'https://example.com/?bewaard'; sleep 6; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); for ($i=0; $i -lt 30 -and -not $p.HasExited; $i++) { sleep -m 500 }
Say "bestand: $(Test-Path "$data\geschiedenis.dat") leesbaar: $([bool]([Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes("$data\geschiedenis.dat")) -match 'bewaard'))"
$p = Start-Process $exe -PassThru; sleep 20; (Id (Main) 'AddressBox').SetFocus(); [System.Windows.Forms.SendKeys]::SendWait('^h'); sleep 2; Say "$((Id (Main) 'ModeText').Current.Name)"; Regels | % { Say "   $_" }; Shot 'geschiedenis'
Kies '*bewaard*'; Click (Id (Main) 'OpenButton'); sleep 5; Say "website opnieuw: $(Address)"; (Id (Main) 'AddressBox').SetFocus(); [System.Windows.Forms.SendKeys]::SendWait('^h'); sleep 1; Click (Id (Main) 'ClearButton'); sleep 1; $m = El $A::RootElement $A::NameProperty 'Alles: de hele geschiedenis'; MuisOp $m; $d = DWin 'Geschiedenis wissen'; Say (($d.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -join ' / '); MuisOp (Nm $d 'Yes'); sleep 1; Say "na wissen: $((Regels | measure).Count) $((Id (Main) 'StateText').Current.Name)"
$p.Kill(); sleep 3
Say '== met VPN (eigen SOCKS-proxy op deze machine)'; $px = "$env:TEMP\socks.py"; $pl = "$env:TEMP\socks.log"
@"
import socket,threading,sys
def pipe(a,b):
    try:
        while (d:=a.recv(65536)): b.sendall(d)
    except OSError: pass
    for s in (a,b):
        try: s.shutdown(2)
        except OSError: pass
def go(c):
    try:
        n=c.recv(2)[1]; c.recv(n); c.sendall(b'\x05\x00'); h=c.recv(4)
        host=socket.inet_ntoa(c.recv(4)) if h[3]==1 else c.recv(c.recv(1)[0]).decode() if h[3]==3 else socket.inet_ntop(socket.AF_INET6,c.recv(16))
        port=int.from_bytes(c.recv(2),'big'); open(sys.argv[1],'a').write(f'{host}:{port}\n')
        try: r=socket.create_connection((host,port),10)
        except OSError: c.sendall(b'\x05\x05\x00\x01'+b'\x00'*6); c.close(); return
        c.sendall(b'\x05\x00\x00\x01'+b'\x00'*6); threading.Thread(target=pipe,args=(c,r),daemon=True).start(); pipe(r,c)
    except Exception as e: open(sys.argv[1],'a').write(f'fout {e}\n')
s=socket.socket(); s.bind(('127.0.0.1',1085)); s.listen(99)
while True: threading.Thread(target=go,args=(s.accept()[0],),daemon=True).start()
"@ | Set-Content $px -Encoding ASCII
$py = Start-Process python "$px $pl" -PassThru -WindowStyle Hidden; sleep 2
[IO.File]::WriteAllText("$data\settings.json", '{"HomePage":"https://example.com/","AutoUpdateEngine":false,"SettingsVersion":10,"PrivacyEnabled":true,"ProMode":true,"VpnEnabled":true,"VpnMode":1,"ProxyAddress":"socks5://127.0.0.1:1085"}', $enc)
$p = Start-Process $exe -PassThru; sleep 25; Say "vpn: $(Status) $((Id (Main) 'VpnButton').Current.Name)"; Remove-Item $pl -ErrorAction SilentlyContinue
Tool 'tls' 'Certificaat en TLS' @{host='hln.be'} 25 2; Tool 'http' 'HTTP-headers en redirects' @{host='hln.be'} 15 2; Tool 'score' 'Beveiligingsscore van een site' @{host='mozilla.org'} 40 1; Tool 'network' 'Netwerk achter een IP' @{host='example.com'} 10 2; Tool 'network' 'Netwerk achter een IP' @{host='1.1.1.1'} 25 2; Tool 'whois' 'Whois' @{host='hln.be'} 10 2; Tool 'password' 'Gelekt wachtwoord' @{password='password123'} 10
Tool 'leak' 'Lektest' @{} 60; Say "door de proxy: $((Get-Content $pl | sort -Unique) -join ' ')"
$py.Kill(); sleep 1; Tool 'http' 'HTTP-headers en redirects' @{host='hln.be'} 20 2; $p.Kill()
Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='.NET Runtime'} -MaxEvents 3 -ErrorAction SilentlyContinue | % { Say "CRASH $($_.Message.Substring(0, [Math]::Min(1200, $_.Message.Length)))" }
exit 0

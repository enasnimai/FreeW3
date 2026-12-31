# Torrents door een echte WireGuard-tunnel: de server draait op dezelfde pc, en alles gaat vandaar het internet op.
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
function Kader($titel, $n = 40) { $c = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $titel)), (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window))); for ($i=0; $i -lt $n; $i++) { $alle = @($A::RootElement.FindAll($T::Descendants, $c)); $d = $alle | ? { $kind = $_.FindFirst($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::AutomationIdProperty, '65535'))); $kind -and -not $_.FindFirst($T::Descendants, $c) } | select -First 1; if ($d) { return $d }; sleep -m 500 }; $alle | select -First 1 }
function Vraag($titel, $knop) { $d = Kader $titel; if (-not $d) { Say "FOUT geen venster $titel"; Shot 'none'; return }; sleep 1; MuisOp (El $d $A::AutomationIdProperty $knop); sleep 1 }
function Toets($k) { [System.Windows.Forms.SendKeys]::SendWait($k); sleep 1 }
function Lijst { (Id (Main) 'List').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))) }
function Cellen($id) { (Id (Main) $id).FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))) | % { ($_.FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -join ' ; ' } }
function Rechts($e) { $r = $e.Current.BoundingRectangle; [void][M]::SetCursorPos([int]($r.X + 60), [int]($r.Y + $r.Height / 2)); sleep -m 300; [M]::mouse_event(8,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(16,0,0,0,[UIntPtr]::Zero); sleep 1 }
function Menuutje { $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::MenuItem))) | ? { $_.Current.AutomationId -like 'Torrent*' } }
function Tab($id) { (Id (Main) $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 2 }

Say '== eigen WireGuard-server'
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'; $ProgressPreference = 'SilentlyContinue'
Invoke-WebRequest 'https://download.wireguard.com/windows-client/wireguard-amd64-0.5.3.msi' -OutFile C:\wg.msi -UseBasicParsing
Say "installatie ondertekend: $((Get-AuthenticodeSignature C:\wg.msi).Status)"
Start-Process msiexec -ArgumentList '/i C:\wg.msi /qn DO_NOT_LAUNCH=1' -Wait
$wg = 'C:\Program Files\WireGuard\wg.exe'; $sk = & $wg genkey; $ck = & $wg genkey; function Pub($k) { [IO.File]::WriteAllText('C:\k.txt', "$k`n"); $r = cmd /c "`"$wg`" pubkey < C:\k.txt"; Remove-Item C:\k.txt; $r }; $sp = Pub $sk; $cp = Pub $ck; Say "sleutels: $($sp.Length) $($cp.Length)"
[IO.File]::WriteAllText('C:\fw3srv.conf', "[Interface]`r`nPrivateKey = $sk`r`nListenPort = 51999`r`nAddress = 10.77.0.1/24`r`n`r`n[Peer]`r`nPublicKey = $cp`r`nAllowedIPs = 10.77.0.2/32`r`n")
[IO.File]::WriteAllText('C:\proef.conf', "[Interface]`r`nPrivateKey = $ck`r`nAddress = 10.77.0.2/32`r`nDNS = 1.1.1.1`r`n`r`n[Peer]`r`nPublicKey = $sp`r`nAllowedIPs = 0.0.0.0/0`r`nEndpoint = 127.0.0.1:51999`r`n")
& 'C:\Program Files\WireGuard\wireguard.exe' /installtunnelservice C:\fw3srv.conf; sleep 8
Get-NetIPInterface -AddressFamily IPv4 | Set-NetIPInterface -Forwarding Enabled -ErrorAction SilentlyContinue
try { New-NetNat -Name fw3 -InternalIPInterfaceAddressPrefix 10.77.0.0/24 -ErrorAction Stop | Out-Null; Say 'nat: ja' } catch { Say "nat: $($_.Exception.Message)" }

# De infohash van een echte, vrije torrent: Debian.
Add-Type @"
using System; using System.Text;
public static class Ben { static int Skip(byte[] b, int i) { if (b[i]=='i') { while (b[i]!='e') i++; return i+1; } if (b[i]=='l'||b[i]=='d') { i++; while (b[i]!='e') i=Skip(b,i); return i+1; } int n=0; while (b[i]!=':') n=n*10+b[i++]-'0'; return i+1+n; }
public static string Hash(byte[] b) { int i=1; while (b[i]!='e') { int k=Skip(b,i); string name=Encoding.ASCII.GetString(b,i,k-i); int v=Skip(b,k); if (name=="4:info") { using (var s=System.Security.Cryptography.SHA1.Create()) return BitConverter.ToString(s.ComputeHash(b,k,v-k)).Replace("-","").ToLower(); } i=v; } return ""; } }
"@
$bt = 'https://cdimage.debian.org/debian-cd/current/amd64/bt-cd/'; $naam = [regex]::Match((Invoke-WebRequest $bt -UseBasicParsing).Content, 'debian-[\d.]+-amd64-netinst\.iso\.torrent').Value
Invoke-WebRequest "$bt$naam" -OutFile C:\debian.torrent -UseBasicParsing; $hash = [Ben]::Hash([IO.File]::ReadAllBytes('C:\debian.torrent')); Say "torrent: $naam $hash"

Say '== alleen een magneetlink, met de VPN aan'
Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null
[IO.File]::WriteAllText("$data\settings.json", '{"SettingsVersion":13,"IctBasics":false,"AutoUpdateEngine":false,"AutoUpdateApp":false,"VpnEnabled":true,"VpnMode":0,"WireGuardConfig":"C:\\proef.conf","Torrent":{"MaxDown":400}}', (New-Object Text.UTF8Encoding $false))
$p = Start-Process $exe -PassThru; sleep 30; Say "vpn: $((Id (Main) 'VpnButton').Current.Name)"
Go 'https://example.com/'; sleep 12; Say "surfen door de VPN: $(Status)"; Say "overdracht: $((& $wg show all transfer) -join ' ')"
Menu 'Torrents'; Val (Main) 'MagnetBox' "magnet:?xt=urn:btih:$hash"; Click (Id (Main) 'AddButton'); sleep 3
$d = $null; for ($i = 0; $i -lt 60 -and -not $d; $i++) { sleep 4; $d = DWin 'Choose files' 1; if (-not $d) { $d = Kader 'Add torrent' 1 }; $x = (Lijst | select -First 1); if ($i % 5 -eq 0 -and $x) { Say "na $($i * 4) s: $((Id (Main) 'StateText').Current.Name -replace '\s+',' ')" }; if ($x -and ((Cellen 'List') -match 'debian')) { break } }
Shot 'tv-magneet'; Say "lijst: $((Cellen 'List') -join ' | ')"
foreach ($w in $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)))) { Say "venster: $($w.Current.Name)" }
$w = DWin 'Add torrent' 10; if ($w) { Click (Id $w 'OkButton'); sleep 3 }
sleep 60; $rij = Lijst | select -First 1; $rij.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Tab 'TrackersTab'; Say "trackers: $((Cellen 'TrackerList') -join ' | ')"; Tab 'PeersTab'; Say "bronnen: $(@(Cellen 'PeerList').Count)"; Say "na een minuut: $((Cellen 'List') -join ' | ')"; Shot 'tv-bezig'

Say '== rechtsklik en trackers'
Rechts (Lijst | select -First 1); Say "menu: $((Menuutje | % { $_.Current.Name }) -join ', ')"; Shot 'tv-menu'
$m = Menuutje | ? { $_.Current.AutomationId -eq 'TorrentMenuTrackers' }; if ($m) { Click $m; $w = DWin 'Trackers'; Val $w 'TrackerText' 'onzin'; Click (Id $w 'TrackerSave'); sleep 1; Say "onzin: $((Id $w 'TrackerWrong').Current.Name)"; Val $w 'TrackerText' "udp://tracker.opentrackr.org:1337/announce`r`nhttp://bttracker.debian.org:6969/announce"; Shot 'tv-trackers'; Click (Id $w 'TrackerSave'); sleep 25 } else { Say 'FOUT geen Trackers in het menu' }
Tab 'TrackersTab'; Say "erbij: $((Cellen 'TrackerList') -join ' | ')"; Shot 'tv-trackers-na'
$t1 = (Id (Main) 'TrackerList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))) | ? { ($_.FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -match 'opentrackr' } | select -First 1
if ($t1) { $t1.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); $t1.SetFocus(); sleep 1; Toets '+{F10}'; Shot 'tv-trackermenu'; Say "trackermenu: $((Menuutje | % { $_.Current.Name }) -join ', ')"; $m = Menuutje | ? { $_.Current.AutomationId -eq 'TorrentTrackerDrop' }; if ($m) { Click $m; sleep 6 } } else { Say 'FOUT geen tracker om weg te halen' }; Say "eraf: $((Cellen 'TrackerList') -join ' | ')"

Say '== gaat er iets buiten de tunnel om?'
$pid3 = (Get-Process FreeW3 | select -First 1).Id; $buiten = @(1..10 | % { Get-NetTCPConnection -OwningProcess $pid3 -ErrorAction SilentlyContinue | ? { $_.State -ne 'Listen' -and $_.RemoteAddress -notmatch '^(127\.|::1|0\.0\.0\.0|::$)' } | % { "$($_.RemoteAddress):$($_.RemotePort)" }; sleep 1 } | sort -Unique); Say "rechtstreeks naar buiten: $($buiten.Count) $($buiten -join ' ')"
Say "udp-poorten op alle adressen: $(@(Get-NetUDPEndpoint -OwningProcess $pid3 -ErrorAction SilentlyContinue | ? { $_.LocalAddress -notmatch '^(127\.|::1)' }).Count)"
Say "wireproxy: $([int]((Get-Process wireproxy).WorkingSet64 / 1MB)) MB"
& 'C:\Program Files\WireGuard\wireguard.exe' /uninstalltunnelservice fw3srv; sleep 25; $een = (Cellen 'List') -join ' | '; Say "server weg: $een"; $buiten = @(1..10 | % { Get-NetTCPConnection -OwningProcess $pid3 -ErrorAction SilentlyContinue | ? { $_.State -ne 'Listen' -and $_.RemoteAddress -notmatch '^(127\.|::1|0\.0\.0\.0|::$)' } | % { "$($_.RemoteAddress):$($_.RemotePort)" }; sleep 1 } | sort -Unique); Say "zonder tunnel naar buiten: $($buiten.Count) $($buiten -join ' ')"
$p.Kill(); Remove-NetNat -Name fw3 -Confirm:$false -ErrorAction SilentlyContinue
Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='.NET Runtime' } -MaxEvents 2 -ErrorAction SilentlyContinue | % { Say "FOUT crash: $($_.Message.Substring(0,[Math]::Min(900,$_.Message.Length)) -replace '\s+',' ')" }
Klaar @('nat: ja', 'surfen door de VPN: Loaded', 'na een minuut: .*debian', 'trackers: .*DHT ; on, through the VPN: \d+ answers', 'bronnen: [1-9]', 'menu: .*Trackers', 'onzin: This is not a tracker', 'erbij: .*opentrackr', 'eraf: (?!.*opentrackr)', 'rechtstreeks naar buiten: 0', 'zonder tunnel naar buiten: 0')

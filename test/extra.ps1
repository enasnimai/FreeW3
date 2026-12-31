# VLC toevoegen en afspelen uit de container, torrents en IRC.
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

function Sluit { [void](Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); for ($i=0; $i -lt 60; $i++) { if (-not (Get-Process FreeW3 -ErrorAction SilentlyContinue)) { break }; sleep 1 }; Say "   gesloten na $i s" }
function Main { Win 'FreeW3 Browser*' }
function Slot { DWin 'FreeW3 is locked' 60 }
function Open1($w, $id, $tekst) { Val $w $id $tekst; Click (Id $w 'OpenButton'); sleep 5 }
function Toets($k) { [System.Windows.Forms.SendKeys]::SendWait($k); sleep 1 }
function Inst($id) { Click (Nm (Main) 'Settings'); $w = DWin 'Settings'; (Id $w 'CatAll').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Click (Id $w $id); sleep 2 }
function Lijst { (Id (Main) 'List').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))) | % { $_ } }
function Kies($naam) { $r = Lijst | ? { $_.Current.Name -eq $naam }; if (-not $r) { Say "FOUT $naam niet in de lijst"; return }; $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1 }
function Dialoog($titel, $pad) { $d = Dlg $titel 30; if (-not $d) { Say "FOUT geen venster $titel"; Shot 'none'; return }; sleep 1; Toets ('^a' + $pad.Replace('~','{~}')); Toets '{ENTER}'; sleep 3 }

Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; Zet '{"AutoUpdateEngine":false,"SettingsVersion":12,"FilterLists":[],"IctBasics":false}'
$avi = (Resolve-Path .\test\proef.avi).Path
$irc = Start-Job { $l = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 6667; $l.Start(); while ($true) { $c = $l.AcceptTcpClient(); $s = $c.GetStream(); $r = New-Object IO.StreamReader $s; $w = New-Object IO.StreamWriter $s; $w.AutoFlush = $true; $w.NewLine = "`r`n"
  while ($null -ne ($x = $r.ReadLine())) { [IO.File]::AppendAllText('C:\irc-log.txt', "$x`n"); if ($x -like 'USER *') { $w.WriteLine(':s 001 Robin :Welkom op de proefserver') }; if ($x -like 'JOIN*') { $k = $x.Substring(5); $w.WriteLine(":Robin!u@h JOIN $k"); $w.WriteLine(":s 332 Robin $k :Het onderwerp"); $w.WriteLine(":s 353 Robin = $k :Robin @jan +piet"); $w.WriteLine(":s 366 Robin $k :einde"); $w.WriteLine(":jan!u@h PRIVMSG $k :" + [char]3 + "04Dag Robin"); $w.WriteLine(":jan!u@h PRIVMSG Robin :in het geheim"); $w.WriteLine(":jan!u@h PRIVMSG Robin :" + [char]1 + "VERSION" + [char]1) } } } }
function Menu($naam) { $e = $null; for ($i = 0; $i -lt 6 -and -not $e; $i++) { if (-not (El $A::RootElement $A::AutomationIdProperty 'Tool_help')) { Click (Id (Main) 'ToolsButton') }; sleep 1; $e = $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) | ? { $_.Current.AutomationId -match '^(Tool_|FirewallButton)' -and $_.Current.Name -like $naam } | select -First 1 }; if ($e) { Click $e } else { Say "FOUT niet in de Toolbox: $naam" }; sleep 3 }
$p = Start-Process $exe -PassThru; sleep 20; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); sleep 2
Click (Id (Main) 'ToolsButton'); sleep 1; Shot 'ex-menu'; Toets '{ESC}'
Say '== VLC'
Click (Id (Main) 'FilesButton'); sleep 3; Click (Id (Main) 'ImportButton'); Dialoog 'Import into FreeW3' $avi; sleep 2; Say "lijst: $((Lijst | % { $_.Current.Name }) -join ' | ')"
Kies 'proef.avi'; Click (Id (Main) 'OpenButton'); sleep 4; Say "zonder VLC: $(Status)"
Click (Id (Main) 'VLCAdd'); for ($i=0; $i -lt 90; $i++) { sleep 2; $s = (Id (Main) 'VLCState').Current.Name; if ($s -match 'Added|Could not|Stopped' -or (Id (Main) 'PlayerPage')) { break } }; Say "resultaat: $s; film opent vanzelf: $([bool](Id (Main) 'PlayerPage'))"
Say "op schijf: $([int]((Get-ChildItem "$data\onderdelen\VLC" -Recurse -File | Measure-Object Length -Sum).Sum/1MB)) MB"
Click (Id (Main) 'FilesButton'); sleep 3; Kies 'proef.avi'; Click (Id (Main) 'OpenButton'); sleep 9; Shot 'ex-vlc'; $t1 = (Id (Main) 'TimeText').Current.Name; Say "tijd: $t1; processen: $(@(Get-Process FreeW3).Count); leesbare kopie: $(@(Get-ChildItem "$data\werk" -Recurse -File -ErrorAction SilentlyContinue).Count)"
Click (Id (Main) 'PlayButton'); sleep 2; $a1 = (Id (Main) 'TimeText').Current.Name; sleep 2; Say "pauze houdt: $($a1 -eq (Id (Main) 'TimeText').Current.Name) $a1"; (Id (Main) 'TimeSlider').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue(15000); sleep 2; Say "gesprongen: $((Id (Main) 'TimeText').Current.Name)"; Click (Id (Main) 'PlayButton'); sleep 8; Say "einde: $((Id (Main) 'TimeText').Current.Name)"; Click (Id (Main) 'PlayButton'); sleep 3; Say "opnieuw: $((Id (Main) 'TimeText').Current.Name)"; Shot 'ex-vlc2'
Say '== volledig scherm'
$sch = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
function Maat { $r = (Main).Current.BoundingRectangle; "$([int]$r.X),$([int]$r.Y) $([int]$r.Width)x$([int]$r.Height)" }
function Vol { $r = (Main).Current.BoundingRectangle; $r.X -eq 0 -and $r.Y -eq 0 -and $r.Width -eq $sch.Width -and $r.Height -eq $sch.Height }
$voor = Maat; Say "scherm $($sch.Width)x$($sch.Height); venster $voor"
Click (Id (Main) 'FullButton'); sleep 2; Say "speler vult het scherm: $(Vol) $(Maat); balk weg: $(-not (Id (Main) 'AddressBox'))"; Shot 'vs-speler'; sleep 5; Shot 'vs-stil'
Muis 500 300; sleep 1; Say "bediening terug: $([bool](El $A::RootElement $A::NameProperty 'Exit full screen'))"; Shot 'vs-muis'
Toets '{ESC}'; sleep 2; Say "na Esc zoals voorheen: $($voor -eq (Maat)); $([bool](Id (Main) 'FullButton'))"; Shot 'vs-terug'
$r = (Id (Main) 'PlayerPage').Current.BoundingRectangle; $x = [int]($r.X + $r.Width / 2); $y = [int]($r.Y + $r.Height / 3); foreach ($n in 1,2) { [void][M]::SetCursorPos($x, $y); [M]::mouse_event(2,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(4,0,0,0,[UIntPtr]::Zero); sleep -m 80 }; sleep 2; Say "dubbelklik: $(Vol)"
Toets 'f'; sleep 2; Say "toets F terug: $($voor -eq (Maat))"
(Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Normal'); sleep 1; $klein = Maat; Toets '{F11}'; sleep 2; Say "F11 vanuit klein venster: $(Vol)"; Toets '{F11}'; sleep 2; Say "terug: $($klein -eq (Maat)) $klein $(Maat)"; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); sleep 1
$web = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8598/'); $l.Start(); while ($true) { $c = $l.GetContext(); $c.Response.ContentType = 'text/html'; $b = [Text.Encoding]::UTF8.GetBytes('<title>vol</title><body style="margin:0"><button id=k style="width:100%;height:100vh;font-size:40px" onclick="document.fullscreenElement?document.exitFullscreen():this.requestFullscreen()">maak groot</button>'); $c.Response.OutputStream.Write($b, 0, $b.Length); $c.Response.Close() } }
sleep 3; Toets '^t'; sleep 5; (Id (Main) 'AddressBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('http://localhost:8598/'); Click (Nm (Main) 'Go'); sleep 5
Muis 500 450; sleep 2; Say "site vult het scherm: $(Vol)"; Shot 'vs-site'; Toets '{ESC}'; sleep 2; Say "Esc op de site: $(-not (Vol)) $($voor -eq (Maat))"; Shot 'vs-site-terug'
Muis 500 450; sleep 2; Say "opnieuw groot: $(Vol)"; Toets '{F11}'; sleep 2; Say "F11 stopt ook de site: $(-not (Vol))"; Muis 500 450; sleep 2; Say "daarna kan het weer: $(Vol)"; Toets '^+{TAB}'; sleep 3; Say "ander tabblad: $(-not (Vol))"
Stop-Job $web; Remove-Job $web -Force; foreach ($n in 1..6) { if ((Id (Main) 'PlayerPage') -and -not (Id (Main) 'PlayerPage').Current.IsOffscreen) { break }; Toets '^{TAB}'; sleep 1 }; Say "speler weer voor: $([bool](Id (Main) 'PlayerPage'))"
(Id (Main) 'AddressBox').SetFocus(); Toets '^w'; sleep 4; Say "na sluiten processen: $(@(Get-Process FreeW3).Count)"
Say '== torrents'
Menu 'Torrents'; Say "status: $((Id (Main) 'StateText').Current.Name)"; Val (Main) 'MagnetBox' 'onzin'; Click (Id (Main) 'AddButton'); sleep 1; Say "onzin: $((Id (Main) 'StateText').Current.Name)"
Val (Main) 'MagnetBox' 'magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=Proeftorrent'; Click (Id (Main) 'AddButton'); sleep 3; Say "lijst: $((Lijst | % { $_.Current.Name }) -join ' | ') | $((Id (Main) 'StateText').Current.Name)"; Shot 'ex-torrent'
Say "netwerk zonder VPN: $(@(Get-NetUDPEndpoint -OwningProcess $p.Id -ErrorAction SilentlyContinue).Count) udp, $(@(Get-NetTCPConnection -OwningProcess $p.Id -State Listen -ErrorAction SilentlyContinue).Count) luisterend"
MuisOp (Id (Main) 'VpnBox'); $v = DWin 'Without VPN' 10; Say "waarschuwt: $([bool]$v)"; if ($v) { MuisOp (Nm $v 'Yes') }; sleep 6; Say "status: $((Id (Main) 'StateText').Current.Name)"; Shot 'ex-torrent2'
$r = Lijst | select -First 1; $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; if (-not (Id (Main) 'RemoveButton').Current.IsEnabled) { (Lijst | select -First 1).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep -m 200 }; Click (Id (Main) 'RemoveButton'); MuisOp (Nm (DWin 'Remove torrent' 10) 'Yes'); sleep 5; Say "over: $(@(Lijst).Count)"
Say '== IRC'
Menu 'IRC'; Val (Main) 'ServerBox' 'localhost'; Val (Main) 'NickBox' 'Robin'; Val (Main) 'ChannelsBox' 'proef'; (Id (Main) 'SecureBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); Val (Main) 'PortBox' '6667'; Shot 'ex-irc0'; Click (Id (Main) 'ConnectButton'); sleep 5; Say "status: $((Id (Main) 'StateText').Current.Name)"
Say "tekst: $((Val (Main) 'TextBox') -replace '\s+',' ') | onderwerp: $((Id (Main) 'TopicText').Current.Name)"; Muis 500 630; (Id (Main) 'InputBox').SetFocus(); Toets 'hallo allemaal{ENTER}'; Toets '/me zwaait{ENTER}'; sleep 1; Shot 'ex-irc'; Say "server kreeg: $((Get-Content C:\irc-log.txt) -join ' ; ')"
Sluit; Say "processen over: $(@(Get-Process FreeW3 -ErrorAction SilentlyContinue).Count)"
Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='.NET Runtime' } -MaxEvents 2 -ErrorAction SilentlyContinue | % { Say "crash: $($_.Message.Substring(0,[Math]::Min(900,$_.Message.Length)) -replace '\s+',' ')" }
Weg; Stop-Job $irc
exit 0

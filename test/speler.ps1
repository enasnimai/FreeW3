# De bediening van de speler, een onderdeel dat ontbreekt, foto's bewerken en de torrentpagina.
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
# De smalle kanten naast het beeld: links en rechts, of boven en onder, op 6 punten van de rand.
function Randen($r) { $l = "$(Kleur ($r.X + 6) ($r.Y + $r.Height / 2)) $(Kleur ($r.X + $r.Width - 6) ($r.Y + $r.Height / 2))"; $b = "$(Kleur ($r.X + $r.Width / 2) ($r.Y + 6)) $(Kleur ($r.X + $r.Width / 2) ($r.Y + $r.Height - 6))"; "zijkant $l; boven en onder $b" }
function Beeldvak { $p = (Id (Main) 'PlayerPage').Current.BoundingRectangle; $k = (Id (Main) 'PlayButton').Current.BoundingRectangle; $a = Id (Main) 'RecordButton'; $onder = if ($a -and -not $a.Current.IsOffscreen) { $a.Current.BoundingRectangle.Y - 9 } else { $k.Y - 9 }; New-Object System.Windows.Rect $p.X, $p.Y, $p.Width, ($onder - $p.Y) }
Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null; [IO.File]::WriteAllText("$data\settings.json", '{"SettingsVersion":13,"AutoUpdateEngine":false,"IctBasics":false,"FilterLists":[],"TorrentOnlyVpn":false}', (New-Object Text.UTF8Encoding $false))
[IO.File]::WriteAllText('C:\proef.srt', "1`n00:00:00,000 --> 00:00:19,000`nHallo ondertitel`n")
$foto = New-Object Drawing.Bitmap 400, 300; $g = [Drawing.Graphics]::FromImage($foto); $g.Clear([Drawing.Color]::Orange); $foto.Save('C:\proef.png'); $g.Dispose(); $foto.Dispose()
$p = Start-Process $exe -PassThru; sleep 25; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); sleep 2
Say '== een film zonder VLC'
Click (Id (Main) 'FilesButton'); sleep 3; foreach ($f in (Resolve-Path .\test\proef.avi).Path, 'C:\proef.srt', 'C:\proef.png') { Click (Id (Main) 'ImportButton'); Dialoog 'Import into FreeW3' $f }; Say "lijst: $((Lijst | % { $_.Current.Name }) -join ' | ')"
Kies 'proef.avi'; Click (Id (Main) 'OpenButton'); sleep 4; Say "vraagt om VLC: $(Naam 'TitleText') | uitvoer aangeboden: $([bool](Id (Main) 'ExportButton'))"; Shot 'sp-nodig'
Click (Id (Main) 'VLCAdd'); for ($i = 0; $i -lt 120; $i++) { sleep 2; if (Id (Main) 'PlayerPage') { break }; if ((Naam 'VLCState') -match 'Could not|Stopped') { Say "FOUT $(Naam 'VLCState')"; break } }; sleep 5; Say "opent vanzelf: $([bool](Id (Main) 'PlayerPage')); $(Naam 'TimeText')"; Shot 'sp-speelt'
Say '== zwarte randen'
$r = Beeldvak; Say "licht thema: $(Randen $r); midden $(Kleur ($r.X + $r.Width / 2) ($r.Y + $r.Height / 2))"
# De film duurt maar 20 seconden; is hij gedaan, dan opnieuw.
function Speel { $k = Id (Main) 'PlayButton'; if ($k.Current.Name -and (Naam 'TimeText') -match '^0:(19|20) /') { Click $k; sleep 2 } }
Say '== Advanced'
(Id (Main) 'AdvancedButton').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep 1; Shot 'sp-advanced'
$tijd = (Id (Main) 'TimeSlider').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern); $tijd.SetValue(2000); sleep 1
Click (Id (Main) 'PictureButton'); sleep 3; Say "beeld bewaard: $(Status)"
$tijd.SetValue(3000); sleep 1; Click (Id (Main) 'RecordButton'); sleep 4; Say "knop tijdens opnemen: $(Naam 'RecordButton')"; Click (Id (Main) 'RecordButton'); sleep 8; Say "opname bewaard: $(Status)"
Zet2 'SpeedBox' ('2' + [char]0xD7); Speel; $tijd.SetValue(1000); sleep 1; $v1 = $tijd.Current.Value; sleep 3; Say "snelheid 2: $([Math]::Round(($tijd.Current.Value - $v1) / 3000, 1))"; Zet2 'SpeedBox' ('1' + [char]0xD7)
Click (Id (Main) 'LinesButton'); $w = DWin 'Subtitle file' 10; Shot 'sp-ondertitel'; if ($w) { $o = Nm $w 'proef.srt'; if ($o) { try { $o.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch { MuisOp $o } }; Toets '{ENTER}' }; sleep 2; Say "ondertitels: $(Status)"
Click (Id (Main) 'AudioLaterButton'); Say "geluid: $(Naam 'AudioLateText')"
Zet2 'AspectBox' '1:1'; Speel; $tijd.SetValue(2000); sleep 2; $r = Beeldvak; Say "vierkant: $(Randen $r)"; Shot 'sp-vierkant'; $tijd.SetValue(19000); sleep 4; Zet2 'AspectBox' '4:3'; sleep 3; $r = Beeldvak; Say "vorm na het einde: $(Randen $r)"; Shot 'sp-einde'; $tijd.SetValue(3000); sleep 2; Say "terug na het einde: $(Naam 'TimeText')"
(Id (Main) 'TuneCheck').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep 1; Shot 'sp-beeldgeluid'; Click (Id (Main) 'ResetButton'); sleep 1; Say "terug naar gewoon: $(Naam 'AudioLateText')"
Zet2 'AspectBox' '1:1'; (Id (Main) 'AdvancedButton').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep 1
Speel; $tijd.SetValue(2000); Click (Id (Main) 'FullButton'); sleep 5; $s = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; Say "volledig scherm: $(Randen $s)"; Shot 'sp-vol'; Muis 500 300; Shot 'sp-vol-balk'; Toets '{ESC}'; sleep 2
Click (Id (Main) 'FilesButton'); sleep 3; $n = @(Lijst | % { $_.Current.Name }); Say "in Files: $($n -join ' | ')"
$opname = $n | ? { $_ -match '\.(ts|mkv)$' } | select -First 1; if ($opname) { Kies $opname; Click (Id (Main) 'OpenButton'); sleep 8; Say "opname speelt: $(Naam 'TimeText')"; Shot 'sp-opname' } else { Say 'FOUT geen opname in Files' }
Say '== foto bewerken'
Click (Id (Main) 'FilesButton'); sleep 3; Kies 'proef.png'; Click (Id (Main) 'OpenButton'); sleep 6; Shot 'sp-foto'; Say "knoppen: $((@('Adjust','Sharpen','Arrow','Text','Blur','Black out') | ? { Nm (Main) $_ }) -join ', ')"
MuisOp (Nm (Main) 'Black out'); sleep 1; $r = (Id (Main) 'BrowserHost').Current.BoundingRectangle; if (-not $r.Width) { $r = (Main).Current.BoundingRectangle }; $x = $r.X + $r.Width / 2; $y = $r.Y + $r.Height / 2 + 30; Say "voor: $(Kleur $x $y)"; Drag ($x - 60) ($y - 40) ($x + 60) ($y + 40); [void][M]::SetCursorPos(5, 5); sleep 1; Say "na: $(Kleur $x $y)"; Shot 'sp-zwart'
Say '== torrents'
Menu 'Torrents'; Say "grenzen: $(Val (Main) 'MaxDownBox') $(Val (Main) 'MaxUpBox') $(Val (Main) 'MaxDownloadsBox') $(Val (Main) 'MaxSeedsBox')"
(Id (Main) 'MaxDownBox').SetFocus(); Val (Main) 'MaxDownBox' '1500'; Toets '{ENTER}'; Say "ingesteld: $((Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).Torrent.MaxDown)"; Val (Main) 'MaxDownBox' 'x'; Toets '{ENTER}'; Say "onzin geweigerd: $(Val (Main) 'MaxDownBox')"
Val (Main) 'MagnetBox' "magnet:?xt=urn:btih:$(-join (1..40 | % { '{0:x}' -f (Get-Random -Maximum 16) }))&dn=Proeftorrent"; Click (Id (Main) 'AddButton'); sleep 3; $w = DWin 'Add torrent' 4; if ($w) { Click (Id $w 'OkButton'); sleep 2 }
(Lijst | select -First 1).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Zet2 'PriorityBox' 'Priority: high'
function Stand { ((Lijst | select -First 1).FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -join ', ' }
Say "voorrang: $(Stand)"; Shot 'sp-torrent'; sleep 75; Say "na een minuut: $(Stand) | $(Naam 'StateText')"
(Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Normal'); (Main).GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern).Resize(760, 700); sleep 2; $m = (Main).Current.BoundingRectangle; $k = (Id (Main) 'SettingsButton').Current; Say "smal venster, Settings in beeld: $($m.Contains($k.BoundingRectangle) -and -not $k.IsOffscreen)"; Shot 'sp-smal'
Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='.NET Runtime' } -MaxEvents 2 -ErrorAction SilentlyContinue | % { Say "FOUT crash: $($_.Message.Substring(0,[Math]::Min(900,$_.Message.Length)) -replace '\s+',' ')" }
$p.Kill(); sleep 3; Remove-Item $data, C:\proef.srt, C:\proef.png -Recurse -Force -ErrorAction SilentlyContinue
Klaar @('vraagt om VLC: proef.avi needs VLC \| uitvoer aangeboden: True', 'opent vanzelf: True', 'vierkant: zijkant 0,0,0 0,0,0; boven en onder (?!32,32,32)', 'vorm na het einde: zijkant 0,0,0 0,0,0; boven en onder (?!32,32,32)', 'terug na het einde: 0:0[3-9]', 'volledig scherm: zijkant 0,0,0 0,0,0; boven en onder (?!32,32,32)', 'snelheid 2: (1\.[7-9]|2)', 'ondertitels: Subtitles: proef.srt, 1 lines', 'geluid: Sound \+50 ms', 'terug naar gewoon: Sound 0 ms', 'opname speelt: .* / 0:0[1-9]', 'knoppen: Adjust, Sharpen, Arrow, Text, Blur, Black out', 'na: 0,0,0', 'ingesteld: 1500', 'onzin geweigerd: 1500', 'voorrang: .*high', 'na een minuut: .*no one found yet', 'smal venster, Settings in beeld: True')

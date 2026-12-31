# Back-up maken en terugzetten, en FreeW3 dat zichzelf bijwerkt.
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


function Kader($titel, $n = 40) { $c = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $titel)), (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window))); for ($i=0; $i -lt $n; $i++) { $alle = @($A::RootElement.FindAll($T::Descendants, $c)); $d = $alle | ? { $kind = $_.FindFirst($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::AutomationIdProperty, '65535'))); $kind -and -not $_.FindFirst($T::Descendants, $c) } | select -First 1; if ($d) { return $d }; sleep -m 500 }; $alle | select -First 1 }
function Vraag($titel, $knop) { $d = Kader $titel; if (-not $d) { Say "FOUT geen venster $titel"; Shot 'none'; return }; sleep 1; MuisOp (El $d $A::AutomationIdProperty $knop); sleep 1 }
function Dialoog($titel, $pad) { $d = Dlg $titel 30; if (-not $d) { Say "FOUT geen venster $titel"; Shot 'none'; return }; sleep 1; Toets ('^a' + $pad.Replace('~','{~}')); Toets '{ENTER}'; sleep 2 }
function Wacht($w, $id, $patroon, $n = 120) { for ($i=0; $i -lt $n; $i++) { if (-not $w) { sleep 1; $w = Main; continue }; $x = Id $w $id; if ($x -and $x.Current.Name -match $patroon) { break }; sleep 1 }; "$($x.Current.Name)" }
function Bestanden { Click (Id (Main) 'FilesButton'); sleep 3 }
New-Item -ItemType Directory -Force C:\stick | Out-Null; [IO.File]::WriteAllText('C:\stick\nota.txt', 'KROKODIL-4242')
Say '== back-up maken'; Zet '{"SettingsVersion":12,"AutoUpdateEngine":false,"AutoUpdateApp":false,"IctBasics":false,"AdBlockEnabled":false,"FilterLists":[],"ShowFavoritesBar":true,"Favorites":[{"Title":"Voorbeeld","Url":"https://example.com/","Folder":"Werk"}]}'
$p = Start-Process $exe -PassThru; sleep 25; Go 'https://example.com/'; sleep 6; Bestanden; Click (Id (Main) 'ImportButton'); Dialoog 'Import into FreeW3' 'C:\stick\nota.txt'; sleep 2; Say "lijst: $((Lijst | % { $_.Current.Name }) -join ' | ')"
Click (Nm (Main) 'Settings'); $w = DWin 'Settings'; (Id $w 'CatAll').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Say "$((Id $w 'BackupText').Current.Name)"; Click (Id $w 'BackupButton'); $b = DWin 'Make backup'; sleep 1; Shot 'back-maken'
Val $b 'PasswordBox' 'short'; Val $b 'AgainBox' 'short'; Click (Id $b 'GoButton'); sleep 1; Say "kort: $((Id $b 'MessageText').Current.Name)"
Val $b 'PasswordBox' 'Paard-batterij-Nietje7'; Val $b 'AgainBox' 'Paard-batterij-Nietje8'; Click (Id $b 'GoButton'); sleep 1; Say "ongelijk: $((Id $b 'MessageText').Current.Name)"
Val $b 'AgainBox' 'Paard-batterij-Nietje7'; Click (Id $b 'GoButton'); Dialoog 'Where should the backup go?' 'C:\stick\proef.fw3back'; Say "status: $(Wacht (Main) 'StatusText' 'Backup made')"
$raw = [Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes('C:\stick\proef.fw3back')); Say "leesbaar: $($raw.Contains('KROKODIL')) $($raw.Contains('Voorbeeld')) $($raw.Contains('example.com')); grootte $($raw.Length)"
Sluit; Remove-Item $data -Recurse -Force
Say '== terugzetten op een lege FreeW3'; Zet '{"SettingsVersion":12,"AutoUpdateEngine":false,"AutoUpdateApp":false,"IctBasics":false,"FilterLists":[]}'; $p = Start-Process $exe -PassThru; sleep 25
Inst 'RestoreButton'; Dialoog 'Choose backup' 'C:\stick\proef.fw3back'; $b = DWin 'Restore backup'; Val $b 'PasswordBox' 'verkeerd'; Click (Id $b 'GoButton'); Say "fout: $(Wacht $b 'MessageText' 'is wrong' 40)"
Val $b 'PasswordBox' 'Paard-batterij-Nietje7'; Click (Id $b 'GoButton'); Say "gevonden: $((Wacht $b 'FoundText' 'Made on' 40) -replace '\s+',' ')"; Shot 'back-terug'; Click (Id $b 'GoButton'); Vraag 'Restore backup' '2'; sleep 30
$n = @(Get-Process FreeW3 -ErrorAction SilentlyContinue); Say "opnieuw gestart: $($n.Count -eq 1 -and $n[0].Id -ne $p.Id)"; Say "favoriet: $([bool](Nm (Main) 'Werk'))"; Bestanden; Say "lijst: $((Lijst | % { $_.Current.Name }) -join ' | ')"; Shot 'back-klaar'
Lijst | select -First 1 | % { $_.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }; sleep 1; Click (Id (Main) 'ExportButton'); $d = Dlg 'Export to PC' 5; if (-not $d) { Shot 'export' }; Toets '^a'; Toets 'C:\stick\terug.txt{ENTER}'; sleep 4; Say "inhoud: $(Get-Content C:\stick\terug.txt -ErrorAction SilentlyContinue)"
Say "resten: $(Test-Path "$data\herstel")"; Sluit

Say '== zelf bijwerken'
if (Test-Path .\update-proef\server\l) {
  $s = Start-Job -ArgumentList (Resolve-Path .\update-proef\server).Path { param($map) $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8620/'); $l.Start(); while ($true) { $q = $l.GetContext(); $r = $q.Response; $f = $map + $q.Request.Url.AbsolutePath.Replace('/','\'); [IO.File]::AppendAllText('C:\stick\vraag.txt', "$($q.Request.Url.AbsolutePath)`n"); try { if (Test-Path $f -PathType Leaf) { $b = [IO.File]::ReadAllBytes($f); $r.ContentLength64 = $b.Length; $r.OutputStream.Write($b,0,$b.Length) } else { $r.StatusCode = 404 }; $r.Close() } catch {} } }
  Remove-Item "$env:ProgramFiles\FreeW3" -Recurse -Force; $i = Start-Process msiexec -ArgumentList "/i `"$((Resolve-Path .\update-proef\oud.msi).Path)`" /qn" -Wait -PassThru; Say "oude versie: $($i.ExitCode) $((Get-Item $exe).VersionInfo.FileVersion)"
  Zet '{"SettingsVersion":12,"AutoUpdateEngine":false,"IctBasics":false,"FilterLists":[],"ShowFavoritesBar":true,"Favorites":[{"Title":"Blijft","Url":"https://example.com/","Folder":""}]}'
  # Eerst een geknoeide beschrijving: die mag niets doen.
  $j = '.\update-proef\server\l\FreeW3-update.json'; $goed = [IO.File]::ReadAllBytes((Resolve-Path $j)); [IO.File]::WriteAllText((Resolve-Path $j), [Text.Encoding]::UTF8.GetString($goed).Replace('0.98.0','0.99.0')); $p = Start-Process $exe -PassThru; $g = Wacht (Main) 'StatusText' 'new FreeW3|is here' 150; Say "geknoeid na: $g $(Status) | knop: $((Id (Main) 'EngineButton').Current.Name)"; Sluit
  [IO.File]::WriteAllBytes((Resolve-Path $j), $goed); $k = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json; $k.LastAppCheckUtc = [DateTime]::UtcNow.AddMinutes(-2).ToString('o'); [IO.File]::WriteAllText("$data\settings.json", ($k | ConvertTo-Json -Depth 9), $enc)
  $p = Start-Process $exe -PassThru; sleep 20; for ($i=0; $i -lt 150 -and (Id (Main) 'EngineButton').Current.Name -notlike '*0.98*'; $i++) { sleep 1 }; Say "gevonden na $i s: $(Status) | knop: $((Id (Main) 'EngineButton').Current.Name)"; Shot 'upd-knop'
  $d = DWin 'New version of FreeW3' 40; Say "popup vanzelf: $([bool]$d); $((Id $d 'UpdateTitle').Current.Name)"; Shot 'upd-vraag'; Click (Id $d 'UpdateLater'); sleep 3; Say "later: popup weg $(-not (DWin 'New version of FreeW3' 2)), knop: $((Id (Main) 'EngineButton').Current.Name)"; Sluit
  $p = Start-Process $exe -PassThru; $d = DWin 'New version of FreeW3' 160; Say "volgende keer opnieuw: $([bool]$d)"; Click (Id $d 'UpdateSkip'); sleep 2; Say "overslaan: $(Status)"; Sluit
  $p = Start-Process $exe -PassThru; $d = DWin 'New version of FreeW3' 90; Say "na overslaan stil: $(-not $d)"
  Click (Id (Main) 'EngineButton'); $d = DWin 'New version of FreeW3' 20; sleep 2; Say "overslaan niet bij eigen klik: $(-not (Id $d 'UpdateSkip'))"; Say "vraagt: $((($d.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | % { $_.Current.Name }) -join ' ') -replace '\s+',' ')"; Click (Id $d 'UpdateNow')
  for ($i=0; $i -lt 150; $i++) { sleep 1; $v = (Get-Item $exe -ErrorAction SilentlyContinue).VersionInfo.FileVersion; $n = @(Get-Process FreeW3 -ErrorAction SilentlyContinue); if ($v -like '0.98*' -and $n.Count -ge 1 -and $n[0].Id -ne $p.Id) { break } }; sleep 20
  Say "na $i s: versie $((Get-Item $exe).VersionInfo.FileVersion), draait: $(@(Get-Process FreeW3 -ErrorAction SilentlyContinue).Count), favoriet: $([bool](Nm (Main) 'Blijft')), resten: $(Test-Path "$env:ProgramFiles\FreeW3 update")"; Shot 'upd-klaar'; Get-CimInstance Win32_Process -Filter "Name='FreeW3.exe' or Name='msiexec.exe' or Name='cmd.exe'" | % { Say "proces: $($_.ProcessId) $($_.CommandLine)" }; Say "vragen: $((Get-Content C:\stick\vraag.txt | sort -Unique) -join ' ')"
  Weg; Stop-Job $s
} else { Say 'FOUT geen proefinstallatie' }
Get-WinEvent -FilterHashtable @{LogName='Application';ProviderName='.NET Runtime'} -MaxEvents 2 -ErrorAction SilentlyContinue | % { Say "CRASH $($_.Message.Substring(0, [Math]::Min(900, $_.Message.Length)))" }; Say "crash: $(@(Get-WinEvent -FilterHashtable @{LogName='Application';ProviderName='.NET Runtime'} -ErrorAction SilentlyContinue).Count)"
$moet = 'geknoeid na: .*knop: Update$', 'popup vanzelf: True; FreeW3 0.98.0 is here', 'later: popup weg True, knop: Update: 0.98.0', 'volgende keer opnieuw: True', 'overslaan: FreeW3 does not ask about 0.98.0 again', 'na overslaan stil: True', 'overslaan niet bij eigen klik: True', 'na \d+ s: versie 0.98.*favoriet: True, resten: False', 'crash: 0'
$mis = @($moet | ? { $m = $_; -not ($global:Regels | ? { $_ -match $m }) }) + @($global:Regels | ? { $_ -clike 'FOUT*' }); if ($mis) { $mis | % { Write-Host "UI| NIET IN ORDE: $_" }; exit 1 }; Write-Host 'UI| in orde'; exit 0

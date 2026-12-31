# Office-bestanden bewerken in een tabblad, zonder leesbare kopie.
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
function Kies($naam) { $r = Lijst | ? { $_.Current.Name -eq $naam }; if (-not $r) { Say "FOUT $naam niet in de lijst"; return }; $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1 }
function Wacht($s) { for ($i = 0; $i -lt $s; $i++) { if (-not (Id (Main) 'DownloadStateText')) { return $i }; sleep 1 }; "nog bezig: $(Rij)" }
function Bestanden { Click (Id (Main) 'FilesButton'); sleep 3 }
Say '== documenten in een tabblad'
$m = (Resolve-Path .\test\monsters).Path; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
Zet '{"SettingsVersion":12,"AutoUpdateEngine":false,"AutoUpdateApp":false,"IctBasics":false,"AdBlockEnabled":false,"FilterLists":[]}'
function Tekst { ($A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | % { $_.Current.Name } | ? { $_ -match 'ZetaOffice|Opening the document|Not saved yet|^Saved$|Pdf saved|cannot' } | select -Unique) -join ' ; ' }
function Leesbaar { $g = @(); foreach ($f in Get-ChildItem $data, $env:TEMP -Recurse -File -ErrorAction SilentlyContinue | ? { $_.Length -lt 60MB -and $_.FullName -notmatch 'ZetaOffice' -and $_.LastWriteTime -gt $begin }) { try { $s = [IO.File]::Open($f.FullName, 'Open', 'Read', 'ReadWrite,Delete'); $b = New-Object byte[] $s.Length; [void]$s.Read($b, 0, $b.Length); $s.Close(); $x = [Text.Encoding]::GetEncoding(28591).GetString($b); if ($x.Contains('KROKODIL') -or $x.Contains('word/document.xml')) { $g += $f.FullName } } catch { } }; $g }
$begin = Get-Date; $p = Start-Process $exe -PassThru; sleep 25
Bestanden; foreach ($f in 'brief.docx','som.xlsx') { Click (Id (Main) 'ImportButton'); Dialoog 'Import into FreeW3' "$m\$f"; sleep 2 }
Kies 'brief.docx'; Click (Id (Main) 'OpenButton'); sleep 4; Say "zonder: $(Status)"; Shot 'ze-nodig'
Click (Id (Main) 'ZetaOfficeAdd'); $klok = [Diagnostics.Stopwatch]::StartNew(); for ($i = 0; $i -lt 300; $i++) { $x = Id (Main) 'ZetaOfficeState'; if (-not $x) { $s = 'Added, brief.docx opent vanzelf'; break }; $s = $x.Current.Name; if ($s -match '^Added|Could not|Stopped') { break }; sleep 2 }; Say "onderdeel na $([int]$klok.Elapsed.TotalSeconds) s: $s"
foreach ($f in 'brief.docx','som.xlsx') {
  Bestanden; Kies $f; Click (Id (Main) 'OpenButton'); $klok.Restart(); $eerst = ''
  for ($i = 0; $i -lt 90; $i++) { sleep 2; $t2 = Tekst; if ($t2 -ne $eerst) { Say "  $([int]$klok.Elapsed.TotalSeconds) s: $t2"; $eerst = $t2 }; if ($t2 -notmatch 'Starting|Opening') { break } }
  sleep 5; Shot "ze-$($f -replace '\W','')"; Say "$f open na $([int]$klok.Elapsed.TotalSeconds) s"
  $k = $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, 'Save'))) | ? { -not $_.Current.IsOffscreen -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button } | select -First 1
  if (-not $k) { Say "FOUT geen knop Save bij $f"; continue }
  $r = $k.Current.BoundingRectangle; for ($keer = 1; $keer -le 3; $keer++) { Muis ($r.X + 300) ($r.Y + 330); Toets 'NIEUWEREGEL'; if ($f -like '*.xlsx') { Toets '{ENTER}' }; $klok.Restart(); while ($klok.Elapsed.TotalSeconds -lt 6 -and (Tekst) -notmatch 'Not saved yet') { sleep -m 300 }; if ((Tekst) -match 'Not saved yet') { break } }; Say "$f getypt bij poging $keer"; Say "$f na typen: $(Tekst) na $([Math]::Round($klok.Elapsed.TotalSeconds, 1)) s"; $weg = 0; for ($q = 0; $q -lt 12; $q++) { sleep -m 400; if ((Tekst) -notmatch 'Not saved yet') { $weg++ } }; Say "$f melding verdwenen: $weg keer"; Shot "ze-$($f -replace '\W','')-getypt"
  Toets '^s'; sleep 5; Say "$f na Ctrl+S: $(Tekst)"; Shot "ze-$($f -replace '\W','')-bewaard"
}
Say "leesbaar op schijf: $((Leesbaar | ? { $_ -notmatch 'monsters' }) -join ', ')."
Bestanden; Kies 'brief.docx'; Click (Id (Main) 'ExportButton'); Dialoog 'Export to your PC' 'C:\uit-brief.docx'; sleep 2
Add-Type -AssemblyName System.IO.Compression.FileSystem; $z = [IO.Compression.ZipFile]::OpenRead('C:\uit-brief.docx'); $l = New-Object IO.StreamReader ($z.Entries | ? { $_.FullName -eq 'word/document.xml' }).Open(); $x = $l.ReadToEnd(); $z.Dispose(); Say "bewaard document: oud $($x.Contains('KROKODIL')) nieuw $($x.Contains('NIEUWEREGEL'))"
Get-Process msedgewebview2 | sort WorkingSet64 -Descending | select -First 3 | % { Say "geheugen $([int]($_.WorkingSet64 / 1MB)) MB" }
$p.Kill(); sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; Klaar @('onderdeel na .*Added', 'brief.docx na typen: .*Not saved yet', 'brief.docx melding verdwenen: 0 keer', 'som.xlsx melding verdwenen: 0 keer', 'brief.docx na Ctrl\+S: Saved$', 'leesbaar op schijf: \.$', 'bewaard document: oud True nieuw True')

# Erase ME!: installeren, gebruiken, wissen en daarna de hele pc nakijken op sporen.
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
function Tabs { $l = Id (Main) 'TabList'; @($l.FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition)).Count }
function Logs { Get-ChildItem "$data\logs\freew3-*.log" -ErrorAction SilentlyContinue | % { [IO.File]::ReadAllText($_.FullName, [Text.Encoding]::UTF8) } }
function Events { @(Get-WinEvent -FilterHashtable @{ LogName = 'FreeW3'; ProviderName = 'FreeW3' } -ErrorAction SilentlyContinue) }
function Zet($json) { New-Item -ItemType Directory -Force $data | Out-Null; [IO.File]::WriteAllText("$data\settings.json", $json, $enc) }
function Weg { Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 3 }
Weg

$srv = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8502/'); $l.Start(); while ($true) { $c = $l.GetContext(); if ($c.Request.Url.AbsolutePath -eq '/bestand') { $c.Response.AddHeader('Content-Disposition','attachment; filename=freeproef.zip'); $c.Response.ContentType='application/zip'; $b = New-Object byte[] 5000 } else { $c.Response.ContentType='text/html'; $b = [Text.Encoding]::UTF8.GetBytes('<title>Proef</title><script>document.cookie="a=b;max-age=99999";setTimeout(()=>location="/bestand",1500)</script>proef') }; $c.Response.OutputStream.Write($b,0,$b.Length); $c.Response.Close() } }
function Sporen($kop) {
  Say "-- $kop"
  foreach ($d in "$env:LOCALAPPDATA", "$env:APPDATA", "$env:USERPROFILE\Desktop", "$env:USERPROFILE\Downloads", "$env:ProgramFiles", "$env:ProgramData", "$env:TEMP", "$env:WINDIR\Prefetch", "$env:WINDIR\System32\winevt\Logs", "$env:WINDIR\System32\Tasks") {
    Get-ChildItem $d -Recurse -Force -ErrorAction SilentlyContinue | ? { $_.Name -match 'freew3|TransparentBrowser|freeproef' } | select -First 6 | % { Say "   bestand $($_.FullName)" } }
  foreach ($r in 'HKCU\Software', 'HKLM\SOFTWARE', 'HKLM\SYSTEM\CurrentControlSet\Services\EventLog') { (reg query $r /f FreeW3 /s 2>$null) | ? { $_ -match 'FreeW3' } | select -First 14 | % { Say "   register $($_.Trim())" } }
  $rot = 'SerrJ3'; (reg query 'HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist' /f $rot /s 2>$null) | ? { $_ -match $rot } | % { Say "   register (rot13) $($_.Trim())" }
}
Say '== MSI en gebruiken'
Remove-Item "$env:LOCALAPPDATA\TransparentBrowser", $data -Recurse -Force -ErrorAction SilentlyContinue
$msi = Resolve-Path .\FreeW3-test.msi; Copy-Item $msi C:\msi-proef.msi
$p = Start-Process msiexec -ArgumentList "/i C:\msi-proef.msi /qn" -Wait -PassThru; Say "installatie: $($p.ExitCode)"
Zet '{"AutoUpdateEngine":false,"SettingsVersion":12,"FilterLists":[]}'; New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\TransparentBrowser" | Out-Null; 'oud' > "$env:LOCALAPPDATA\TransparentBrowser\oud.txt"
Start-Process explorer "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\FreeW3\FreeW3.lnk"; sleep 20
Say "gestart: $(@(Get-Process FreeW3 -ErrorAction SilentlyContinue).Count)"; if (-not (Main)) { Start-Process $exe; sleep 15 }
Go 'http://localhost:8502/'; sleep 10; Say "gedownload: $(Test-Path "$env:USERPROFILE\Downloads\freeproef.zip")"; Shot 'er-voor'
$ow = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.fw3proef\OpenWithList'; New-Item $ow -Force | Out-Null; Set-ItemProperty $ow a 'FreeW3.exe'; Set-ItemProperty $ow b 'andere.exe'; Set-ItemProperty $ow MRUList 'ab'
Sporen 'voor het wissen'

Say '== zin'
Click (Nm (Main) 'Instellingen'); $w = DWin 'Instellingen'; sleep 1; Click (Id $w 'EraseButton'); $e = DWin 'Erase ME!'; sleep 1
Say "knop zonder zin: $((Id $e 'EraseButton').Current.IsEnabled)"; Val $e 'PhraseBox' 'wis alles van freew3'; Say "kleine letters: $((Id $e 'EraseButton').Current.IsEnabled)"
Click (Nm $e 'Annuleren'); sleep 2; Say "na annuleren: map=$(Test-Path $data) venster=$([bool](Main))"
Click (Nm (Main) 'Instellingen'); $w = DWin 'Instellingen'; sleep 1; Click (Id $w 'EraseButton'); $e = DWin 'Erase ME!'; sleep 1
Val $e 'PhraseBox' 'WIS ALLES VAN FREEW3'; Say "juiste zin: $((Id $e 'EraseButton').Current.IsEnabled)"; (Id $e 'DownloadsBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); Say "vinkje: $((Id $e 'DownloadsBox').Current.Name)"; Shot 'er-zin'
Say '== wissen'
Click (Id $e 'EraseButton'); $d = $null; for ($i=0; $i -lt 60; $i++) { $d = $A::RootElement.FindFirst($T::Children, (New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($A::NameProperty,'Erase ME!')), (New-Object System.Windows.Automation.PropertyCondition($A::ClassNameProperty,'#32770'))))); if ($d) { break }; sleep 1 }
Shot 'er-klaar'; if ($d) { $d.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | % { if ($_.Current.Name.Length -gt 10) { Say "melding: $($_.Current.Name -replace '\s+',' ')" } }; MuisOp (Nm $d 'OK') } else { Say "FOUT geen melding" }
sleep 75; Say "processen: $(@(Get-Process FreeW3, wireproxy -ErrorAction SilentlyContinue).Count)"; Shot 'er-na'
Sporen 'na het wissen'; $x = Get-ItemProperty $ow; Say "openen met: a=$($x.a) b=$($x.b) volgorde=$($x.MRUList)"
Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='.NET Runtime' } -MaxEvents 2 -ErrorAction SilentlyContinue | % { Say "crash: $($_.Message.Substring(0,[Math]::Min(900,$_.Message.Length)) -replace '\s+',' ')" }
(reg query 'HKCU\Software' /f 'FreeW3' /s 2>$null) | ? { $_ -match '^HKEY' } | % { Say "   sleutel $_" }
Stop-Job $srv; Remove-Item C:\msi-proef.msi
exit 0

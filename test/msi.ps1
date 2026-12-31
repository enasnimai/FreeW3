# Het installatieprogramma met schermen, zoals een mens het gebruikt.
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
Say '== installatie met schermen'
$bron = "$env:TEMP\bron"; Move-Item "$env:ProgramFiles\FreeW3" $bron; dotnet tool install --global wix --version 5.0.2 | Out-Null; $env:PATH += ";$env:USERPROFILE\.dotnet\tools"; wix extension add --global WixToolset.UI.wixext/5.0.2 | Out-Null
$msi = "$env:TEMP\proef.msi"; $uit = wix build .\installer\Product.wxs -ext WixToolset.UI.wixext -arch x64 -d PublishDir="$bron" -d IconFile="$PWD\TransparentBrowser\app.ico" -o $msi 2>&1; $uit | select -First 12 | % { Say "wix: $_" }
Remove-Item "$env:LOCALAPPDATA\FreeW3" -Recurse -Force -ErrorAction SilentlyContinue
$i = Start-Process msiexec "/i `"$msi`" /l*v C:\msi.log" -PassThru; $w = DWin 'FreeW3 Browser Setup' 80; sleep 2; Shot 'ms-keuze'
function Vink($naam) { $e = El (DWin 'FreeW3 Browser Setup') $A::NameProperty $naam; if ($e) { MuisOp $e } else { Say "FOUT geen $naam" } }
Add-Type 'using System; using System.Runtime.InteropServices; public class Knop { [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr w, uint m, IntPtr a, IntPtr b); }'
function Vakjes { sleep 1; $o = (DWin 'FreeW3 Browser Setup').FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition); foreach ($n in 'ZetaOffice','VLC','LibreOffice','Tor') { $x = $o | ? { $_.Current.Name -like "$n*" -and $_.Current.NativeWindowHandle } | select -First 1; if ($x) { "$n=$(if ([Knop]::SendMessage([IntPtr]$x.Current.NativeWindowHandle, 0xF0, [IntPtr]::Zero, [IntPtr]::Zero) -eq 1) { 'On' } else { 'Off' })" } } }
$aiR = { param($wat) $x = (DWin 'FreeW3 Browser Setup').FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.Name -like $wat -and $_.Current.NativeWindowHandle } | select -First 1; $x }
function AiStand { ('None*','Claude*','Gemini*' | % { $x = & $aiR $_; "$($_.TrimEnd('*'))=$([Knop]::SendMessage([IntPtr]$x.Current.NativeWindowHandle, 0xF0, [IntPtr]::Zero, [IntPtr]::Zero))" }) -join ' ' }
Vink 'Next'; sleep 1; Say "ai: $(AiStand)"; Shot 'ms-ai'; Vink 'Next'; sleep 1; Say "veilig: $((Vakjes) -join ' ')"; Shot 'ms-extra'; Vink 'Back'; sleep 1; Vink 'Back'; sleep 1; $w = DWin 'FreeW3 Browser Setup'
Vink 'Desktop'; $r = $w.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.Name -like 'Relaxed*' } | select -First 1; $q = $r.Current.BoundingRectangle; Muis ($q.X + 8) ($q.Y + 8); $c = $w.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.Name -like 'Check this PC*' } | select -First 1; $q = $c.Current.BoundingRectangle; Muis ($q.X + 8) ($q.Y + $q.Height / 2); Shot 'ms-gekozen'
Vink 'Next'; sleep 1; $q = (& $aiR 'Gemini*').Current.BoundingRectangle; Muis ($q.X + 8) ($q.Y + $q.Height / 2); Say "ai gekozen: $(AiStand)"; Vink 'Next'; sleep 1; Say "soepele stand: $((Vakjes) -join ' ')"; $c = (DWin 'FreeW3 Browser Setup').FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.Name -like 'VLC*' } | select -First 1; $q = $c.Current.BoundingRectangle; Muis ($q.X + 8) ($q.Y + $q.Height / 2); Shot 'ms-extra2'
Vink 'Install'; for ($n = 0; $n -lt 120; $n++) { sleep 2; if (El $A::RootElement $A::NameProperty 'FreeW3 is ready') { break } }; Shot 'ms-klaar'
$g = Get-ItemProperty 'HKLM:\Software\FreeW3\Setup'; Say "register: $($g.Mode) $($g.Shortcuts) $($g.Check)"; $aiKeuze = $g.Ai; Say "ai in register: $aiKeuze"; Say "extra: $($g.Extras) op $($g.ExtrasPicked)"; $gekozen = $g.ExtrasPicked; Say "bureaublad: $([bool](Get-ChildItem "$env:PUBLIC\Desktop","$env:USERPROFILE\Desktop" -Filter FreeW3.lnk)); startmenu: $([bool](Get-ChildItem "$env:ProgramData\Microsoft\Windows\Start Menu" -Recurse -Filter FreeW3.lnk))"
Vink 'Finish'; $pop = $null; for ($n = 0; $n -lt 60 -and -not $pop; $n++) { sleep 1; $pop = DWin 'Extra programs' 1 }; Say "popup: $([bool]$pop) $((Id $pop 'VLCProgress').Current.Name)"; $q = $pop.Current.BoundingRectangle; $sch = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea; Say "popup in beeld: $($q.Bottom -le $sch.Bottom -and $q.Right -le $sch.Right -and $q.Height -gt 60)"; Shot 'ms-popup'; sleep 25; Shot 'ms-gestart'; Say "tabbladen: $(((Id (Main) 'TabList').FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | % { $_.Current.Name }) -join ' | ')"
$voor = ((Id (Main) 'TabList').GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection() | % { $_.Current.Name }) -join ''; Say "vooraan: $voor"; $s = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json; Say "ai in FreeW3: $($s.AiDefault)"; Say "soepel: container $($s.Container), Windows-apps $($s.WindowsApps), adblock $($s.AdBlockEnabled)"
for ($n = 0; $n -lt 90; $n++) { if ((Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).ExtrasDone) { break }; sleep 2 }; $pop = DWin 'Extra programs' 2; Say "popup klaar: $((Id $pop 'ExtrasTitle').Current.Name) | $((Id $pop 'VLCProgress').Current.Name)"; Shot 'ms-popupklaar'; $s = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json; Say "VLC opgehaald: $(Test-Path "$data\onderdelen\VLC"); de rest niet: $(-not (Test-Path "$data\onderdelen\ZetaOffice")); afgehandeld: $($s.ExtrasDone -eq $gekozen)"
Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 3
Say '== stil bijwerken onthoudt de keuzes'; (Get-Content installer\Product.wxs -Raw) -replace 'Version="\d+\.\d+\.\d+"', 'Version="0.98.0"' | Set-Content installer\Proef.wxs; wix build .\installer\Proef.wxs -ext WixToolset.UI.wixext -arch x64 -d PublishDir="$bron" -d IconFile="$PWD\TransparentBrowser\app.ico" -o "$env:TEMP\nieuw.msi" | Out-Null
$i = Start-Process msiexec "/i `"$env:TEMP\nieuw.msi`" /passive /norestart" -Wait -PassThru; $g = Get-ItemProperty 'HKLM:\Software\FreeW3\Setup'; Say "ai onthouden: $($g.Ai -eq $aiKeuze)"; Say "keuze onthouden: $($g.Extras) $($g.ExtrasPicked -eq $gekozen)"; Say "code $($i.ExitCode); register: $($g.Mode) $($g.Shortcuts); bureaublad: $([bool](Get-ChildItem "$env:PUBLIC\Desktop","$env:USERPROFILE\Desktop" -Filter FreeW3.lnk)); vanzelf gestart: $([bool](Get-Process FreeW3 -ErrorAction SilentlyContinue))"
$i = Start-Process msiexec "/x `"$env:TEMP\nieuw.msi`" /qn" -Wait -PassThru; Say "verwijderd: $($i.ExitCode); rest: $(Test-Path "$env:ProgramFiles\FreeW3") $(Test-Path 'HKLM:\Software\FreeW3\Setup') $([bool](Get-ChildItem "$env:PUBLIC\Desktop","$env:USERPROFILE\Desktop" -Filter FreeW3.lnk))"
$i = Start-Process msiexec "/i `"$msi`" /qn" -Wait -PassThru; Say "stil nieuw: $($i.ExitCode) ai=$((Get-ItemProperty 'HKLM:\Software\FreeW3\Setup').Ai)"; Start-Process msiexec "/x `"$msi`" /qn" -Wait; Move-Item $bron "$env:ProgramFiles\FreeW3"
Klaar @('^stil nieuw: 0 ai=none@.+', '^ai: None=1 Claude=0 Gemini=0', '^ai gekozen: None=0 Claude=0 Gemini=1', '^ai in register: gemini@.+', '^ai in FreeW3: gemini', '^ai onthouden: True', 'register: relaxed 1x1 yes1', 'bureaublad: True; startmenu: True', 'veilig: ZetaOffice=On VLC=On LibreOffice=Off Tor=Off', 'soepele stand: ZetaOffice=Off VLC=Off LibreOffice=Off Tor=Off', 'extra: ZetaOffice=;VLC=1;LibreOffice=;Tor Browser= op .+', 'VLC opgehaald: True; de rest niet: True; afgehandeld: True', 'keuze onthouden: ZetaOffice=;VLC=1;LibreOffice=;Tor Browser= True', 'tabbladen: Start page \| (?!.*Components).*Help', 'vooraan: Start page', 'popup in beeld: True', '^popup: True', '^popup klaar: Your extra programs are ready \| Ready', 'soepel: container False, Windows-apps True, adblock True', 'code 0; register: relaxed 1x1; bureaublad: True', 'verwijderd: 0; rest: False False False')

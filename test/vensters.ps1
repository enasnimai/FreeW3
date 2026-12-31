# De eigen vensters voor meldingen en vragen: uiterlijk, toetsen, en wat er gebeurt als het slot valt terwijl er een vraag openstaat.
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
function Slot { DWin 'FreeW3 is locked' 60 }
function Open1($w, $id, $tekst) { Val $w $id $tekst; Click (Id $w 'OpenButton'); sleep 5 }
function Toets($k) { [System.Windows.Forms.SendKeys]::SendWait($k); sleep 1 }
function Inst($id) { Click (Nm (Main) 'Settings'); $w = DWin 'Settings'; (Id $w 'CatAll').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Click (Id $w $id); sleep 2 }
Say '== eigen vensters'
Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null
[IO.File]::WriteAllText("$data\settings.json", '{"SettingsVersion":13,"IctBasics":false,"AutoUpdateEngine":false,"AutoUpdateApp":false,"LockAfterMinutes":2}', (New-Object Text.UTF8Encoding $false))
$p = Start-Process $exe -PassThru; sleep 25
function Vink($id) { (Id (DWin 'Settings') 'CatAll').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); (Id (DWin 'Settings') $id).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep -m 500 }
function Vraagt { $c = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($A::AutomationIdProperty, '65535')), (New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $p.Id))); $A::RootElement.FindFirst($T::Descendants, $c) }
function Sluit { Click (Nm (DWin 'Settings') 'Cancel'); sleep 2 }
Click (Nm (Main) 'Settings'); sleep 2; Vink 'SuggestBox'; Sluit; $v = Vraagt; Say "vraag: $($v.Current.Name)"; Shot 've-vraag'
Toets '{ESC}'; Say "na Esc: vraag=$([bool](Vraagt)) instellingen=$([bool](DWin 'Settings' 2))"
Sluit; Toets 'n'; Say "na N: vraag=$([bool](Vraagt)) instellingen=$([bool](DWin 'Settings' 2)) bewaard=$((Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).SearchSuggestions)"
Inst 'LockSetButton'; $w = DWin 'Lock on FreeW3'; sleep 6; Val $w 'FirstBox' 'paard batterij nietje lamp'; Val $w 'SecondBox' 'paard batterij nietje lamp'; Click (Id $w 'NextButton'); sleep 1; (Id $w 'KeptBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep 1; Click (Id $w 'NextButton'); sleep 8; Say "slot: $(Status)"
Say '== op slot met een open vraag'
Click (Nm (Main) 'Settings'); sleep 2; Vink 'SuggestBox'; Sluit; Say "open vraag: $([bool](Vraagt))"
$w = $null; for ($i = 0; $i -lt 40 -and -not $w; $i++) { sleep 5; $w = DWin 'FreeW3 is locked' 1 }; Say "slot gevallen: $([bool]$w)"; Shot 've-slot'
Say "achter het slot: vraag zichtbaar=$([bool](Vraagt)) instellingen zichtbaar=$([bool](DWin 'Settings' 1)) hoofdvenster zichtbaar=$([bool](Win 'FreeW3 Browser*'))"
MuisOp (Id $w 'SecretBox'); Open1 $w 'SecretBox' 'paard batterij nietje lamp'; Say "terug: vraag=$([bool](Vraagt)) instellingen=$([bool](DWin 'Settings' 2))"; Shot 've-terug'
MuisOp (Id $A::RootElement '2'); sleep 1; Say "geannuleerd: vraag=$([bool](Vraagt)) instellingen=$([bool](DWin 'Settings' 2))"
Sluit; MuisOp (Id $A::RootElement '6'); sleep 3; Say "bewaard en dicht: vraag=$([bool](Vraagt)) instellingen=$([bool](DWin 'Settings' 2)) hoofdvenster bruikbaar=$((Main).Current.IsEnabled)"
Click (Id (Main) 'LockButton'); $w = DWin 'FreeW3 is locked' 20; [void]$w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); sleep 2; Say "zonder hoofdvenster: $((Vraagt).Current.Name)"; Shot 've-los'
Toets '{ENTER}'; sleep 2; $w = DWin 'FreeW3 is locked' 20; Say "Enter is No, blijft op slot: $([bool](Id $w 'SecretBox'))"
Say '== categorieen'
$w = DWin 'FreeW3 is locked' 5; if ($w) { MuisOp (Id $w 'SecretBox'); Open1 $w 'SecretBox' 'paard batterij nietje lamp' }
Click (Nm (Main) 'Settings'); $w = DWin 'Settings'; function Kies($id) { (Id $w $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1 }
Kies 'CatGeneral'; Say "algemeen: start=$([bool](Id $w 'HomeBox')) slot=$([bool](Id $w 'LockSetButton'))"; Shot 'in-algemeen'
Kies 'CatSecurity'; Say "beveiliging: start=$([bool](Id $w 'HomeBox')) slot=$([bool](Id $w 'LockSetButton')) malware=$([bool](Id $w 'ScanPcButton'))"; Shot 'in-beveiliging'; Kies 'CatWebsites'; Shot 'in-websites'; Kies 'CatLook'; Shot 'in-uiterlijk'
Val $w 'FindBox' 'malware'; sleep 1; Say "zoeken: malware=$([bool](Id $w 'ScanPcButton')) slot=$([bool](Id $w 'LockSetButton'))"; Shot 'in-zoeken'; Val $w 'FindBox' 'xyzzy'; sleep 1; Say "niets: $((Id $w 'NothingText').Current.Name)"
(Id $w 'FindBox').SetFocus(); Toets '{ESC}'; Say "Esc wist eerst het zoeken: $([bool](DWin 'Settings' 1)) [$(Val $w 'FindBox')] uiterlijk=$([bool](Id $w 'ThemeBox'))"; Toets '{ESC}'; Say "zoeken is geen wijziging: open=$([bool](DWin 'Settings' 1)) vraag=$([bool](Vraagt))"
Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='.NET Runtime' } -MaxEvents 2 -ErrorAction SilentlyContinue | % { Say "FOUT crash: $($_.Message.Substring(0,[Math]::Min(900,$_.Message.Length)) -replace '\s+',' ')" }
Klaar @('^vraag: You changed settings', 'na Esc: vraag=False instellingen=True', 'na N: vraag=False instellingen=False', 'slot gevallen: True', 'achter het slot: vraag zichtbaar=False instellingen zichtbaar=False hoofdvenster zichtbaar=False', 'terug: vraag=True instellingen=True', 'geannuleerd: vraag=False instellingen=True', 'bewaard en dicht: vraag=False instellingen=False hoofdvenster bruikbaar=True', 'blijft op slot: True', 'algemeen: start=True slot=False', 'beveiliging: start=False slot=True malware=True', 'zoeken: malware=True slot=False', 'niets: No setting', 'eerst het zoeken: True \[\] uiterlijk=True', 'geen wijziging: open=False vraag=False')

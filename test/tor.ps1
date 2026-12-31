# De echte Tor Browser als onderdeel.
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


Say '== tor browser'; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue # Een vorige test kan de VPN aan laten staan.
$p = Start-Process $exe -PassThru; sleep 25; Go 'https://example.com/'; sleep 6
function PrivMenu { $r = (Id (Main) 'PrivacyButton').Current.BoundingRectangle; [void][M]::SetCursorPos([int]($r.X + 20), [int]($r.Y + 10)); [M]::mouse_event(8,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(16,0,0,0,[UIntPtr]::Zero); sleep 1 }
function Menu($naam) { $e = $null; for ($i = 0; $i -lt 6 -and -not $e; $i++) { if (-not (El $A::RootElement $A::AutomationIdProperty 'Tool_help')) { Click (Id (Main) 'ToolsButton') }; sleep 1; $e = $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) | ? { $_.Current.AutomationId -match '^(Tool_|FirewallButton)' -and $_.Current.Name -like $naam } | select -First 1 }; if ($e) { Click $e } else { Say "FOUT niet in de Toolbox: $naam" }; sleep 3 }
function InToolbox { Click (Id (Main) 'ToolsButton'); sleep 2; $r = [bool](El $A::RootElement $A::AutomationIdProperty 'Tool_tor'); Click (Id (Main) 'ToolsButton'); sleep 1; $r }
PrivMenu; Say "vooraf: menu=$([bool](El $A::RootElement $A::NameProperty 'Open this page in Tor Browser'))"; [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); sleep 1; Say "vooraf: toolbox=$(InToolbox)"; Menu 'Components*'
Click (Id (Main) 'Tor BrowserAdd'); for ($i = 0; $i -lt 150; $i++) { sleep 2; $stand = (Id (Main) 'Tor BrowserState').Current.Name; if ($i % 10 -eq 0) { Say "  $stand" }; if ($stand -match 'Added|Could not') { break } }; Say "toegevoegd: $stand"; Shot 'to-onderdeel'; Say "achteraf: toolbox=$(InToolbox)"
$map = "$data\onderdelen\Tor Browser"; if (Test-Path $map) { Say "inhoud: $((Get-ChildItem $map).Name -join ', ')"; Say "ondertekend: $((Get-AuthenticodeSignature "$map\Browser\firefox.exe").SignerCertificate.Subject); programma: $(Test-Path "$map\Browser\firefox.exe")" }
Say "op bureaublad of menu: $((Get-ChildItem "$env:USERPROFILE\Desktop","$env:PUBLIC\Desktop","$env:APPDATA\Microsoft\Windows\Start Menu" -Recurse -Filter '*Tor*' -ErrorAction SilentlyContinue).FullName -join ', ')"
(Id (Main) 'AddressBox').SetFocus(); [System.Windows.Forms.SendKeys]::SendWait('^t'); sleep 5; Go 'https://example.com/'; sleep 6; PrivMenu; Shot 'to-menu'; MuisOp (El $A::RootElement $A::NameProperty 'Open this page in Tor Browser'); sleep 3; Say (Status); sleep 45; Shot 'to-venster'
Say "vensters: $(($A::RootElement.FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -join ' | ')"
(Id (Main) 'AddressBox').SetFocus(); sleep 2; PrivMenu; MuisOp (El $A::RootElement $A::NameProperty 'Open this page in Tor Browser'); sleep 2; Say "tweede keer: $(Status)"
Get-Process firefox, tor -ErrorAction SilentlyContinue | Stop-Process -Force; $p.Kill()
Klaar @('vooraf: menu=False', 'vooraf: toolbox=False', 'achteraf: toolbox=True', 'toegevoegd: Added', 'programma: True', 'Starting Tor Browser', 'vensters: .*Tor Browser', 'tweede keer: .*already open')

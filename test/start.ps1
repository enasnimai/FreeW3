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
Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 2; New-Item -ItemType Directory -Force $data | Out-Null
Say '== startpagina aanpassen'; [IO.File]::WriteAllText("$data\settings.json", '{"AutoUpdateEngine":false,"SettingsVersion":10}', $enc); $p = Start-Process $exe -PassThru; sleep 20; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); sleep 2; Say "privacy standaard: $((Id (Main) 'PrivacyButton').Current.Name)"; Click (Id (Main) 'HomeButton'); sleep 4; $b2 = New-Object Drawing.Bitmap 3000, 1200; $g2 = [Drawing.Graphics]::FromImage($b2); $g2.Clear([Drawing.Color]::DarkOrange); $b2.Save("$env:TEMP\eigen.png"); $g2.Dispose(); $b2.Dispose()
$pg = (Id (Main) 'BrowserHost'); $m = (Main).Current.BoundingRectangle; $st = (Id (Main) 'StatusText').Current.BoundingRectangle; $onder = $st.Y - 7; $rechts = $m.X + $m.Width - 8
Muis ($rechts - 80) ($onder - 35); sleep 1; Shot 'aanpassen-start'; Muis ($rechts - 267) ($onder - 393); sleep 2; Say "na Donker: $((Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).Start.Background)"; Shot 'donker-start'
Muis ($rechts - 179) ($onder - 281); sleep 3; [System.Windows.Forms.SendKeys]::SendWait("$env:TEMP\eigen.png".Replace('~','{~}') + '{ENTER}'); sleep 4; Shot 'eigen-start'
$f2 = "$data\startpagina\achtergrond.jpg"; if (Test-Path $f2) { $i2 = [Drawing.Image]::FromFile($f2); Say "eigen achtergrond: $($i2.Width)x$($i2.Height)"; $i2.Dispose() } else { Say 'eigen achtergrond ontbreekt' }; Say "bewaard: $(((Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).Start | ConvertTo-Json -Compress))"
(Nm (Main) 'Settings').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); $w = DWin 'Settings'; (Id $w 'CatAll').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Val $w 'HomeBox' 'geen adres'; Click (Nm $w 'Save'); sleep 1; Say "fout adres: $((Id $w 'MessageText').Current.Name)"; Val $w 'HomeBox' 'example.com'; Click (Nm $w 'Save'); sleep 3; Click (Id (Main) 'HomeButton'); sleep 5; Say "andere startpagina: $(Address)"
$p.Kill()
exit 0

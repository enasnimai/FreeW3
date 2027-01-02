# Gratis VPN: hulpvenster, bestand herkennen, versleuteld bewaren.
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


Say '== gratis vpn'
$srv = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8596/'); $l.Start()
  $conf = "[Interface]`n# Key for FreeW3`nPrivateKey = yAnz5TF+lXXJte14tji3zlMNq+hd2rYUIgJBgB3fBmk=`nAddress = 10.2.0.2/32`nDNS = 10.2.0.1`nPostUp = calc.exe`n`n[Peer]`nPublicKey = xTIBA5rboUvnH4htodjb6e697QjLERt1NAB4mZqp8Dg=`nAllowedIPs = 0.0.0.0/0`nEndpoint = 127.0.0.1:51820`n"
  while ($true) { $c = $l.GetContext(); if ($c.Request.Url.AbsolutePath -like '*.conf') { $c.Response.ContentType = 'application/octet-stream'; $c.Response.AddHeader('Content-Disposition', 'attachment; filename=proton-NL-FREE.conf'); $t = $conf } else { $c.Response.ContentType = 'text/html'; $t = 'thuis' }
    $b = [Text.Encoding]::UTF8.GetBytes($t); $c.Response.OutputStream.Write($b, 0, $b.Length); $c.Response.Close() } }
$p = Start-Process $exe -PassThru; sleep 25
Click (Id (Main) 'VpnButton'); sleep 1; Shot 'vp-knop'; Click (El $A::RootElement $A::AutomationIdProperty 'FreeVpnButton'); $w = DWin 'Get a free VPN'; Say "hulpvenster: $([bool]$w)"; Shot 'vp-hulp'
Click (Id $w 'AccountButton'); sleep 10; Say "stap 1: $(Address)"; Shot 'vp-proton'
Go 'http://localhost:8596/x.conf'; $d = DWin 'VPN file found' 30; Say "herkend: $([bool]$d)"; Shot 'vp-herkend'; if ($d) { MuisOp (Id $d '6') }
$d = DWin 'VPN' 20; Say "klaar: $([bool]$d)"; if ($d) { MuisOp (Id $d '7') }; sleep 1; Say (Status)
$vd = "$data\vpn.dat"; Say "versleuteld bewaard: $(Test-Path $vd) leesbaar: $([bool]([Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($vd)) -match 'PrivateKey'))"
Say "instellingen: $((Get-Content "$data\settings.json" -Raw) -match 'yAnz5')"; Say "hulpvenster dicht: $(-not (Win 'Get a free VPN'))"
Click (Id (Main) 'FilesButton'); sleep 2; Say "kopie in Files: $([bool](Nm (Main) 'proton-NL-FREE.conf'))"
Click (Id (Main) 'VpnButton'); sleep 1; Say "knop: $((El $A::RootElement $A::AutomationIdProperty 'VpnText').Current.Name -replace "`n",' / ')"; Shot 'vp-na'
if (Test-Path "$env:ProgramFiles\FreeW3\wireproxy.exe") { Click (El $A::RootElement $A::AutomationIdProperty 'VpnToggleButton'); $d = DWin 'VPN and cookies' 10; if ($d) { Click (Id $d '7') }; sleep 12; Say "aan: $(Status)"; Say "wireproxy: $((Get-Process wireproxy -ErrorAction SilentlyContinue | measure).Count); sleutel op schijf: $([bool](Get-ChildItem $data -Recurse -File -ErrorAction SilentlyContinue | ? { $_.Length -lt 100kb } | Select-String -SimpleMatch 'yAnz5' -List))" } else { Say 'geen wireproxy in deze bouw' }
$p.Kill(); Stop-Job $srv; Remove-Job $srv -Force
Klaar @('hulpvenster: True', 'herkend: True', 'versleuteld bewaard: True leesbaar: False', 'instellingen: False', 'kopie in Files: False')

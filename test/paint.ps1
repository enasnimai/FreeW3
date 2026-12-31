# Foto met lagen: miniPaint openen, bewerken, bewaren naast het origineel.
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
function Kader($titel, $n = 40) { $c = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $titel)), (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window))); for ($i=0; $i -lt $n; $i++) { $alle = @($A::RootElement.FindAll($T::Descendants, $c)); $d = $alle | ? { $kind = $_.FindFirst($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::AutomationIdProperty, '65535'))); $kind -and -not $_.FindFirst($T::Descendants, $c) } | select -First 1; if ($d) { return $d }; sleep -m 500 }; $alle | select -First 1 }
Say '== miniPaint'
Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null
[IO.File]::WriteAllText("$data\settings.json", '{"SettingsVersion":13,"AutoUpdateEngine":false,"AutoUpdateApp":false,"IctBasics":false,"FilterLists":[]}', (New-Object Text.UTF8Encoding $false))
$foto = New-Object Drawing.Bitmap 400, 300; $g = [Drawing.Graphics]::FromImage($foto); $g.Clear([Drawing.Color]::Orange); $foto.Save('C:\proef.png'); $g.Dispose(); $foto.Dispose()
$p = Start-Process $exe -PassThru; sleep 25; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); sleep 2
function Titels { @((Id (Main) 'TabList').FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -join ' | ' }
function Effect($naam) { Toets '{F3}'; Toets $naam; Toets '{ENTER}'; sleep 2 }
Click (Id (Main) 'FilesButton'); sleep 3; Click (Id (Main) 'ImportButton'); Dialoog 'Import into FreeW3' 'C:\proef.png'
Kies 'proef.png'; Click (Id (Main) 'OpenButton'); sleep 6; Shot 'pa-foto'; Click (Nm (Main) 'Layers and more'); sleep 10; if ((Titels) -notmatch 'proef.*proef') { Say 'tweede klik nodig'; Click (Nm (Main) 'Layers and more'); sleep 10 }; Say "geopend: $(Titels)"; Shot 'pa-open'
Say "onderdelen: Layers=$([bool](Nm (Main) 'Layers')) File=$([bool](Nm (Main) 'File')) adres=$(Address)"
$r = (Id (Main) 'BrowserHost'); $m = (Main).Current.BoundingRectangle; Muis ($m.X + 330) ($m.Y + $m.Height - 50)
Effect 'vignette'; Shot 'pa-effect'; $ok = Nm (Main) 'Ok'; if ($ok) { MuisOp $ok }; sleep 3; Shot 'pa-na'; Say "effect: $(Kleur ($m.X + 250) ($m.Y + 295)) midden $(Kleur ($m.X + 440) ($m.Y + 440))"
Toets '^s'; sleep 4; Say "bewaard: $(Status)"; Toets '^s'; sleep 3
Effect 'sepia'; $ok = Nm (Main) 'Ok'; if ($ok) { MuisOp $ok }; sleep 3
Toets '^{F4}'; sleep 1; Toets '^w'; sleep 2; $v = $null; for ($i = 0; $i -lt 10 -and -not $v; $i++) { $v = (Main).FindFirst($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, 'Not saved'))); sleep -m 500 }; Say "waarschuwt voor verlies: $([bool]$v)"; Shot 'pa-verlies'; if ($v) { MuisOp (El $v $A::AutomationIdProperty '7'); sleep 1 }
Toets '^s'; sleep 4; Say "opnieuw: $(Status)"
Click (Id (Main) 'FilesButton'); sleep 4; Say "bestanden: $((Lijst | % { $_.Current.Name }) -join ' | ')"; Shot 'pa-lijst'
$los = Get-ChildItem $data -Recurse -File -ErrorAction SilentlyContinue | ? { $_.FullName -match 'bestanden' -and $_.Length -gt 8 } | ? { try { $b = [IO.File]::ReadAllBytes($_.FullName); $b[0] -eq 0x89 -and $b[1] -eq 0x50 } catch { $false } }; Say "leesbare foto op schijf: $([bool]$los)"
Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='.NET Runtime' } -MaxEvents 2 -ErrorAction SilentlyContinue | % { Say "FOUT crash: $($_.Message.Substring(0,[Math]::Min(900,$_.Message.Length)) -replace '\s+',' ')" }
$p.Kill(); Remove-Item 'C:\proef.png' -ErrorAction SilentlyContinue
Klaar @('^geopend: .*proef\.png.*proef\.png', 'Layers=True File=True', '^bewaard: Saved in FreeW3: proef-edited\.png', 'waarschuwt voor verlies: True', '^opnieuw: Saved in FreeW3: proef-edited\.png', '^bestanden: (?!.*proef-edited.*proef-edited).*proef-edited\.png', 'leesbare foto op schijf: False')

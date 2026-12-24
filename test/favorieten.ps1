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

# Favorieten beheren, de favorietenbalk, importeren en exporteren.
$enc = New-Object Text.UTF8Encoding $false
function Paneel($id) { (Id (Main) $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 3 }
function Tekst($id) { $e = Id (Main) $id; if ($e) { $e.Current.Name } else { '(niet zichtbaar)' } }
function Teksten($id) { (Id (Main) $id).FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | % { $_.Current.Name } }
function Tabs { ((Id (Main) 'TabList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | % { $_.Current.Name }) -join ' | ' }
function Weg { Get-Process FreeW3,msedgewebview2 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 3 }
function Sluit { (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); for ($i=0; $i -lt 30 -and -not $p.HasExited; $i++) { sleep -m 500 }; Weg }
function Rijen($id) { $l = Id (Main) $id; if ($l) { $l.FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))) } }
function Toon($id) { foreach ($r in Rijen $id) { Say "   $($r.Current.Name)" } }
function Rij($id, $tekst) { $r = Rijen $id | ? { $_.Current.Name -like $tekst } | select -First 1; if ($r) { $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1 } else { Say "FOUT rij $tekst ontbreekt" } }
function Bewaar($naam) { $f = "C:\fw-uit\$naam"; for ($i=0; $i -lt 20; $i++) { $d = El $A::RootElement $A::ClassNameProperty '#32770'; if ($d) { break }; sleep -m 400 }; sleep 1; if (-not $d) { Say 'FOUT geen opslagvenster'; return }; Say "voorstel: $((El $d $A::AutomationIdProperty '1001').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value)"; [System.Windows.Forms.SendKeys]::SendWait($f + '{ENTER}'); sleep 2; Say "bewaard: $(Test-Path $f) $(Status)" }
Weg; Remove-Item $data,C:\fw-uit -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data,C:\fw-uit | Out-Null
[IO.File]::WriteAllText("$data\settings.json", '{"SettingsVersion":12,"AutoUpdateEngine":false,"IctBasics":false,"Favorites":[{"Title":"HLN","Url":"https://www.hln.be/"},{"Title":"Debian_wiki","Url":"https://wiki.debian.org/"},{"Title":"Router","Url":"http://192.168.1.1/"}]}', $enc)
function Zet($id, $waarde) { (Id (Main) $id).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($waarde) }
function Balk { $b = Id (Main) 'FavoritesMore'; $r = (Id (Main) 'ButtonBar'); $k = (Main).FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) | ? { $_.Current.BoundingRectangle.Height -eq 28 -and -not $_.Current.AutomationId -and $_.Current.Name -and -not $_.Current.IsOffscreen }; "$(($k | % { $_.Current.Name }) -join ' | ') meer=$([bool]($b -and -not $b.Current.IsOffscreen))" }
function Menu { ($A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::MenuItem))) | ? { $_.Current.Name -ne 'System' } | % { $_.Current.Name }) -join ' | ' }
function Item($naam) { El $A::RootElement $A::NameProperty $naam }
function St { (Id (Main) 'StateText').Current.Name }
$p = Start-Process $exe -PassThru; sleep 25; Go 'https://example.com/'; sleep 6; Click (Id (Main) 'FavoriteButton'); sleep 1; Say "ster: $(Status)"
Say '== menu en balk'; Click (Id (Main) 'FavoritesButton'); sleep 1; Say (Menu); Shot 'fv-menu'; MuisOp (Item 'Favorietenbalk tonen'); sleep 2; Say "balk: $(Balk)"; Shot 'fv-balk'
Say '== beheren'; (Main).SetFocus(); [System.Windows.Forms.SendKeys]::SendWait('^+o'); sleep 3; Say (Tabs); Toon 'List'; Rij 'List' 'Debian_wiki*'; Zet 'TitleBox' 'Debian wiki'; $c = Id (Main) 'FolderBox'; $c.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('Werk / Linux'); Click (Id (Main) 'SaveButton'); sleep 1; Say (St); Toon 'List'; Say "balk: $(Balk)"; Shot 'fv-beheer'
Rij 'List' 'Router*'; Click (Id (Main) 'UpButton'); sleep 1; Say "$(St)"; Say "balk: $(Balk)"; Click (Id (Main) 'RemoveButton'); sleep 1; Say (St); Say "balk: $(Balk)"; Click (Id (Main) 'UndoButton'); sleep 1; Say (St); Say "balk: $(Balk)"
Click (Id (Main) 'NewButton'); sleep 1; Zet 'TitleBox' ''; Zet 'UrlBox' 'geen adres'; Click (Id (Main) 'SaveButton'); sleep 1; Say "fout adres: $(St)"; Zet 'UrlBox' 'www.voorbeeld.be'; Click (Id (Main) 'SaveButton'); sleep 1; Say (St); Click (Id (Main) 'SortButton'); sleep 1; Say "$(St) balk: $(Balk)"
Zet 'SearchBox' 'linux'; sleep 1; Say 'zoeken:'; Toon 'List'; Zet 'SearchBox' ''; sleep 1
Say '== exporteren en importeren'; (Id (Main) 'ExportButton').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Bewaar 'fav.html'; Say (St); Get-Content C:\fw-uit\fav.html | ? { $_ -match 'H3|HREF' } | % { Say "   $_" }
$html = '<!DOCTYPE NETSCAPE-Bookmark-file-1><DL><p>' + ((1..25 | % { "<DT><A HREF=`"https://site$_.example/`">Site nummer $_</A>" }) -join "`n") + '<DT><H3>Nieuws</H3><DL><p><DT><A HREF="https://www.vrt.be/">VRT</A><DT><A HREF="https://www.hln.be/">HLN</A></DL><p></DL>'; [IO.File]::WriteAllText('C:\fw-uit\in.html', $html)
(Id (Main) 'ImportButton').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); sleep 3; [System.Windows.Forms.SendKeys]::SendWait('C:\fw-uit\in.html{ENTER}'); sleep 3; Say (St); Say "balk: $(Balk)"; Shot 'fv-vol'; Click (Id (Main) 'FavoritesMore'); sleep 1; $m = Menu; Say "meer: $($m.Substring(0,[Math]::Min(200,$m.Length)))"; Shot 'fv-meer'; [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); sleep 1
Say '== openen'; $k = Nm (Main) 'Werk'; MuisOp $k; sleep 1; Say "map: $(Menu)"; [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); sleep 1; MuisOp (Nm (Main) 'Example Domain'); sleep 6; Say "klik: $(Tabs) $(Address)"; Click (Nm (Main) 'Example Domain'); sleep 5; Say "in een site-tabblad: $(Tabs)"
Say '== balk uit en herstart'; (Main).SetFocus(); [System.Windows.Forms.SendKeys]::SendWait('^+b'); sleep 2; Say "uit: $([bool](Nm (Main) 'Werk'))"; [System.Windows.Forms.SendKeys]::SendWait('^+b'); sleep 2; Weg; $p = Start-Process $exe -PassThru; sleep 20; Say "na herstart: $(Balk)"; Shot 'fv-herstart'; Weg
Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='.NET Runtime'} -MaxEvents 3 -ErrorAction SilentlyContinue | % { Say "CRASH $($_.Message.Substring(0, [Math]::Min(1500, $_.Message.Length)))" }
exit 0

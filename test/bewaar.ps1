# Een pagina of foto bewaren met rechtsklik: alles blijft in FreeW3.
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
Say '== pagina bewaren'
Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null
[IO.File]::WriteAllText("$data\settings.json", '{"SettingsVersion":13,"AutoUpdateEngine":false,"AutoUpdateApp":false,"IctBasics":false,"FilterLists":[]}', (New-Object Text.UTF8Encoding $false))
$p = Start-Process $exe -PassThru; sleep 25; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); sleep 2
$m = (Main).Current.BoundingRectangle; $px = $m.X + 60; $py = $m.Y + $m.Height - 90
function Venster { [bool]($A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ClassNameProperty, '#32770'))) | ? { $_.Current.Name -match 'Save|Opslaan' } | select -First 1) }
function Klikrechts($x, $y) { $global:kx = $x; $global:ky = $y; [void][M]::SetCursorPos([int]$x, [int]$y); sleep -m 300; [M]::mouse_event(8,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(16,0,0,0,[UIntPtr]::Zero); sleep 2 }
function Kiesmenu($dx, $dy) { Muis ($global:kx + $dx) ($global:ky + $dy) } # Het menu van de motor is niet zichtbaar voor UI Automation.
function Na($naam) { sleep 5; Say "${naam}: venster=$(Venster) $(Status)"; Shot "be-$naam"; if (Venster) { Toets '{ESC}'; sleep 1 } }
function Bewaar($naam, $keuze, $dan, $titel = 'Save page') { $w = DWin $titel 20; if (-not $w) { Say "FOUT geen venster $titel ($naam)"; Shot "be-$naam"; return }; if ($keuze) { (Id $w $keuze).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }; sleep 1; Shot "be-$naam"; Click (Id $w 'SaveButton'); for ($i = 0; $i -lt 40; $i++) { sleep 1; if ((Id $w 'SaveState').Current.Name -match 'stored|Could not|Stopped') { break } }; Say "${naam}: windows=$(Venster) $((Id $w 'SaveTitle').Current.Name) | $((Id $w 'SaveState').Current.Name)"; Shot "be-$naam-klaar"; Click (Id $w $dan); sleep 5 }
Klikrechts $px $py; Kiesmenu 30 -131; Bewaar 'startpagina' 'PdfChoice' 'CloseSaveButton'
Go 'https://example.com/'; sleep 7; Klikrechts $px $py; Kiesmenu 30 -164; Bewaar 'html' 'HtmlChoice' 'OpenSavedButton'; Say "html open: $(Address)"; Shot 'be-html-open'
Go 'https://www.wikipedia.org/'; sleep 9; Klikrechts $px $py; Shot 'be-wmenu'; Kiesmenu 30 -164; Bewaar 'beeld' 'PictureChoice' 'OpenSavedButton'; Say "beeld open: $(Address)"; Shot 'be-beeld-open'
Go 'https://www.wikipedia.org/'; sleep 9; Klikrechts $px $py; Kiesmenu 30 -164; $w = DWin 'Save page' 20; Say "onthoudt keuze: $((Id $w 'PictureChoice').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected)"; Bewaar 'tekst' 'TextChoice' 'ToFilesButton'; Say "naar files: $(Status)"
Go 'https://www.python.org/static/img/python-logo.png'; sleep 7; Klikrechts $px $py; Kiesmenu 30 -164; Bewaar 'foto' $null 'CloseSaveButton' 'Save file'
Say '== foto in een pagina'
$web = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://foto.test:8402/'); $l.Start(); Add-Type -AssemblyName System.Drawing; $b = New-Object Drawing.Bitmap 700, 420; $g = [Drawing.Graphics]::FromImage($b); $g.Clear([Drawing.Color]::Orange); $ms = New-Object IO.MemoryStream; $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $png = $ms.ToArray(); while ($true) { $c = $l.GetContext(); if ($c.Request.Url.AbsolutePath -like '*.png') { $c.Response.ContentType = 'image/png'; $d = $png } else { $c.Response.ContentType = 'text/html'; $d = [Text.Encoding]::UTF8.GetBytes('<title>Album</title><body style="margin:0"><img src="/oranje.png" style="display:block"><a href="/link.png" style="display:block;height:60px;background:#ccc">link</a>') }; $c.Response.OutputStream.Write($d, 0, $d.Length); $c.Response.Close() } }
Add-Content "$env:windir\System32\drivers\etc\hosts" "`n127.0.0.1 foto.test"; ipconfig /flushdns | Out-Null; sleep 3
Go 'http://foto.test:8402/'; sleep 7; Shot 'be-album'; Klikrechts ($m.X + 300) ($m.Y + 250); Shot 'be-albummenu'; Kiesmenu 50 60; sleep 4; Shot 'be-album-na'; $w = DWin 'Save file' 4; Say "eigen venster: $([bool]$w) naam=$(if ($w) { Val $w 'PageName' }) windows=$(Venster)"; if ($w) { Click (Id $w 'SaveButton'); sleep 4; Click (Id $w 'CloseSaveButton') }; sleep 3; Say "album: $(Status)"
Klikrechts ($m.X + 300) ($m.Y + 600); Shot 'be-linkmenu'; Muis ($global:kx + 50) ($global:ky - 130); sleep 6; Shot 'be-link-na'; Say "link: windows=$(Venster) $(Status)"
Click (Id (Main) 'FilesButton'); sleep 4; $namen = (Lijst | % { $_.Current.Name }) -join ' | '; Say "bestanden: $namen"; Shot 'be-lijst'; $maat = Lijst | ? { $_.Current.Name -like 'oranje*' } | select -First 1; if ($maat) { Say "maat: $(($maat.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -join ' ')"; Kies $maat.Current.Name; Click (Id (Main) 'OpenButton'); sleep 6; Shot 'be-oranje' }
$los = Get-ChildItem $data, "$env:USERPROFILE\Downloads", "$env:USERPROFILE\Documents", "$env:USERPROFILE\Desktop" -Recurse -File -ErrorAction SilentlyContinue | ? { $_.FullName -notmatch 'onderdelen|EBWebView|engine' -and $_.Length -gt 8 } | ? { try { $s = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($_.FullName), 0, 5); $s -like '%PDF*' -or $s -like '?PNG*' -or $s -like '<!doc*' } catch { $false } }; Say "leesbaar op schijf: $([bool]$los) $($los.FullName -join ' ')"
Get-ChildItem "$data\logs\*.log" | % { Get-Content $_ } | ? { $_ -match "MENU Image" } | select -First 14 | % { Say $_ }; $p.Kill()
Klaar @('^startpagina: windows=False Saved in FreeW3 . Start page\.pdf', '^html: windows=False Saved in FreeW3 . Example Domain\.html', '^html open: .*Example Domain\.html', '^beeld: windows=False Saved in FreeW3 . Wikipedia\.png', '^beeld open: .*Wikipedia\.png', '^onthoudt keuze: True', '^tekst: windows=False Saved in FreeW3 . Wikipedia\.txt', '^foto: windows=False Saved in FreeW3 . python-logo\.png', '^album: .*oranje\.png', '^link: windows=False .*link\.png', '^bestanden: (?=.*Start page\.pdf)(?=.*Example Domain\.html)(?=.*Wikipedia\.png)(?=.*Wikipedia\.txt).*python-logo', '^leesbaar op schijf: False')
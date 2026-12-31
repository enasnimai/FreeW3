# Pagina's vertalen op deze pc.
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
Say '== pagina vertalen'
Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
Zet '{"SettingsVersion":12,"AutoUpdateEngine":false,"AutoUpdateApp":false,"IctBasics":false,"AdBlockEnabled":false,"HttpsOnly":false,"FilterLists":[]}'
$srv = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8612/'); $l.Start()
  while ($true) { $c = $l.GetContext(); $a = $c.Response; $a.ContentType = 'text/html; charset=utf-8'; $a.AppendHeader('Content-Security-Policy', "default-src 'none'; script-src 'unsafe-inline'; require-trusted-types-for 'script'")
    $deel = if ($c.Request.Url.AbsolutePath -eq '/twee') { '<h1>De tweede pagina</h1><p>Hier staat nog een verhaal over de kat en de tuin van de buren, dat ook in het Nederlands is.</p>' }
      elseif ($c.Request.Url.AbsolutePath -eq '/geheim') { '<h1>Aanmelden bij de winkel</h1><p>Vul hier het wachtwoord van de winkel in en klik op de knop om te beginnen.</p><input type=password>' }
      else { '<h1>De hond en de kat</h1><p>De <b>grote bruine hond</b> springt over het hek en loopt weg naar het <a href="/twee">bos achter het huis</a>.</p><p>Gisteren heeft de regering beslist dat er een nieuwe wet komt voor het verkeer in de stad.</p><button onclick="const p=document.createElement(''p'');p.textContent=''De winkel is vandaag gesloten.'';document.body.append(p);this.remove()">Toon meer</button><p class=notranslate>Blijf hier af</p>' }
    $b = [Text.Encoding]::UTF8.GetBytes("<!doctype html><html lang=en><title>Een verhaal over dieren</title><body>$deel"); $a.OutputStream.Write($b, 0, $b.Length); $a.Close() } }
function Pagina { $d = $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Document))) | ? { -not $_.Current.IsOffscreen } | select -First 1; if ($d) { ($d.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | % { $_.Current.Name.Trim() }) -join ' ' } }
function Balk { $x = Id (Main) 'TranslateText'; if ($x) { $x.Current.Name } else { '(geen balk)' } }
function Keuze($id) { $x = Id (Main) $id; $s = $x.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection(); if ($s) { $s[0].Current.Name } else { '(leeg)' } }
function Kiezen($id, $naam) { $x = Id (Main) $id; $x.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); sleep 1; $i = El $x $A::NameProperty $naam; if (-not $i) { Say "FOUT $naam niet te kiezen"; return }; $i.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep -m 500; $x.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse(); sleep -m 500 }
function TotVertaald($n = 120) { $k = [Diagnostics.Stopwatch]::StartNew(); $vorig = ''; while ($k.Elapsed.TotalSeconds -lt $n) { $x = Balk; if ($x -ne $vorig) { $vorig = $x; if ($x -notmatch 'Adding') { Say "   $([int]$k.Elapsed.TotalSeconds) s: $x" } }; if ($x -match '^Translated from|stopped|Could not') { break }; sleep -m 700 } }
$p = Start-Process $exe -PassThru; sleep 25; Go 'http://localhost:8612/'; sleep 4; Say "eerst: $(Pagina)"
Toets '^+y'; sleep 6; Say "balk: van $(Keuze 'TranslateFrom') naar $(Keuze 'TranslateTo'); $(Balk)"; Shot 'ta-balk'
Kiezen 'TranslateTo' 'English'; Click (Id (Main) 'TranslateButton'); sleep 2; Shot 'ta-ophalen'; TotVertaald
Say "vertaald: $(Pagina)"; Shot 'ta-vertaald'
Click (Nm (Main) 'Show more'); sleep 6; Say "later erbij: $(Pagina)"
Click (Nm (Main) 'Show original'); sleep 2; Say "origineel: $(Pagina)"
Click (Id (Main) 'TranslateButton'); TotVertaald; Go 'http://localhost:8612/twee'; sleep 12; Say "volgende pagina: $(Pagina); $(Balk)"
Kiezen 'TranslateTo' 'French'; Click (Id (Main) 'TranslateButton'); TotVertaald; Say "frans: $(Pagina)"; Shot 'ta-frans'
Click (Id (Main) 'TranslateMoreButton'); sleep 3; Shot 'ta-talen'; Click (Id (Main) 'LanguagesUpdateButton'); sleep 8; Say "bijwerken: $((Id (Main) 'LanguagesState').Current.Name)"
Click (Nm (Main) ('Remove English ' + [char]0x2192 + ' French')); sleep 2; Say "weg: $((Id (Main) 'LanguagesState').Current.Name); over: $((Get-ChildItem "$data\onderdelen\Languages" -Directory).Name -join ', ')"
Click (Nm (Main) 'Close tab'); sleep 1
$net = Get-NetTCPConnection -State Established -ErrorAction SilentlyContinue | ? { $_.RemoteAddress -notmatch '^(127\.|::1)' -and (Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue).Name -eq 'FreeW3' } | % { "$($_.RemoteAddress):$($_.RemotePort)" }; Say "verbindingen van FreeW3: $($net -join ', ')"
Get-Process msedgewebview2 | sort WorkingSet64 -Descending | select -First 2 | % { Say "geheugen $([int]($_.WorkingSet64 / 1MB)) MB" }
$p.Kill(); Stop-Job $srv; Remove-Job $srv -Force
sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; Klaar @('balk: van Dutch naar English', '^vertaald: .*(dog).*(fence)', '^vertaald: .*Blijf hier af', 'later erbij: .*store|later erbij: .*shop', 'origineel: .*grote bruine hond', 'volgende pagina: .*second page', 'frans: .*(chat|jardin)', 'bijwerken: You have the latest', 'over: .*nl_en')

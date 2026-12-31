# Downloads gaan rechtstreeks versleuteld naar Files.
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
Say '== downloads nooit leesbaar op schijf'
Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; Remove-Item C:\uit -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory C:\uit | Out-Null
Zet '{"SettingsVersion":12,"AutoUpdateEngine":false,"AutoUpdateApp":false,"IctBasics":false,"AdBlockEnabled":false,"HttpsOnly":false,"FilterLists":[]}'
$srv = Start-Job {
  $blok = [Text.Encoding]::ASCII.GetBytes(('KROKODIL-4242 ' * 74900).Substring(0, 1048576)); $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8611/'); $l.Start(); $eens = @{}
  while ($true) { $c = $l.GetContext(); $q = $c.Request; $a = $c.Response; $pad = $q.Url.AbsolutePath
    try {
      Add-Content C:\uit\verzoeken.txt "$($q.HttpMethod) $pad koek=$($q.Cookies['koek'].Value) bereik=$($q.Headers['Range']) agent=$($q.UserAgent.Length)"
      if ($pad -eq '/') { $a.ContentType = 'text/html'; $a.AppendHeader('Set-Cookie', 'koek=ja; path=/'); $b = [Text.Encoding]::UTF8.GetBytes('<title>begin</title><form method=post action="/eenmalig"><input name=a value=1><button>Haal eenmalig</button></form><a href="/nieuw" target="_blank">In nieuw tabblad</a>'); $a.OutputStream.Write($b, 0, $b.Length); $a.Close(); continue }
      if ($pad -eq '/groot') { $n = 150; $a.AppendHeader('Accept-Ranges', 'bytes'); $a.AppendHeader('ETag', '"g1"'); $van = 0; if ($q.Headers['Range'] -match 'bytes=(\d+)-') { $van = [long]$Matches[1]; $a.StatusCode = 206; $a.AppendHeader('Content-Range', "bytes $van-$($n * 1MB - 1)/$($n * 1MB)") }
        $a.ContentType = 'application/octet-stream'; $a.AppendHeader('Content-Disposition', 'attachment; filename="groot.bin"'); $a.ContentLength64 = $n * 1MB - $van
        $at = $van; $stuk = 0; while ($at -lt $n * 1MB) { $o = [int]($at % 1MB); $a.OutputStream.Write($blok, $o, 1MB - $o); $at += 1MB - $o; if ($van -gt 0 -or $eens['groot']) { if (++$stuk -eq 60 -and -not $eens['weg']) { $eens['weg'] = 1; $a.Abort(); throw 'weg' } }; Start-Sleep -Milliseconds 25 }; $a.Close(); continue }
      if ($pad -eq '/eenmalig' -and $eens['post']) { $a.StatusCode = 410; $a.Close(); continue }; if ($pad -eq '/eenmalig') { $eens['post'] = 1 }
      $a.ContentType = 'application/octet-stream'; $a.AppendHeader('Content-Disposition', "attachment; filename=`"$($pad.Trim('/')).bin`""); $a.ContentLength64 = 6MB
      for ($i = 0; $i -lt 6; $i++) { $a.OutputStream.Write($blok, 0, 1MB); $a.OutputStream.Flush(); Start-Sleep -Milliseconds 900 }; $a.Close()
    } catch { if ($pad -eq '/groot') { $eens['groot'] = 1 }; try { $a.Abort() } catch { } } } }
$wacht = Start-Job -ArgumentList $data { param($map) $gezien = @{}; while ($true) { foreach ($f in Get-ChildItem $map -Recurse -File -ErrorAction SilentlyContinue | ? { $_.Length -gt 100KB -and $_.FullName -notmatch 'BrowserMetrics|\\Default\\Cache|onderdelen' }) { try { $s = [IO.File]::Open($f.FullName, 'Open', 'Read', 'ReadWrite,Delete'); $b = New-Object byte[] 200000; $n = $s.Read($b, 0, $b.Length); $s.Close(); if ([Text.Encoding]::ASCII.GetString($b, 0, $n).Contains('KROKODIL-4242') -and -not $gezien[$f.Name]) { $gezien[$f.Name] = 1; "LEESBAAR $($f.FullName)" } } catch { } }; Start-Sleep -Milliseconds 200 } }
function Titels { ((Id (Main) 'TabList').FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | % { $_.Current.Name }) -join ' | ' }
function Rij { $x = Id (Main) 'DownloadStateText'; if ($x) { $x.Current.Name } else { '-' } }
function TotKlaar($naam, $n = 90) { for ($i = 0; $i -lt $n; $i++) { sleep 1; if ((Status) -match "Downloaded into FreeW3: $naam|Could not|stopped") { break } }; "$i s: $(Status)" }
$p = Start-Process $exe -PassThru; sleep 25; Go 'http://localhost:8611/'; sleep 4
Go 'http://localhost:8611/gewoon'; sleep 3; Say "bezig: $(Rij)"; Shot 'di-bezig'; Say "gewoon na $(TotKlaar 'gewoon')"; Say "pagina staat er nog: $(Titels); adres: $(Address)"
Go 'http://localhost:8611/verder'; sleep 3; Go 'http://localhost:8611/'; sleep 2; Say "weg van de pagina: $(Rij); $(Titels)"; Say "verder na $(TotKlaar 'verder')"
$k = Nm (Main) 'Haal eenmalig'; if ($k) { Click $k }; sleep 2; Say "eenmalig na $(TotKlaar 'eenmalig')"
$k = Nm (Main) 'In nieuw tabblad'; if ($k) { Click $k }; sleep 2; Say "nieuw tabblad na $(TotKlaar 'nieuw'); $(Titels)"; Shot 'di-nieuw'
Go 'http://localhost:8611/groot'; sleep 3; Say "groot: $(Rij)"; Go 'http://localhost:8611/'; sleep 3; Say "verder gesurft: $(Titels); $(Rij)"
Click (Id (Main) 'PauseDownloadButton'); sleep 2; $a1 = Rij; sleep 3; Say "pauze: $a1 -> $(Rij)"; Click (Id (Main) 'PauseDownloadButton'); Say "groot na $(TotKlaar 'groot' 150)"
Say "tijdens het downloaden gezien: $((Receive-Job $wacht) -join '; ')."
Bestanden; Say "lijst: $((Lijst | % { $_.Current.Name }) -join ' | ')"; Shot 'di-lijst'
Kies 'groot.bin'; Click (Id (Main) 'ExportButton'); Dialoog 'Export to your PC' 'C:\uit\groot.bin'; sleep 8; $blok = [Text.Encoding]::ASCII.GetBytes(('KROKODIL-4242 ' * 74900).Substring(0, 1048576)); $f = [IO.File]::OpenRead('C:\uit\groot.bin'); $b = New-Object byte[] 1MB; $goed = $f.Length -eq 150MB; $h = [BitConverter]::ToString([Security.Cryptography.MD5]::Create().ComputeHash($blok)); while (($n = $f.Read($b, 0, 1MB)) -gt 0) { if ([BitConverter]::ToString([Security.Cryptography.MD5]::Create().ComputeHash($b, 0, $n)) -ne $h) { $goed = $false } }; $f.Close(); Say "groot klopt: $goed"
Get-Content C:\uit\verzoeken.txt | ? { $_ -notmatch 'favicon' } | % { Say "  $_" }
$p.Kill(); Stop-Job $srv, $wacht; Remove-Job $srv, $wacht -Force
sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; Klaar @('verder na .*Downloaded into FreeW3: verder', 'gewoon na .*Downloaded into FreeW3: gewoon', 'pagina staat er nog: begin; adres: http://localhost:8611/$', 'eenmalig na .*Downloaded into FreeW3: eenmalig', 'nieuw tabblad na .*Downloaded', 'verder gesurft: begin', 'groot na .*Downloaded', 'gezien: \.$', 'groot klopt: True', 'GET /groot koek=ja bereik=bytes')

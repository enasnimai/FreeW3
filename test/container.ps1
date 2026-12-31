# Container: downloads binnenhouden, openen en exporteren. Slot: wachtwoord, herstelcode, pin en USB-sleutel, en alles versleuteld op schijf.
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
function Tabs { $l = Id (Main) 'TabList'; @($l.FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition)).Count }
function Logs { Get-ChildItem "$data\logs\freew3-*.log" -ErrorAction SilentlyContinue | % { [IO.File]::ReadAllText($_.FullName, [Text.Encoding]::UTF8) } }
function Events { @(Get-WinEvent -FilterHashtable @{ LogName = 'FreeW3'; ProviderName = 'FreeW3' } -ErrorAction SilentlyContinue) }
function Zet($json) { New-Item -ItemType Directory -Force $data | Out-Null; [IO.File]::WriteAllText("$data\settings.json", $json, $enc) }
function Weg { Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 3 }
Weg

$geheim = 'KROKODIL-7731'; $koek = 'KOEKJE-5519'
$srv = Start-Job -ArgumentList $geheim, $koek { param($geheim, $koek) $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8504/'); $l.Start(); while ($true) { $c = $l.GetContext(); $u = $c.Request.Url.AbsolutePath; $c.Response.ContentType='application/octet-stream'
  if ($u -like '/dl/*') { $n = $u.Substring(4); $c.Response.AddHeader('Content-Disposition', "attachment; filename=$n"); $b = if ($n -like '*.exe') { [byte[]](0x4D,0x5A) + (New-Object byte[] 3000) } elseif ($n -like '*.bin') { New-Object byte[] 40000000 } else { [Text.Encoding]::UTF8.GetBytes("# $geheim`r`nWrite-Host 1`r`n") } }
  else { $c.Response.ContentType='text/html'; if ($u -eq '/koek') { $c.Response.AddHeader('Set-Cookie', "k=$koek; Max-Age=999999; Path=/") }; $b = [Text.Encoding]::UTF8.GetBytes("<title>cookie: $($c.Request.Headers['Cookie'])</title>$u"); [IO.File]::AppendAllText('C:\cont-log.txt', "$u $($c.Request.Headers['Cookie'])`n") }
  $c.Response.OutputStream.Write($b,0,$b.Length); $c.Response.Close() } }
function Lek($wat) { $f = @(Get-ChildItem $data -Recurse -File -Force -ErrorAction SilentlyContinue | ? { $_.Length -lt 60MB } | ? { try { $s = [IO.File]::Open($_.FullName,'Open','Read','ReadWrite'); $m = New-Object IO.MemoryStream; $s.CopyTo($m); $s.Close(); [Text.Encoding]::GetEncoding(28591).GetString($m.ToArray()).Contains($wat) } catch { $false } }); "$($f.Count) $(($f | select -First 3 | % { $_.FullName.Replace($data,'') }) -join ' ')" }
function Sluit { [void](Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); for ($i=0; $i -lt 60; $i++) { if (-not (Get-Process FreeW3 -ErrorAction SilentlyContinue)) { break }; sleep 1 }; Say "   gesloten na $i s" }
function Main { Win 'FreeW3 Browser*' }
function Slot { DWin 'FreeW3 is locked' 60 }
function Open1($w, $id, $tekst) { Val $w $id $tekst; Click (Id $w 'OpenButton'); sleep 5 }
function Toets($k) { [System.Windows.Forms.SendKeys]::SendWait($k); sleep 1 }
function Inst($id) { Click (Nm (Main) 'Settings'); $w = DWin 'Settings'; (Id $w 'CatAll').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Click (Id $w $id); sleep 2 }
function Lijst { (Id (Main) 'List').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))) | % { $_ } }
function Kies($naam) { $r = Lijst | ? { $_.Current.Name -eq $naam }; if (-not $r) { Say "FOUT $naam niet in de lijst"; return }; $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1 }
function Dialoog($titel, $pad) { $d = Dlg $titel 30; if (-not $d) { Say "FOUT geen venster $titel"; Shot 'none'; return }; sleep 1; Toets ('^a' + $pad.Replace('~','{~}')); Toets '{ENTER}'; sleep 3 }
Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; Get-ChildItem "$env:USERPROFILE\Downloads" | Remove-Item -Force -ErrorAction SilentlyContinue
Zet '{"AutoUpdateEngine":false,"SettingsVersion":12,"FilterLists":[],"IctBasics":false,"HomePage":"http://localhost:8504/thuis"}'

Say '== downloads blijven binnen'
$p = Start-Process $exe -PassThru; sleep 20; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); sleep 2
Go 'http://localhost:8504/koek'; sleep 4; Go 'http://localhost:8504/dl/proef.ps1'; sleep 5; Say "status: $(Status)"; Shot 'ct-download'
Go 'http://localhost:8504/dl/setup.exe'; sleep 5; Go 'http://localhost:8504/dl/groot.bin'; sleep 8
Say "in map Downloads: $(@(Get-ChildItem "$env:USERPROFILE\Downloads" -File).Count); inhoud leesbaar op schijf: $(Lek $geheim); naam leesbaar: $(Lek 'proef.ps1')"
Click (Id (Main) 'FilesButton'); sleep 3; Say "lijst: $((Lijst | % { $_.Current.Name }) -join ' | ')"; Shot 'ct-lijst'
Say '== voortgang van een download'
$traag = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8599/'); $l.Start(); $broken = $false
  while ($true) { $c = $l.GetContext(); $r = $c.Response; $u = $c.Request.Url.AbsolutePath; $size = 24000000; $from = 0
    try {
      $r.ContentType = 'application/octet-stream'; $r.AddHeader('Content-Disposition', "attachment; filename=$($u.Trim('/'))"); $r.AddHeader('ETag', '"abc"'); $r.AddHeader('Accept-Ranges', 'bytes')
      if ($c.Request.Headers['Range'] -match 'bytes=(\d+)-') { $from = [int]$Matches[1]; $r.StatusCode = 206; $r.AddHeader('Content-Range', "bytes $from-$($size - 1)/$size") }
      if ($u -eq '/onbekend.bin') { $r.SendChunked = $true } else { $r.ContentLength64 = $size - $from }
      $b = New-Object byte[] 200000; for ($n = $from; $n -lt $size; $n += $b.Length) { $r.OutputStream.Write($b, 0, [Math]::Min($b.Length, $size - $n)); $r.OutputStream.Flush(); Start-Sleep -Milliseconds 100
        if ($u -eq '/breuk.bin' -and -not $broken -and $n -gt 6000000) { $broken = $true; $r.Abort(); break } }
      $r.Close() } catch { } } }
sleep 3
function Rij { $e = Id (Main) 'DownloadStateText'; if ($e) { $e.Current.Name } else { '(geen)' } }
function Knoop($id) { $e = Id (Main) $id; if ($e) { Click $e } else { Say "FOUT geen $id" } }
function Wacht($s) { for ($i = 0; $i -lt $s; $i++) { if (-not (Id (Main) 'DownloadStateText')) { return $i }; sleep 1 }; "nog bezig: $(Rij)" }
Go 'http://localhost:8599/traag.bin'; sleep 1; Say "na 1 s: $(Rij)"; sleep 4; Say "na 5 s: $(Rij); balk: $((Id (Main) 'DownloadProgress').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).Current.Value -gt 0); badge: $((Id (Main) 'FilesBadge').Current.Name)"; Shot 'vg-bezig'
Knoop 'PauseDownloadButton'; sleep 2; $a1 = Rij; sleep 3; Say "gepauzeerd: $a1; blijft staan: $($a1 -eq (Rij)); knop: $((Id (Main) 'PauseDownloadButton').Current.Name)"; Shot 'vg-pauze'
Knoop 'PauseDownloadButton'; sleep 3; Say "verder: $(Rij)"; Knoop 'FilesButton'; sleep 2; Shot 'vg-files'; Say "klaar na $(Wacht 60) s; $(Status)"; Shot 'vg-klaar'
Go 'http://localhost:8599/stop.bin'; sleep 3; Say "voor stop: $(Rij)"; Knoop 'StopDownloadButton'; sleep 2; Say "na stop: $(Rij); $(Status)"
Go 'http://localhost:8599/pauzestop.bin'; sleep 3; Knoop 'PauseDownloadButton'; sleep 2; Knoop 'StopDownloadButton'; sleep 2; Say "gepauzeerd en dan stop: $(Rij); $(Status)"
sleep 25; Go 'http://localhost:8599/breuk.bin'; sleep 8; Say "verbinding weg: $(Rij); $(Status)"; Shot 'vg-breuk'; if ((Id (Main) 'PauseDownloadButton').Current.Name -eq 'Resume') { Knoop 'PauseDownloadButton' }; sleep 2; Say "regels: $(@((Main).FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::AutomationIdProperty, 'DownloadStateText')))).Count)"; Say "hervat: $(Rij)"; Say "klaar na $(Wacht 60) s; $(Status)"; Knoop 'FilesButton'; sleep 2; Say "grootte: $((((Lijst | ? { $_.Current.Name -eq 'breuk.bin' }).FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) | % { $_.Current.Name }) -join ' ')"
Go 'http://localhost:8599/onbekend.bin'; sleep 4; Say "grootte onbekend: $(Rij); badge: $((Id (Main) 'FilesBadge').Current.Name)"; Shot 'vg-onbekend'; Say "klaar na $(Wacht 60) s; $(Status)"
Toets '^t'; sleep 5; Go 'http://localhost:8599/twee1.bin'; sleep 2; Knoop 'PauseDownloadButton'; Go 'http://localhost:8504/dl/groot2.bin'; sleep 1; Shot 'vg-twee'; sleep 2; Click (Nm (Main) 'Hide downloads'); sleep 1; Say "verborgen: $(Rij); badge: $((Id (Main) 'FilesBadge').Current.Name)"; Knoop 'FilesButton'; sleep 2; Knoop 'PauseDownloadButton'; Say "klaar na $(Wacht 40) s; $(Status)"
Toets '^t'; sleep 5; Go 'http://localhost:8599/dicht.bin'; sleep 3; Toets '^w'; sleep 3; $a1 = Rij; sleep 3; Say "tabblad dicht, download loopt door: $a1 -> $(Rij)"; Say "klaar na $(Wacht 40) s; $(Status)"
Go 'http://localhost:8599/sluiten.bin'; sleep 3; [void](Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); $v = DWin 'Download running' 10; Say "sluiten vraagt: $([bool]$v)"; Shot 'vg-sluiten'; if ($v) { MuisOp (Nm $v 'No') }; sleep 2; Say "nog open: $([bool](Main)) $(Rij)"; Knoop 'StopDownloadButton'; sleep 2
Knoop 'FilesButton'; sleep 2; $lijst = (Lijst | % { $_.Current.Name }) -join ' | '; Say "lijst: $lijst"
Stop-Job $traag; Remove-Job $traag -Force
foreach ($n in 'traag.bin','breuk.bin','onbekend.bin','groot2.bin','twee1.bin','dicht.bin') { Kies $n; Click (Id (Main) 'RemoveButton'); $v = DWin 'Remove' 6; if ($v) { MuisOp (Nm $v 'Yes') }; sleep 1 }
Say "over: $((Lijst | % { $_.Current.Name }) -join ' | ')"
Say '== openen'
Kies 'proef.ps1'; Click (Id (Main) 'OpenButton'); sleep 8; Say "adres: $(Address)"; Shot 'ct-editor'
Muis 500 450; Toets '^{END}'; Toets 'Get-Date'; Toets '^s'; sleep 2; Say "na bewaren: $(Status)"; Shot 'ct-editor2'
Click (Id (Main) 'FilesButton'); sleep 2; Kies 'setup.exe'; Click (Id (Main) 'OpenButton'); sleep 3; Say "exe: $(Status)"; Say "knop Windows-apps: $((Id (Main) 'OutsideButton') -and -not (Id (Main) 'OutsideButton').Current.IsOffscreen)"
Click (Id (Main) 'FilesButton'); sleep 2; Kies 'proef.ps1'; Click (Id (Main) 'ExportButton'); $v = DWin 'Export' 10; Say "script waarschuwt: $([bool]$v)"; if ($v) { MuisOp (Nm $v 'Yes') }; Dialoog 'Export to your PC' 'C:\uit-proef.ps1'; Say "uit: $((Get-Content C:\uit-proef.ps1 -Raw) -replace '\s+',' ') merk: $((Get-Content C:\uit-proef.ps1 -Stream Zone.Identifier -ErrorAction SilentlyContinue) -join ' ')"

Say '== slot met wachtwoord'
Inst 'LockSetButton'; $w = DWin 'Lock on FreeW3'; sleep 6; Say "toestel: $((Id $w 'DeviceText').Current.Name)"; Val $w 'FirstBox' 'Welkom2026!'; Val $w 'SecondBox' 'Welkom2026!'; Click (Id $w 'NextButton'); sleep 1; Say "zwak: $((Id $w 'MessageText').Current.Name)"
Val $w 'FirstBox' 'paard batterij nietje lamp'; Val $w 'SecondBox' 'paard batterij nietje lamp'; Say "$((Id $w 'StrengthText').Current.Name)"; Shot 'sl-kies'; Click (Id $w 'NextButton'); sleep 1; $code = (Id $w 'CodeText').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value; Say "code: $($code.Length) tekens; knop voor bevestigen: $((Id $w 'NextButton').Current.IsEnabled)"; Shot 'sl-code'
(Id $w 'KeptBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep 1; Click (Id $w 'NextButton'); sleep 8; Say "status: $(Status)"; Say "instellingen: $([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$data\settings.json")[0..3])); wachtwoord of code op schijf: $(Lek 'nietje') / $(Lek $code)"
Say '== op slot tijdens gebruik'
Click (Id (Main) 'LockButton') ; sleep 1; $w = Slot; Say "slotscherm: $([bool]$w) hoofdvenster zichtbaar: $([bool](Win 'FreeW3 Browser*'))"; Shot 'sl-scherm'; Open1 $w 'SecretBox' 'fout'; Say "fout: $((Id $w 'MessageText').Current.Name)"; Open1 $w 'SecretBox' 'paard batterij nietje lamp'; Say "open: $([bool](Main)) $(Address)"
Say '== sluiten versleutelt het profiel'
Say "cookie leesbaar terwijl FreeW3 draait (door Windows versleuteld): $(Lek $koek)"
Go 'http://localhost:8504/geschiedenis-test'; sleep 3; Sluit; Say "mappen: $((Get-ChildItem $data).Name -join ', ')"; Say "geschiedenis leesbaar: $(Lek 'geschiedenis-test'); inhoud: $(Lek $geheim)"
Say '== start met een link terwijl het slot erop zit'
Start-Process $exe; $w = Slot; Open1 $w 'SecretBox' 'paard batterij nietje lamp'; sleep 15; Click (Id (Main) 'LockButton'); sleep 2; $w = Slot; [void]$w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); sleep 2
$c1 = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, 'FreeW3 is locked')), (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window))); $d = $A::RootElement.FindFirst($T::Descendants, $c1); if ($d) { MuisOp (Id $d '6') } else { Say 'FOUT geen vraag bij het slot' }
$gezien = $false; for ($i = 0; $i -lt 60; $i++) { if (Win 'FreeW3 Browser*') { $gezien = $true }; if (-not (Get-Process FreeW3 -ErrorAction SilentlyContinue)) { break }; sleep -m 500 }; Say "vanuit het slot gesloten na $($i / 2) s; venster nog in beeld geweest: $gezien"
Remove-Item C:\cont-log.txt; Start-Process $exe -ArgumentList '--open http://localhost:8504/link'; $w = Slot; Say "slot bij start: $([bool]$w)"; sleep 2; Say "niets geladen: $(-not (Test-Path C:\cont-log.txt))"; Open1 $w 'SecretBox' 'paard batterij nietje lamp'; sleep 15; Say "adres: $(Address); server zag: $((Get-Content C:\cont-log.txt) -join ' ; ')"
Click (Id (Main) 'FilesButton'); sleep 3; Say "bestanden: $((Lijst | % { $_.Current.Name }) -join ' | ')"; Sluit

Say '== herstelcode'
$oud = [IO.File]::ReadAllBytes("$data\kluis.json")
Start-Process $exe; $w = Slot; Click (Id $w 'CodeButton'); sleep 1; Open1 $w 'CodeBox' 'AAAA-AAAA-AAAA-AAAA-AAAA-AAAA-AAAA-AAAA'; Say "foute code: $((Id $w 'MessageText').Current.Name)"; Open1 $w 'CodeBox' $code; $n = DWin 'Lock on FreeW3'; sleep 6; Say "nieuwe sleutel verplicht: $([bool]$n)"; [void]$n.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); sleep 1; Say "wegklikken: $((Id $n 'MessageText').Current.Name)"
(Id $n 'PinKind').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Val $n 'FirstBox' '4821'; Val $n 'SecondBox' '4821'; Click (Id $n 'NextButton'); sleep 1; $code2 = (Id $n 'CodeText').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value; Say "andere code: $($code2 -ne $code)"; (Id $n 'KeptBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep 1; Click (Id $n 'NextButton'); sleep 25; Say "open: $([bool](Main)) $(Status)"
Click (Id (Main) 'FilesButton'); sleep 3; Kies 'proef.ps1'; Click (Id (Main) 'OpenButton'); sleep 8; Shot 'sl-na-herstel'; Say "oude hoofdsleutels weg: $((Get-Content "$data\kluis.json" -Raw) -match '"Older":""')"; Sluit
Start-Process $exe; $w = Slot; sleep 1; Say "pin waarschuwt: $((Id $w 'SwitchBox').Current.Name)"; Shot 'sl-pin'; Click (Id $w 'CodeButton'); sleep 1; Open1 $w 'CodeBox' $code; Say "oude code: $((Id $w 'MessageText').Current.Name)"; Click (Id $w 'CodeButton'); sleep 1; (Id $w 'SwitchBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); Open1 $w 'SecretBox' '4821'; sleep 15

Say '== overstappen op USB-sleutel met wachtwoord'
$vhd = 'C:\stick.vhd'; "create vdisk file=$vhd maximum=64`r`nselect vdisk file=$vhd`r`nattach vdisk`r`ncreate partition primary`r`nformat fs=fat32 quick label=PROEFSTICK`r`nassign letter=U" | Set-Content C:\dp.txt -Encoding ascii; diskpart /s C:\dp.txt | Out-Null; Say "stick: $(Test-Path U:\)"
$n = DWin 'Lock on FreeW3' 20; Say "overstapvenster: $([bool]$n)"; sleep 5; (Id $n 'UsbPasswordKind').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Click (Nm $n 'Refresh'); sleep 1; $cb = Id $n 'StickBox'; Say "vooraf gekozen: $(@($cb.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()).Count)"; $cb.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); sleep 1; $it = $cb.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty,[System.Windows.Automation.ControlType]::ListItem))) | ? { $_.Current.Name -like 'PROEFSTICK*' }; if ($it) { $it.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } else { Say 'FOUT stick niet in lijst' }; $cb.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse(); sleep 1; Say "gekozen stick: $((Id $n 'StickBox').FindFirst($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty,[System.Windows.Automation.ControlType]::Text))).Current.Name)"
Val $n 'FirstBox' 'groene fiets zonder zadel'; Val $n 'SecondBox' 'groene fiets zonder zadel'; Shot 'sl-usb'; Click (Id $n 'NextButton'); sleep 1; Say "$((Id $n 'MessageText').Current.Name)op de stick: $((Get-ChildItem U:\ -Force -File).Name -join ', ')"; (Id $n 'KeptBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep 1; Click (Id $n 'NextButton'); sleep 8; Say "status: $(Status)"
"select vdisk file=$vhd`r`ndetach vdisk" | Set-Content C:\dp2.txt -Encoding ascii; diskpart /s C:\dp2.txt | Out-Null; sleep 4; $w = Slot; Say "stick eruit, slot: $([bool]$w)"; Open1 $w 'SecretBox' 'groene fiets zonder zadel'; Say "zonder stick: $((Id $w 'MessageText').Current.Name)"; Shot 'sl-usb-weg'
"select vdisk file=$vhd`r`nattach vdisk" | Set-Content C:\dp3.txt -Encoding ascii; diskpart /s C:\dp3.txt | Out-Null; sleep 4; Open1 $w 'SecretBox' 'groene fiets zonder zadel'; Say "met stick: $([bool](Main))"
Say '== slot eraf'
Inst 'LockRemoveButton'; MuisOp (Nm (DWin 'Remove lock' 10) 'Yes'); sleep 4; Say "status: $(Status) kluis weg: $(-not (Test-Path "$data\kluis.json")) instellingen leesbaar: $((Get-Content "$data\settings.json" -Raw) -match 'HomePage')"; Sluit; Say "mappen: $((Get-ChildItem $data).Name -join ', ')"
Start-Process $exe; sleep 18; Click (Id (Main) 'FilesButton'); sleep 3; Say "bestanden: $((Lijst | % { $_.Current.Name }) -join ' | ')"; Go 'http://localhost:8504/laatste'; sleep 4; Say "cookie na alles: $((Get-Content C:\cont-log.txt | select -Last 1))"
Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='.NET Runtime' } -MaxEvents 2 -ErrorAction SilentlyContinue | % { Say "crash: $($_.Message.Substring(0,[Math]::Min(900,$_.Message.Length)) -replace '\s+',' ')" }
Weg; diskpart /s C:\dp2.txt | Out-Null; Stop-Job $srv
exit 0

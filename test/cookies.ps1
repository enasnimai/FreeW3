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

# Cookiebeheer met eigen testsites: bekijken, wissen, beschermen, uitzonderingen en wissen bij het sluiten.
$enc = New-Object Text.UTF8Encoding $false
function Paneel($id) { (Id (Main) $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 3 }
function Tekst($id) { $e = Id (Main) $id; if ($e) { $e.Current.Name } else { '(niet zichtbaar)' } }
function Teksten($id) { (Id (Main) $id).FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | % { $_.Current.Name } }
function Tabs { ((Id (Main) 'TabList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | % { $_.Current.Name }) -join ' | ' }
function Weg { Get-Process FreeW3,msedgewebview2 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 3 }
function Sluit { (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); for ($i=0; $i -lt 30 -and -not $p.HasExited; $i++) { sleep -m 500 }; Weg }
Weg; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null
Add-Content "$env:SystemRoot\System32\drivers\etc\hosts" "`r`n127.0.0.1 gewoon.test beschermd.test"
$log = "$env:TEMP\koek.txt"; Remove-Item $log -ErrorAction SilentlyContinue
$srv = Start-Job -ArgumentList $log { param($log)
  $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://+:8301/'); $l.Prefixes.Add('http://127.0.0.1:8302/'); $l.Start()
  while ($true) { $c = $l.GetContext(); $q = $c.Request; $r = $c.Response; $pad = $q.Url.AbsolutePath
    if ($pad -ne '/favicon.ico') { Add-Content $log "$($q.Url.Host)$pad [$($q.Headers['Cookie'])]" }
    if ($q.Url.Port -eq 8302) { $r.AddHeader('Set-Cookie', 'derde=1; Path=/; SameSite=None; Secure; Max-Age=9999'); $t = 'derde' }
    else { $zet = ''; if ($pad -eq '/zet') { $r.Headers.Add('Set-Cookie', 'eerste=1; Path=/; Max-Age=999999'); $r.Headers.Add('Set-Cookie', '_ga=GA1.2; Path=/; Max-Age=999999'); $r.Headers.Add('Set-Cookie', 'sessionid=geheim; Path=/; HttpOnly; Max-Age=999999'); $zet = 'localStorage.x="ja";' }
      $t = '<title>' + $q.Url.Host + '</title><h1>' + $q.Url.Host + '</h1><iframe src="http://127.0.0.1:8302/frame"></iframe><script>' + $zet + 'fetch("/ls-"+localStorage.x)</script>' }
    if ($pad -eq '/reset') { $r.Headers.Add('Set-Cookie', 'sessionid=geheim; Path=/; HttpOnly; Max-Age=999999'); $t = '<title>reset</title><script src="/vast.js"></script><script>fetch("/ls-"+localStorage.x+"-"+sessionStorage.y);localStorage.x="ja";sessionStorage.y="ja";onpagehide=()=>{localStorage.x="terug"}</script>' }
    $b = [Text.Encoding]::UTF8.GetBytes($t); $r.ContentType = 'text/html'; if ($pad -eq '/vast.js') { $b = [Text.Encoding]::UTF8.GetBytes('var a=1'); $r.ContentType = 'text/javascript'; $r.AddHeader('Cache-Control','max-age=99999') } else { $r.AddHeader('Cache-Control','no-store') }; $r.OutputStream.Write($b,0,$b.Length); $r.Close() } }
function Rijen($id) { $l = Id (Main) $id; if ($l) { $l.FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))) } }
function Toon($id) { foreach ($r in Rijen $id) { Say "   $($r.Current.Name)" } }
function Rij($id, $tekst) { $r = Rijen $id | ? { $_.Current.Name -like "$tekst*" } | select -First 1; if ($r) { $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1 } else { Say "FOUT rij $tekst ontbreekt" } }
function Staat { (Id (Main) 'StateText').Current.Name }
function Vink($id) { (Id (Main) $id).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep 1 }
function Ja { for ($i=0; $i -lt 20; $i++) { $w = El $A::RootElement $A::NameProperty 'Cookies wissen'; if ($w -and ($y = Id $w '6')) { Say "vraag: $((Id $w '65535').Current.Name)"; MuisOp $y; sleep 4; return }; sleep -m 300 }; Say 'FOUT geen vraag' }
function Log($wat) { Say "${wat}: $((Get-Content $log -ErrorAction SilentlyContinue) -join '  ')"; Remove-Item $log -ErrorAction SilentlyContinue }
[IO.File]::WriteAllText("$data\settings.json", '{"HomePage":"http://beschermd.test:8301/zet","SettingsVersion":12,"ProMode":true,"AutoUpdateEngine":false,"FirewallRules":[{"Site":"*","Target":"127.0.0.1","Allow":true}]}', $enc)
$p = Start-Process $exe -PassThru; sleep 25; Go 'http://gewoon.test:8301/zet'; sleep 5; Go 'http://gewoon.test:8301/'; sleep 5; Log 'begin'
Say '== lijst'; Click (Id (Main) 'CookieButton'); sleep 4; Say (Tabs); Toon 'Sites'; Say (Staat); Say 'details van de huidige site:'; Toon 'Items'; Shot 'ck-lijst'
Vink 'ValuesBox'; $r = Rijen 'Items' | select -First 1; Say "waarden: $(($r.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -join ' | ')"; Vink 'ValuesBox'
Say '== een cookie'; Rij 'Items' '_ga'; Click (Id (Main) 'RemoveOneButton'); sleep 3; Say (Staat); Toon 'Items'
Say '== beschermen'; Rij 'Sites' 'beschermd.test'; Click (Id (Main) 'ProtectButton'); sleep 1; Say "$(Staat) knop=$((Id (Main) 'ProtectButton').Current.Name)"; Toon 'Sites'
Click (Id (Main) 'RemoveButton'); sleep 1; $w = El $A::RootElement $A::NameProperty 'Cookies wissen'; Say "beschermde wissen vraagt: $((Id $w '65535').Current.Name)"; MuisOp (Id $w '7'); sleep 1
Say '== alles wissen'; Click (Id (Main) 'ClearButton'); sleep 1; Shot 'ck-menu'; $m = $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::MenuItem))) | ? { $_.Current.Name -match '\(\d+\)$' }; Say (($m | % { $_.Current.Name }) -join ' | '); $m[0].GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Ja; Say (Staat); Toon 'Sites'
Remove-Item $log -ErrorAction SilentlyContinue; Go 'http://gewoon.test:8301/'; sleep 5; Go 'http://beschermd.test:8301/'; sleep 5; Log 'na wissen'
Say '== reset'; Go 'http://beschermd.test:8301/zet'; sleep 5; Go 'http://gewoon.test:8301/reset'; sleep 5; Log 'eerste bezoek'; Go 'http://gewoon.test:8301/reset?2'; sleep 5; Log 'tweede bezoek (uit cache, ja-ja)'
Click (Id (Main) 'SiteResetButton'); sleep 7; Say (Status); Shot 'ck-reset'; Log 'na reset (geen cookie, undefined, vast.js opnieuw)'
Go 'http://beschermd.test:8301/'; sleep 5; Log 'andere site ongemoeid'; Click (Id (Main) 'SiteResetButton'); sleep 2; $w = El $A::RootElement $A::NameProperty 'Site resetten'; Say "beschermd vraagt: $((Id $w '65535').Current.Name)"; MuisOp (Id $w '7'); sleep 1; Go 'http://beschermd.test:8301/'; sleep 5; Log 'nee: blijft'
Say '== uitzondering voor derden'; Go 'http://gewoon.test:8301/'; sleep 4; Click (Id (Main) 'CookieButton'); sleep 3; Rij 'Sites' 'gewoon.test'; Click (Id (Main) 'ThirdButton'); sleep 18; Say (Staat); Toon 'Sites'; Remove-Item $log -ErrorAction SilentlyContinue
foreach ($u in 'gewoon','gewoon','beschermd') { Go "http://$u.test:8301/"; sleep 5 }; Log 'toegelaten op gewoon'
Click (Id (Main) 'CookieButton'); sleep 3; Toon 'Sites'; Rij 'Sites' 'gewoon.test'; Click (Id (Main) 'ThirdButton'); sleep 18; Say (Staat); Remove-Item $log -ErrorAction SilentlyContinue; Go 'http://gewoon.test:8301/'; sleep 5; Log 'weer geblokkeerd'
Say '== wissen bij het sluiten'; Go 'http://gewoon.test:8301/zet'; sleep 5; Click (Id (Main) 'CookieButton'); sleep 3; Vink 'ExitBox'; Say (Staat); Shot 'ck-sluiten'; $n = Get-Date
(Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); for ($i=0; $i -lt 40 -and -not $p.HasExited; $i++) { sleep -m 500 }; Say "gesloten: $($p.HasExited) na $([int]((Get-Date) - $n).TotalSeconds) s"; Weg; Remove-Item $log -ErrorAction SilentlyContinue
$s = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json; $s.HomePage = 'http://gewoon.test:8301/'; [IO.File]::WriteAllText("$data\settings.json", ($s | ConvertTo-Json -Depth 9), $enc)
$p = Start-Process $exe -PassThru; sleep 18; Go 'http://beschermd.test:8301/'; sleep 5; Log 'na herstart'
Say '== alleen het tabblad cookies open'; Click (Id (Main) 'CookieButton'); sleep 3; [System.Windows.Forms.SendKeys]::SendWait('^1'); sleep 2; [System.Windows.Forms.SendKeys]::SendWait('^w'); sleep 3; Say (Tabs); Click (Nm (Main) 'Vernieuwen'); sleep 6; Say (Staat); Toon 'Sites'
Rij 'Sites' 'beschermd.test'; Click (Id (Main) 'RemoveButton'); Ja; sleep 3; Say (Staat)
(Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); for ($i=0; $i -lt 40 -and -not $p.HasExited; $i++) { sleep -m 500 }; Say "gesloten: $($p.HasExited)"; Weg
Say '== echte sites en privacy'; Remove-Item $data -Recurse -Force; New-Item -ItemType Directory -Force $data | Out-Null; $p = Start-Process $exe -PassThru; sleep 25; Shot 'ck-start'
foreach ($u in 'https://www.hln.be/','https://www.bol.com/','https://github.com/') { Go $u; sleep 9 }; Pro $true; Click (Id (Main) 'CookieButton'); sleep 4; Say (Staat); Toon 'Sites'; Toon 'Items'; Shot 'ck-echt'
Click (Id (Main) 'PrivacyButton'); sleep 18; Say "privacy: $(Staat)"; Toon 'Sites'; Weg
Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='.NET Runtime'} -MaxEvents 3 -ErrorAction SilentlyContinue | % { Say "CRASH $($_.Message.Substring(0, [Math]::Min(1500, $_.Message.Length)))" }
exit 0

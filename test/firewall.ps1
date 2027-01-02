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
# De pagina Firewall heeft drie delen; kies vanzelf het deel waar dit in zit.
$delen = @{ HitsTab = 'Hits','AllowHereButton','AllowAllButton','EmptyButton'; RulesTab = 'Rules','TargetBox','SiteBox','KindBox','PortBox','TemporaryBox','DenyButton','AllowButton','ListButton','FavoritesButton','RulesExportButton','RulesImportButton','RemoveButton'; DenyTab = 'NormalButton','StrictButton','LockedButton' }
$gezien = @{}
function Id($root, $id) {
  $deel = if ($id -like 'Part*') { 'DenyTab' } else { $delen.Keys | ? { $delen[$_] -contains $id } | select -First 1 }
  if ($deel -and ($knop = El $root $A::AutomationIdProperty $deel)) { $kies = $knop.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern); if (-not $kies.Current.IsSelected) { $kies.Select(); sleep 1; if (-not $gezien[$deel]) { $gezien[$deel] = 1; Shot "vw-$deel" } } }
  El $root $A::AutomationIdProperty $id
}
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

# Firewall in drie standen, filteren en exporteren van verkeer, en losse vensters terugslepen.
$enc = New-Object Text.UTF8Encoding $false
function Paneel($id) { (Id (Main) $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 3 }
function Tekst($id) { $e = Id (Main) $id; if ($e) { $e.Current.Name } else { '(niet zichtbaar)' } }
function Teksten($id) { (Id (Main) $id).FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | % { $_.Current.Name } }
function Tabs { ((Id (Main) 'TabList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | % { $_.Current.Name }) -join ' | ' }
function Weg { Get-Process FreeW3,msedgewebview2 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 3 }
function Sluit { (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); for ($i=0; $i -lt 30 -and -not $p.HasExited; $i++) { sleep -m 500 }; Weg }
Weg; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null
Add-Content "$env:SystemRoot\System32\drivers\etc\hosts" "`r`n127.0.0.1 eerste.test derde.test"
$log = "$env:TEMP\vuur.txt"; Remove-Item $log -ErrorAction SilentlyContinue
$srv = Start-Job -ArgumentList $log { param($log)
  $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://+:8401/'); $l.Start()
  while ($true) { $c = $l.GetContext(); $q = $c.Request; $r = $c.Response; $pad = $q.Url.AbsolutePath
    if ($pad -ne '/favicon.ico') { Add-Content $log "$($q.Url.Host)$pad" }
    $r.AddHeader('Cache-Control','no-store'); $r.AddHeader('Access-Control-Allow-Origin','*'); $t = 'ok'
    if ($pad -eq '/') { $r.ContentType = 'text/html'; $t = '<title>' + $q.Url.Host + '</title><h1>' + $q.Url.Host + '</h1><script src="http://derde.test:8401/derde.js"></script><img src="http://derde.test:8401/derde.png"><iframe src="http://localhost:8401/kader"></iframe><script>fetch("/eigen");fetch("http://127.0.0.1:8401/thuis",{mode:"no-cors"});fetch("/spring",{mode:"no-cors"});try{new WebSocket("ws://127.0.0.1:8401/ws-thuis")}catch(e){}try{new WebSocket("ws://derde.test:8401/ws-derde")}catch(e){}chrome.webview&&chrome.webview.postMessage({firewall:""})</script>' }
    if ($pad -eq '/spring') { $r.StatusCode = 302; $r.AddHeader('Location','http://127.0.0.1:8401/thuis-via-omweg') }
    if ($pad -eq '/naar') { $r.StatusCode = 302; $r.AddHeader('Location','http://derde.test:8401/doel') }
    if ($pad -like '*.js') { $r.ContentType = 'text/javascript'; $t = '1' }
    $b = [Text.Encoding]::UTF8.GetBytes($t); try { $r.OutputStream.Write($b,0,$b.Length); $r.Close() } catch {} } }
function Rijen($id) { $l = Id (Main) $id; if ($l) { $l.FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))) } }
function Toon($id) { foreach ($r in Rijen $id) { Say "   $($r.Current.Name)" } }
function Rij($id, $tekst) { $r = Rijen $id | ? { $_.Current.Name -like $tekst } | select -First 1; if ($r) { $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1 } else { Say "FOUT rij $tekst ontbreekt" } }
function Schuif($n) { (Id (Main) 'FirewallSlider').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue($n); sleep 5; Say "stand: $((Id (Main) 'FirewallButton').Current.Name) | $(Status)" }
function Log($wat) { Say "${wat}: $((Get-Content $log -ErrorAction SilentlyContinue | sort -Unique) -join '  ')"; Remove-Item $log -ErrorAction SilentlyContinue }
function Knop($tekst) { $k = Nm (Main) $tekst; if ($k) { MuisOp $k; sleep 5 } else { Say "FOUT knop $tekst ontbreekt" } }
function Bewaar($naam) { $f = "C:\fw-uit\$naam"; for ($i=0; $i -lt 20; $i++) { $d = El $A::RootElement $A::ClassNameProperty '#32770'; if ($d) { break }; sleep -m 400 }; sleep 1; if (-not $d) { Say 'FOUT geen opslagvenster'; return }; Say "voorstel: $((El $d $A::AutomationIdProperty '1001').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value)"; [System.Windows.Forms.SendKeys]::SendWait($f + '{ENTER}'); sleep 2; Say "bewaard: $(Test-Path $f) $(Status)" }
New-Item -ItemType Directory -Force C:\fw-uit | Out-Null
[IO.File]::WriteAllText("$data\settings.json", '{"SettingsVersion":12,"AutoUpdateEngine":false,"IctBasics":false,"ProMode":true,"ToolShortcuts":["firewall","cookies"]}', $enc)
$p = Start-Process $exe -PassThru; sleep 25
Say '== normaal'; for ($i=0; $i -lt 40 -and (Status) -notlike 'Ready*'; $i++) { sleep 1 }; Go 'http://eerste.test:8401/'; sleep 7; Log 'server zag'; Say "$((Id (Main) 'FirewallButton').Current.Name)"; Shot 'vw-normaal'; Go 'http://127.0.0.1:8401/zelf'; sleep 4; Log 'zelf geopend'
Say '== streng'; Go 'http://eerste.test:8401/'; sleep 5; Remove-Item $log -ErrorAction SilentlyContinue; Schuif 1; Log 'http in streng'; Shot 'vw-streng'; Knop 'Open without HTTPS anyway'; sleep 3; Log 'na toch openen'; Say "$(Status) $((Id (Main) 'FirewallButton').Current.Name)"
Click (Id (Main) 'FirewallButton'); sleep 2; Toon 'Hits'; Say 'regels:'; Toon 'Rules'; Shot 'vw-pagina'; Rij 'Hits' 'eerste.test  derde.test*'; Click (Id (Main) 'AllowHereButton'); sleep 2; Say (Id (Main) 'StateText').Current.Name; Go 'http://eerste.test:8401/'; sleep 6; Log 'derde toegestaan'
Click (Id (Main) 'FirewallButton'); sleep 2; Rij 'Rules' 'Allow  derde.test*'; Click (Id (Main) 'RemoveButton'); sleep 1; (Id (Main) 'TargetBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('https://www.derde.test/x'); sleep 1; Click (Id (Main) 'DenyButton'); sleep 1; Say (Id (Main) 'StateText').Current.Name; Toon 'Rules'; Remove-Item $log -ErrorAction SilentlyContinue; Go 'http://eerste.test:8401/'; sleep 6; Log 'derde overal geweigerd'
Say '== slot'; Go 'https://example.com/'; sleep 5; Schuif 2; Say (Tabs); Shot 'vw-slot'; Knop 'Add to my list'; Say "$(Status) $(Tabs)"
Click (Id (Main) 'FirewallButton'); sleep 2; (Id (Main) 'TargetBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('eerste.test'); sleep 1; Click (Id (Main) 'ListButton'); sleep 1; Say (Id (Main) 'StateText').Current.Name; Toon 'Rules'; Remove-Item $log -ErrorAction SilentlyContinue; Go 'http://eerste.test:8401/naar'; sleep 6; Log 'doorverwijzing naar site buiten de lijst'; Say "$(Status) $(Tabs)"
Say '== echte sites in streng'; Schuif 1; foreach ($u in 'https://www.hln.be/','https://www.youtube.com/','https://nl.wikipedia.org/wiki/Gent','https://www.bol.com/') { Go $u; sleep 10; Say "$(Tabs) $((Id (Main) 'FirewallButton').Current.Name)"; Shot "vw-$(([Uri]$u).Host.Split('.')[1])" }
Schuif 0
Say '== eigen stand'; Click (Id (Main) 'FirewallButton'); sleep 2; Rij 'Rules' 'Deny  derde.test*'; Click (Id (Main) 'RemoveButton'); sleep 1
function Vakjes { ('Home','Insecure','List','Scripts','Frames','Data','Images','Styles','Fonts','Media','Other' | ? { (Id (Main) "Part$_").GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On' }) -join ' ' }
function Stand { "$((Id (Main) 'FirewallButton').Current.Name), schuif $((Id (Main) 'FirewallSlider').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).Current.Value), weigert: $(Vakjes)" }
foreach ($k in 'StrictButton','LockedButton','NormalButton') { Click (Id (Main) $k); sleep 2; Say (Stand) }
MuisOp (Id (Main) 'PartImages'); sleep 2; Say (Stand); Say (Id (Main) 'ModeText').Current.Name; Shot 'vw-eigen'; Remove-Item $log -ErrorAction SilentlyContinue; Go 'http://eerste.test:8401/'; sleep 6; Log 'zonder beelden van derden (wel derde.js, geen derde.png)'
Click (Id (Main) 'FirewallButton'); sleep 2; MuisOp (Id (Main) 'PartImages'); sleep 2; Say (Stand)
MuisOp (Id (Main) 'PartHome'); sleep 2; $d = DWin 'Open up home network'; if ($d) { Say "vraag: $($d.Current.Name)"; MuisOp (El $d $A::AutomationIdProperty '7'); sleep 2 } else { Say 'FOUT geen vraag bij thuisnetwerk' }; Say (Stand)
(Id (Main) 'TargetBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('derde.test'); (Id (Main) 'PortBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('99999'); sleep 1; Click (Id (Main) 'DenyButton'); sleep 1; Say (Id (Main) 'StateText').Current.Name
(Id (Main) 'PortBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('8401'); $c = Id (Main) 'KindBox'; $c.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); sleep 1; $c.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))[1].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); $c.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse(); sleep 1
(Id (Main) 'TemporaryBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep 1; Click (Id (Main) 'DenyButton'); sleep 2; Say (Id (Main) 'StateText').Current.Name; Toon 'Rules'; Shot 'vw-regel'
Click (Id (Main) 'RulesExportButton'); Bewaar 'regels.json'; Say (Id (Main) 'StateText').Current.Name; Say "tijdelijke regel in bestand: $((Get-Content C:\fw-uit\regels.json -Raw) -match 'derde')  in instellingen: $((Get-Content "$data\settings.json" -Raw) -match 'derde')"
Remove-Item $log -ErrorAction SilentlyContinue; Go 'http://eerste.test:8401/'; sleep 6; Log 'scripts van derden op 8401 dicht (wel derde.png, geen derde.js)'
Click (Id (Main) 'FirewallButton'); sleep 2; Rij 'Rules' 'Deny  derde.test*'; Click (Id (Main) 'RemoveButton'); sleep 1; Rij 'Rules' 'On my list  eerste.test*'; Click (Id (Main) 'RemoveButton'); sleep 1
Click (Id (Main) 'RulesImportButton'); sleep 3; [System.Windows.Forms.SendKeys]::SendWait('C:\fw-uit\regels.json{ENTER}'); sleep 3; Say (Id (Main) 'StateText').Current.Name; Toon 'Rules'
Say '== wat op de balk staat, blijft in Basic'; Pro $false; Say "cookies zichtbaar: $([bool](Id (Main) 'Snel_cookies')) firewall: $([bool](Id (Main) 'FirewallSlider'))"; Shot 'vw-basic'; Remove-Item $log -ErrorAction SilentlyContinue; Go 'http://eerste.test:8401/'; sleep 6; Log 'firewall werkt door in Basic'; Pro $true; Say "cookies zichtbaar: $([bool](Id (Main) 'Snel_cookies')) firewall: $([bool](Id (Main) 'FirewallSlider'))"
Say '== verkeer filteren'; Pro $true; Go 'http://eerste.test:8401/'; sleep 7; Go 'http://eerste.test:8401/bestaat-niet.js'; sleep 4; (Id (Main) 'TrafficTab').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1
function Regels { (Id (Main) 'TrafficList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | % { $_.Current.Name } }
function ZoekIn($waarde) { (Id (Main) 'TrafficSearch').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($waarde); sleep 1 }
function Soort($n) { $c = Id (Main) 'TrafficKind'; $c.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); sleep 1; $c.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))[$n].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); $c.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse(); sleep 1 }
Say "alles: $((Id (Main) 'TrafficCount').Current.Name)"; ZoekIn 'derde.test -png'; Say "filter: $((Id (Main) 'TrafficCount').Current.Name)"; Regels | select -First 4 | % { Say "   $_" }; ZoekIn ''; Soort 4; Say "firewall: $((Id (Main) 'TrafficCount').Current.Name)"; Regels | select -First 5 | % { Say "   $_" }; Shot 'vw-filter'
Soort 0; (Id (Main) 'TrafficHere').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep 1; Say "deze site: $((Id (Main) 'TrafficCount').Current.Name)"
foreach ($x in 'csv','json') { Click (Id (Main) 'ExportButton'); sleep 1; $m = $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::MenuItem))) | ? { $_.Current.Name -like "*to $x*" } | select -First 1; Say $m.Current.Name; MuisOp $m; Bewaar "traffic.$x" }
Get-Content C:\fw-uit\traffic.csv -Encoding UTF8 | select -First 4 | % { Say "   $_" }; Say "json: $((Get-Content C:\fw-uit\traffic.json -Raw -Encoding UTF8 | ConvertFrom-Json).Count) regels"
Go 'https://example.com/'; sleep 6; Say "volgt de site: $((Id (Main) 'TrafficCount').Current.Name)"; foreach ($x in @('HeadersTab','ExportHeadersButton','headers.txt'),@('DnsTab','ExportDnsButton','dns.txt')) { (Id (Main) $x[0]).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 5; (Id (Main) $x[1]).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Bewaar $x[2]; Get-Content "C:\fw-uit\$($x[2])" -Encoding UTF8 | select -First 6 | % { Say "   $_" } }
Pro $false
Say '== venster terug op de balk slepen'; [System.Windows.Forms.SendKeys]::SendWait('^t'); sleep 3; Go 'https://example.com/?los'; sleep 5; Say (Tabs)
function Tab($naam) { (Id (Main) 'TabList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | ? { $_.Current.Name -like $naam } | select -Last 1 }
foreach ($ronde in 1,2) { $r = (Tab 'Example*').Current.BoundingRectangle; Drag ($r.X+40) ($r.Y+$r.Height/2) ($r.X+60) ($r.Y+330); sleep 4; $f = Win 'Example* — FreeW3'; Say "los: $([bool]$f) knop=$([bool](Id (Main) 'DockAllButton')) $(Tabs)"
  if ($ronde -eq 1) { $w = $f.Current.BoundingRectangle; $l = (Id (Main) 'TabList').Current.BoundingRectangle; Shot 'vw-los'; Drag ($w.X+250) ($w.Y+14) ($l.X+20) ($l.Y+14); sleep 3; Say "teruggesleept: los=$([bool](Win 'Example* — FreeW3')) $(Tabs) $(Address)"; Shot 'vw-terug' }
  else { Click (Id (Main) 'DockAllButton'); sleep 3; Say "alles terug: los=$([bool](Win 'Example* — FreeW3')) $(Tabs) knop=$([bool](Id (Main) 'DockAllButton'))" } }
Weg; Say ((Get-Content "$data\settings.json" -Raw) -replace '\s+',' ' -replace '^.*"Firewall"','"Firewall"' -replace '"AutoUpdate.*$','')
Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='.NET Runtime'} -MaxEvents 3 -ErrorAction SilentlyContinue | % { Say "CRASH $($_.Message.Substring(0, [Math]::Min(1500, $_.Message.Length)))" }
exit 0

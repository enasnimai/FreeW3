# Instellingen, overnemen uit Edge, extensies, tabbladen, Claude en Expert uitzetten vanuit het venster.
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
$log = "$env:TEMP\echo2.log"; $srv = "$env:TEMP\echo2.ps1"; Remove-Item $log -ErrorAction SilentlyContinue
@'
param($log)
$l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8124/'); $l.Start()
while ($true) { $c = $l.GetContext(); [IO.File]::AppendAllText($log, "$($c.Request.HttpMethod) $($c.Request.RawUrl) lang=$($c.Request.Headers['Accept-Language'])`n")

 $h = if ($c.Request.RawUrl -eq '/opener') { '<title>opener</title><body style="height:90vh" onclick="window.open(''/kind'')">klik' } elseif ($c.Request.RawUrl -eq '/kind') { '<title>kind</title><body style="height:90vh" onclick="window.close()">kind<script>fetch("/heeft-opener-"+!!window.opener)</script>' } elseif ($c.Request.RawUrl -like '/page*') { '<h1>proef</h1><script>fetch("/koekje-"+(document.cookie||"geen"));document.cookie="spoor=1;max-age=99999";for(let i=0;i<6;i++)fetch("/stap"+i)</script>' } else { 'ok' }
 $o = [Text.Encoding]::UTF8.GetBytes($h); $c.Response.ContentType='text/html'; $c.Response.OutputStream.Write($o,0,$o.Length); $c.Response.Close() }
'@ | Set-Content $srv -Encoding UTF8
$s = Start-Process powershell "-NoProfile -ExecutionPolicy Bypass -File $srv -log $log" -PassThru -WindowStyle Hidden
Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; Get-Process msedge -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 2
# Nagemaakt Edge-profiel op deze wegwerpmachine
$edge = "$env:LOCALAPPDATA\Microsoft\Edge\User Data"; New-Item -ItemType Directory -Force "$edge\Proef" | Out-Null; New-Item -ItemType Directory -Force C:\Dl | Out-Null
$enc = New-Object Text.UTF8Encoding $false
[IO.File]::WriteAllText("$edge\Local State", '{"profile":{"last_used":"Proef"}}', $enc)
[IO.File]::WriteAllText("$edge\Proef\Preferences", '{"download":{"default_directory":"C:\\Dl"},"intl":{"selected_languages":"nl-BE,nl"},"credentials_enable_service":true}', $enc)
[IO.File]::WriteAllText("$edge\Proef\Bookmarks", '{"roots":{"bookmark_bar":{"type":"folder","children":[{"type":"url","name":"HLN","url":"https://www.hln.be/"}]}}}', $enc)
$chrome = "$env:LOCALAPPDATA\Google\Chrome\User Data"; New-Item -ItemType Directory -Force "$chrome\Default" | Out-Null
[IO.File]::WriteAllText("$chrome\Local State", '{"profile":{"last_used":"Default"}}', $enc); [IO.File]::WriteAllText("$chrome\Default\Preferences", '{"intl":{"selected_languages":"fr-BE,fr"}}', $enc)
[IO.File]::WriteAllText("$chrome\Default\AccountBookmarks", '{"roots":{"bookmark_bar":{"type":"folder","children":[{"type":"url","name":"Chrome-link","url":"https://www.vrt.be/"}]}}}', $enc)
# Extensie die op elke pagina meldt dat ze draait
$x = "$data\Extensions\ext-proef"; New-Item -ItemType Directory -Force $x | Out-Null
[IO.File]::WriteAllText("$x\manifest.json", '{"manifest_version":3,"name":"Proef","version":"1","content_scripts":[{"matches":["http://localhost/*"],"js":["c.js"]}],"options_page":"o.html"}', $enc)
[IO.File]::WriteAllText("$x\c.js", 'fetch("http://localhost:8124/extensie-draait")', $enc); [IO.File]::WriteAllText("$x\o.html", '<h1>opties</h1>', $enc)
foreach ($priv in 'true','false','wis') { $ep = if ($priv -eq 'wis') { 'true' } else { 'false' }; $pv = if ($priv -eq 'false') { 'false' } else { 'true' }
  [IO.File]::WriteAllText("$data\settings.json", ('{"HomePage":"http://localhost:8124/page?privacy=' + $priv + '","ExtensionsInPrivate":' + $ep + ',"PrivacyEnabled":' + $pv + ',"AutoUpdateEngine":false,"SettingsVersion":10,"Extensions":[{"Id":"x","Name":"Proef","Folder":"ext-proef","Page":"o.html","Enabled":true}]}'), $enc)
  $p = Start-Process $exe -PassThru; sleep 30; Say "privacy=$priv status=$(Status)"
  if ($priv -eq 'wis') { (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); for ($i=0; $i -lt 30 -and -not $p.HasExited; $i++) { sleep -m 500 }; Say "gesloten na wissen: $($p.HasExited)"; $p = Start-Process $exe -PassThru; sleep 20 }
  $p.Kill(); sleep 3
}
Get-Content $log | % { Say "SERVER $_" }; Remove-Item $log -ErrorAction SilentlyContinue
[IO.File]::WriteAllText("$data\settings.json", '{"HomePage":"http://localhost:8124/page","AutoUpdateEngine":false,"SettingsVersion":10,"PrivacyEnabled":true}', $enc)
$p = Start-Process $exe -PassThru; sleep 25
Say '== instellingen'; (Nm (Main) 'Instellingen').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); $w = DWin 'Instellingen'; sleep 1; Shot 'instellingen'
Click (Id $w 'ImportChromeButton'); sleep 1; Say "chrome: $((Id $w 'MessageText').Current.Name) taal=$(Val $w 'LanguageBox')"; Click (Id $w 'ImportButton'); sleep 1; Say "import: $((Id $w 'MessageText').Current.Name) taal=$(Val $w 'LanguageBox') map=$(Val $w 'DownloadBox')"; Val $w 'ZoomBox' '9999'; Click (Nm $w 'Opslaan'); sleep 1; Say "fout: $((Id $w 'MessageText').Current.Name)"; Val $w 'ZoomBox' '125'; Click (Nm $w 'Opslaan'); sleep 15; Say "na opslaan: $(Status)"; Get-Content $log | select -Last 1 | % { Say "SERVER $_" }
Say '== extensie uit de winkel'; Go 'https://microsoftedge.microsoft.com/addons/detail/dark-reader/ifoakfbpdcdoeenechcleahebpibofpc'; sleep 15; $b = Id (Main) 'InstallThisButton'; Say "knop zichtbaar: $([bool]$b)"; Shot 'winkel'
if ($b) { Click $b; foreach ($t1 in 'Extensie installeren','Extensies in de privémodus') { $d = DWin $t1 60; if ($d) { Say (($d.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -join ' / '); $y = Nm $d 'Yes'; MuisOp $y; sleep 2 } }; sleep 15; Say "resultaat: $(Status)" }
Go 'https://example.com/'; sleep 8; Shot 'darkreader'
(Nm (Main) 'Extensies').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); $w = DWin 'Extensies'; sleep 1; Shot 'extensies'; $o = Nm $w 'Openen'; if ($o) { Click $o; sleep 5; Say "geopend: $(Address)"; Shot 'extpagina' } else { [System.Windows.Forms.SendKeys]::SendWait('{ESC}') }
function Tabs { ((Id (Main) 'TabList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | % { "$($_.Current.Name)$(if ($_.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) {'*'})" }) -join ' | ' }
function Kies($n) { (Id (Main) 'TabList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))[$n].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 2 }
function Keys($k) { (Id (Main) 'AddressBox').SetFocus(); [System.Windows.Forms.SendKeys]::SendWait($k); sleep 4 }
function MuisPagina { $r = (Id (Main) 'BrowserHost'); $m = (Main).Current.BoundingRectangle; Muis ($m.X + 300) ($m.Y + 500) }
Say '== tabs'; Say "begin: $(Tabs)"; Keys '^t'; Go 'http://localhost:8124/een'; sleep 4; Click (Nm (Main) 'Nieuw tabblad'); sleep 4; Go 'https://example.com/'; sleep 6; Say "drie erbij: $(Tabs) adres=$(Address)"; Shot 'tabs'
Keys '^{TAB}'; Say "ctrl+tab: $(Tabs) adres=$(Address)"; Kies 0; Say "eerste: $(Address)"; Keys '^2'; Say "ctrl+2: $(Address)"; Keys '^w'; Say "ctrl+w: $(Tabs) adres=$(Address)"
Say '== popup'; Go 'http://localhost:8124/opener'; sleep 4; Remove-Item $log; MuisPagina; sleep 5; Say "popup: $(Tabs) adres=$(Address)"; Get-Content $log | % { Say "SERVER $_" }; Shot 'popup'
Say '== popup sluit zichzelf'; MuisPagina; sleep 3; Say "na window.close: $(Tabs) adres=$(Address)"
Say '== herstart houdt tabs'; $voor = Tabs; Click (Id (Main) 'PrivacyButton'); sleep 15; Say "voor: $voor"; Say "na: $(Tabs) adres=$(Address) $(Status)"; Kies 0; sleep 4; Say "eerste laadt alsnog: $(Tabs) adres=$(Address)"; Click (Id (Main) 'PrivacyButton'); sleep 15
Say '== privacy uit sluit alles'; $voor = Tabs; Click (Id (Main) 'PrivacyButton'); sleep 14; Keys '^t'; Go 'http://localhost:8124/geheim'; sleep 4; Say "in privacy: $(Tabs)"; Click (Id (Main) 'PrivacyButton'); sleep 14; Say "voor: $voor"; Say "na: $(Tabs) geheim nog open: $((Tabs) -like '*geheim*') $(Address)"
Say '== expert met tabs'; Go 'http://localhost:8124/opener'; sleep 4; Click (Id (Main) 'StrictModeButton'); sleep 1; Click (Id (Main) 'StepButton'); sleep 1; Remove-Item $log -ErrorAction SilentlyContinue; MuisPagina; $d = Dlg 'Verzoek beoordelen'; sleep 1; Say "popup vraagt toestemming: $(Val $d 'UrlBox') al verstuurd: $(Test-Path $log)"; Keys '^t'; Say "nieuw tabblad terwijl verzoek wacht: $(Tabs) wachtknop=$([bool](Id (Main) 'ConsentButton'))"; Shot 'wachtend'
Click (Id (Main) 'StrictModeButton'); sleep 4; Say "expert uit via werkbalk: venster weg=$(-not (Dlg 'Verzoek beoordelen' 2)) wachtknop=$([bool](Id (Main) 'ConsentButton'))"; Get-Content $log | % { Say "SERVER $_" }
Say '== tabblad sluiten met wachtend verzoek'; Click (Id (Main) 'StrictModeButton'); sleep 1; Click (Id (Main) 'StepButton'); sleep 1; Remove-Item $log -ErrorAction SilentlyContinue
1..4 | % { Keys '^t'; $d = Dlg 'Verzoek beoordelen'; Go "http://localhost:8124/weg$_"; sleep 2; $d = Dlg 'Verzoek beoordelen'; $w8 = [bool]$d; Keys '^w'; sleep 2; Say "poging ${_}: wachtte=$w8 /weg op de server=$([bool](sls -Path $log -Pattern '/weg' -ErrorAction SilentlyContinue)) $(Tabs)" }
Go 'http://localhost:8124/weg-privacy'; $d = Dlg 'Verzoek beoordelen'; Click (Id (Main) 'PrivacyButton'); sleep 12; Say "herstart met wachtend verzoek: /weg op de server=$([bool](sls -Path $log -Pattern '/weg-privacy' -ErrorAction SilentlyContinue))"
if (Test-Path $log) { Get-Content $log | % { Say "SERVER $_" } }; Click (Id (Main) 'StrictModeButton'); sleep 2; Click (Id (Main) 'PrivacyButton'); sleep 12; Go 'http://localhost:8124/opener'; sleep 3; Click (Id (Main) 'StrictModeButton'); sleep 1; Click (Id (Main) 'StepButton'); sleep 1
Say '== claude'; $it = (Id (Main) 'TrafficList').FindFirst($T::Children, [System.Windows.Automation.Condition]::TrueCondition); $it.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep -m 500
Click (Nm (Main) 'Vraag Claude'); sleep 25; Say "claude: $(Tabs) adres=$(Address) $(Status) vensters=$([bool](Dlg 'Verzoek beoordelen' 1))"; Say "klembord: $((Get-Clipboard -Raw) -replace '\s+',' ')"; Shot 'claude'
Keys '^t'; Say '== expert uitzetten'; Remove-Item $log -ErrorAction SilentlyContinue; Go 'http://localhost:8124/page?strikt'; $d = Dlg 'Verzoek beoordelen'; sleep 1; Shot 'striktvenster'; Click (Nm $d 'Toestaan'); sleep 3; $d = Dlg 'Verzoek beoordelen'; Say "tweede venster: $([bool]$d)"
$voor = Tabs; Click (Nm $d 'Vraag Claude'); sleep 8; Say "claude vanuit venster: $voor -> $(Tabs) | $((Get-Clipboard -Raw).Substring(600) -replace '\s+',' ')"; Click (Id (Main) 'ConsentButton'); sleep 1; $d = Dlg 'Verzoek beoordelen'
Click (Nm $d 'Verder zonder stappen'); sleep 5; Say "vensters over: $([bool](Dlg 'Verzoek beoordelen' 2)) knop: $((Id (Main) 'StrictModeButton').Current.Name) $((Id (Main) 'StepButton').Current.Name) status: $(Status)"; Get-Content $log | % { Say "SERVER $_" }
$p.Kill(); sleep 3; [IO.File]::WriteAllText("$data\settings.json", '{"HomePage":"https://duckduckgo.com/","AutoUpdateEngine":false,"SettingsVersion":10,"PrivacyEnabled":true}', $enc)
$p = Start-Process $exe -PassThru; sleep 25; Say "== startpagina: [$(Address)] $(Status) knop=$((Id (Main) 'SearchButton').Current.Name)"; Shot 'startpagina'
$m = (Main).Current.BoundingRectangle; Muis ($m.X + 370) ($m.Y + 430); [System.Windows.Forms.SendKeys]::SendWait('privacy browser{ENTER}'); sleep 2; Shot 'kiezen'; [System.Windows.Forms.SendKeys]::SendWait('{TAB}{TAB}'); sleep 1; [System.Windows.Forms.SendKeys]::SendWait('{ENTER}'); sleep 8; Say "na kiezen: $(Address) knop=$((Id (Main) 'SearchButton').Current.Name)"; Shot 'gezocht'
Go 'weer gent'; sleep 6; Say "adresbalk: $(Address)"; Click (Id (Main) 'HomeButton'); sleep 4; Muis ($m.X + 370) ($m.Y + 430); [System.Windows.Forms.SendKeys]::SendWait('privacy br'); sleep 3; Shot 'suggesties'
Say ((Get-Content "$data\settings.json" -Raw) -replace '\s+', ' ')
Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='.NET Runtime'} -MaxEvents 3 -ErrorAction SilentlyContinue | % { Say "CRASH $($_.Message.Substring(0, [Math]::Min(1200, $_.Message.Length)))" }
$p.Kill(); $s.Kill(); exit 0

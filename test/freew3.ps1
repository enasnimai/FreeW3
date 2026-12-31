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

# FreeW3: overstap van Transparent Browser, Basic en Pro, het paneel, ICT-basics, Over, uiterlijk en cookies van derden.
$enc = New-Object Text.UTF8Encoding $false
function Paneel($id) { (Id (Main) $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 3 }
function Tekst($id) { $e = Id (Main) $id; if ($e) { $e.Current.Name } else { '(niet zichtbaar)' } }
function Teksten($id) { (Id (Main) $id).FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | % { $_.Current.Name } }
function Tabs { ((Id (Main) 'TabList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | % { $_.Current.Name }) -join ' | ' }
function Weg { Get-Process FreeW3,msedgewebview2 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 3 }
function Sluit { (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); for ($i=0; $i -lt 30 -and -not $p.HasExited; $i++) { sleep -m 500 }; Weg }
Weg; $oud = "$env:LOCALAPPDATA\TransparentBrowser"; Remove-Item $data,$oud -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $oud | Out-Null
Say '== overstap van Transparent Browser'; [IO.File]::WriteAllText("$oud\settings.json", '{"AutoUpdateEngine":false,"SettingsVersion":10,"SearchEngine":"duckduckgo","Start":{"Background":"foto","Title":"Transparent Browser","Motto":"Bekijk. Controleer. Beslis."}}', $enc)
$p = Start-Process $exe -PassThru; sleep 25; Say "titel: $((Main).Current.Name) zoekmachine: $((Id (Main) 'SearchButton').Current.Name) nieuwe map: $(Test-Path $data)"; Shot 'fw-start'
Say "in basic: tools=$([bool](Id (Main) 'ToolsButton')) toolbox: $(Click (Id (Main) 'ToolsButton'); sleep 1; ($A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) | ? { $_.Current.AutomationId -like 'Tool_*' } | % { $_.Current.Name }) -join ', '; Click (Id (Main) 'ToolsButton')) paneel=$([bool](Id (Main) 'TrafficTab')) $((Id (Main) 'StrictModeButton').Current.Name)"
Say '== ict-basics'; Go 'https://example.com/'; sleep 6; Say (Tekst 'BasicsText'); Shot 'fw-basic'; Go 'https://www.wikipedia.org/'; sleep 7; Say (Tekst 'BasicsText'); foreach ($i in 1..6) { Click (Id (Main) 'BasicsNextButton'); sleep 1; Say (Tekst 'BasicsText') }
Go 'http://neverssl.com/'; sleep 7; Say (Tekst 'BasicsText'); Click (Nm (Main) 'More explanation'); sleep 4; Say "meer uitleg: $(Tabs) adres=[$(Address)]"; Shot 'fw-uitleg'
Click (Id (Main) 'LogoButton'); sleep 4; Say "over: $(Tabs)"; Shot 'fw-over'
Say '== pro'; Go 'https://www.mozilla.org/'; sleep 8; Click (Id (Main) 'StrictModeButton'); sleep 4; Say "$((Id (Main) 'StrictModeButton').Current.Name) tools=$([bool](Id (Main) 'ToolsButton')) lijst=$([bool](Id (Main) 'TrafficList'))"; Click (Nm (Main) 'Refresh'); sleep 8; Shot 'fw-pro'
Paneel 'HeadersTab'; Teksten 'HeadersPane' | select -First 30 | % { Say "   $_" }; Say "headers: $(((Val (Main) 'HeaderText') -split "`r?`n" | select -First 4) -join ' / ')"; Shot 'fw-headers'
Go 'https://github.com/'; sleep 9; Say "github: $(((Val (Main) 'HeaderText') -split "`r?`n" | sls '^\d|strict|policy|frame|nosniff|cookie|server') -join ' / ')"; Say ((Main).FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | % { $_.Current.Name } | ? { $_ -match 'HSTS|TLS|Content-Sec|Embedding|File types|OK|attention' }); Shot 'fw-github'; Go 'https://www.mozilla.org/'; sleep 7; Paneel 'DnsTab'; sleep 4; Say "dns: $(Tekst 'DnsTitle')"; (Val (Main) 'DnsText') -split "`n" | ? { $_ } | select -First 14 | % { Say "   $_" }; Shot 'fw-dns'
Go 'https://example.com/'; sleep 8; Say "dns volgt: $(Tekst 'DnsTitle')"; Paneel 'AiTab'; Say "claude: knop=$([bool](Id (Main) 'OpenAiButton'))"; Shot 'fw-claude0'
foreach ($k in 'Summarize page','Explain source','How secure?') { Click (Nm (Main) $k); sleep 14; Say "${k}: $(Status) | $((Get-Clipboard -Raw) -replace '\s+',' ')"; if ($k -like 'Summarize*') { Shot 'fw-claude' } }
Say "tabs blijven: $(Tabs)"; Click (Id (Main) 'FloatButton'); sleep 4; Say "los: $([bool](Win 'Pro Mode*'))"; Shot 'fw-los'; Click (Id (Win 'Pro Mode*') 'FloatButton'); sleep 3; Say "vast: $([bool](Id (Main) 'AiTab')) $(Status)"
function Links($id) { $x = Id (Main) $id; if ($x) { [int]$x.Current.BoundingRectangle.X } else { 0 } }; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); sleep 2; $b0 = Links 'TrafficSplitter'; Click (Id (Main) 'HidePanelButton'); sleep 3; $b1 = Links 'ShowPanelButton'; Shot 'fw-verborgen'; $weg = -not (Id (Main) 'FloatButton'); $stand = (Id (Main) 'StrictModeButton').Current.Name; Click (Id (Main) 'ShowPanelButton'); sleep 3; $global:verbergen = $goed = $b0 -gt 0 -and $b1 -gt $b0 + 100 -and $weg -and $stand -eq 'Pro: ON' -and (Links 'TrafficSplitter') -eq $b0 -and -not (Id (Main) 'ShowPanelButton'); Say "$(if ($goed) { 'OK' } else { 'FOUT' }) verbergen: $b0 > $b1 paneel weg=$weg $stand terug=$(Links 'TrafficSplitter')"; Shot 'fw-terug'; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Normal'); sleep 2
Say '== herstart van de motor met paneel'; Click (Id (Main) 'PrivacyButton'); sleep 18; Say "$(Status) $(Tabs)"; Shot 'fw-na'; Click (Id (Main) 'PrivacyButton'); sleep 18
Sluit; $p = Start-Process $exe -PassThru; sleep 20; Say "na herstart: $((Id (Main) 'StrictModeButton').Current.Name) paneel=$([bool](Id (Main) 'AiPane')) knop=$([bool](Id (Main) 'OpenAiButton'))"
Say '== instellingen'; Paneel 'TrafficTab'; (Nm (Main) 'Settings').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); $w = DWin 'Settings'; (Id $w 'CatAll').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Shot 'fw-instellingen'
$c = Id $w 'ThemeBox'; $c.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); sleep 1; $c.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))[2].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); $c.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse(); Click (Nm $w 'Save'); sleep 4; Go 'https://example.com/'; sleep 5; Shot 'fw-licht'
Click (Nm (Main) 'Hide IT basics'); sleep 1; Say "verborgen: $(-not (Id (Main) 'BasicsText')) $(Status)"; Say ((Get-Content "$oud\settings.json" -Raw) -replace '\s+', ' '); Weg

Say '== cookies van derden'; $log = "$env:TEMP\cookies.txt"
$srv = Start-Job -ArgumentList $log { param($log)
  $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8201/'); $l.Prefixes.Add('http://127.0.0.1:8202/'); $l.Start()
  while ($true) { $c = $l.GetContext(); $q = $c.Request; $r = $c.Response
    if ($q.Url.AbsolutePath -ne '/favicon.ico') { Add-Content $log "$($q.Url.Port)$($q.Url.AbsolutePath) [$($q.Headers['Cookie'])]" }
    if ($q.Url.Port -eq 8202) { $r.AddHeader('Set-Cookie', 'derde=1; Path=/; SameSite=None; Secure; Max-Age=9999'); $r.AddHeader('Access-Control-Allow-Origin', 'http://localhost:8201'); $r.AddHeader('Access-Control-Allow-Credentials', 'true'); $t = '<p>derde</p>' }
    else { $r.AddHeader('Set-Cookie', 'eerste=1; Path=/; Max-Age=9999'); $t = '<h1>eerste</h1><iframe src="http://127.0.0.1:8202/frame"></iframe><script>fetch("/donker-"+matchMedia("(prefers-color-scheme:dark)").matches);setTimeout(()=>fetch("http://127.0.0.1:8202/api",{credentials:"include"}),1500)</script>' }
    $b = [Text.Encoding]::UTF8.GetBytes($t); $r.ContentType = 'text/html'; $r.AddHeader('Cache-Control','no-store'); $r.OutputStream.Write($b,0,$b.Length); $r.Close() } }
Remove-Item $data,$oud -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null
foreach ($blok in 'true','true','false','false','true') { Remove-Item $log -ErrorAction SilentlyContinue
  [IO.File]::WriteAllText("$data\settings.json", '{"HomePage":"http://localhost:8201/","SettingsVersion":11,"AutoUpdateEngine":false,"AdBlockEnabled":false,"FilterLists":[],"BlockThirdPartyCookies":' + $blok + '}', $enc)
  $p = Start-Process $exe -PassThru; sleep 14; Sluit; Say "blokkeren=${blok}: $((Get-Content $log) -join '  ')" }
Say '== kleur van websites na omschakelen'; [IO.File]::WriteAllText("$data\settings.json", '{"HomePage":"http://localhost:8201/kleur","SettingsVersion":11,"AutoUpdateEngine":false,"AdBlockEnabled":false,"FilterLists":[],"ProMode":true,"PanelTab":"claude"}', $enc)
Remove-Item $log -ErrorAction SilentlyContinue; $p = Start-Process $exe -PassThru; sleep 14; Click (Id (Main) 'OpenAiButton'); sleep 8; foreach ($i in 1..6) { Click (Id (Main) 'PrivacyButton'); sleep 13 }; Shot 'fw-kleur'; Weg; Say (((Get-Content $log) -like '*donker*') -join '  ')
Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='.NET Runtime'} -MaxEvents 3 -ErrorAction SilentlyContinue | % { Say "CRASH $($_.Message.Substring(0, [Math]::Min(1500, $_.Message.Length)))" }
if ($global:verbergen -eq $false) { exit 1 }; exit 0

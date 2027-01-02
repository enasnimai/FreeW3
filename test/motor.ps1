# De poortwachter: met wie praat de motor, en gaat er niets omheen?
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
function Kader($titel, $n = 40) { $c = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $titel)), (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window))); for ($i=0; $i -lt $n; $i++) { $alle = @($A::RootElement.FindAll($T::Descendants, $c)); $d = $alle | ? { $kind = $_.FindFirst($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::AutomationIdProperty, '65535'))); $kind -and -not $_.FindFirst($T::Descendants, $c) } | select -First 1; if ($d) { return $d }; sleep -m 500 }; $alle | select -First 1 }
function Vraag($titel, $knop) { $d = Kader $titel; if (-not $d) { Say "FOUT geen venster $titel"; Shot 'none'; return }; sleep 1; MuisOp (El $d $A::AutomationIdProperty $knop); sleep 1 }
Say '== poortwachter'
function Rijen { (Id (Main) 'ContactList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))) | % { ($_.FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -join ' ; ' } }
$global:Buiten = @{}; $global:Binnen = 0
function Kijk($sec) { $eind = (Get-Date).AddSeconds($sec); while ((Get-Date) -lt $eind) {
  $kind = @(Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | ? { $_.CommandLine -like '*FreeW3*' } | % { $_.ProcessId })
  Get-NetTCPConnection -ErrorAction SilentlyContinue | ? { $kind -contains $_.OwningProcess -and $_.RemotePort -ne 0 } | % { if ($_.RemoteAddress -in '127.0.0.1', '::1') { $global:Binnen++ } else { $global:Buiten["$($_.RemoteAddress):$($_.RemotePort)"] = $_.State } }; sleep -m 400 } }
Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null
[IO.File]::WriteAllText("$data\settings.json", '{"SettingsVersion":13,"ProMode":true,"IctBasics":false,"AutoUpdateEngine":false}', (New-Object Text.UTF8Encoding $false))
# Een vorige test installeerde stil, en dat kiest 'geen AI'. Hier is de knop om te vragen net nodig.
Say "ai van de installatie: [$((Get-ItemProperty 'HKLM:\Software\FreeW3\Setup' -ErrorAction SilentlyContinue).Ai)]"; Remove-ItemProperty 'HKLM:\Software\FreeW3\Setup' -Name Ai -ErrorAction SilentlyContinue
$p = Start-Process $exe -PassThru; Kijk 60
Say "opties: $((Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | ? { $_.CommandLine -like '*FreeW3*' -and $_.CommandLine -notlike '*--type=*' } | select -First 1).CommandLine -replace '^.*?(--proxy-server\S+).*$', '$1')"
foreach ($u in 'https://www.wikipedia.org/','https://www.youtube.com/','https://www.vrt.be/','https://www.bing.com/') { Go $u; Kijk 14; Say "open: $(Status)"; }
Shot 'po-verkeer'; Go 'https://bestaat-echt-niet-freew3.be/'; Kijk 6; Say "onbekend: $(Status)"
Go 'https://localtest.me/'; Kijk 6; Say "naar huis, zelf geopend: $(Status)"
$srv = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8597/'); $l.Start(); while ($true) { $c = $l.GetContext(); $c.Response.ContentType = 'text/html'; $c.Response.AddHeader('Access-Control-Allow-Origin', '*'); $b = [Text.Encoding]::UTF8.GetBytes('<!doctype html><title>bezig</title><script>if(location.port=="8597")fetch("http://lvh.me:8597/geheim").then(()=>document.title="thuis=gelekt").catch(()=>document.title="thuis=dicht")</script>'); try { $c.Response.OutputStream.Write($b, 0, $b.Length); $c.Response.Close() } catch {} } }; sleep 3
Go 'http://localhost:8597/'; Kijk 8; Say "localhost: $((Id (Main) 'TabList').FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | % { $_.Current.Name } | ? { $_ -like 'thuis*' })"
Say '== rechtsklik en filters bij het verkeer'; (Id (Main) 'TrafficTab').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1
function Zet2($id, $v) { (Id (Main) $id).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($v); sleep 2 }
function Keus($id, $n) { $c = Id (Main) $id; $c.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); sleep 1; $c.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))[$n].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); $c.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse(); sleep 1 }
function Lijn { (Id (Main) 'TrafficList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) }
function Keuzes { $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::MenuItem))) | ? { $_.Current.AutomationId -like 'Traffic*' } }
function Rechts { $r = (Lijn)[0].Current.BoundingRectangle; [void][M]::SetCursorPos([int]($r.X + 60), [int]($r.Y + 8)); sleep -m 300; [M]::mouse_event(8,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(16,0,0,0,[UIntPtr]::Zero); sleep 2 }
function Kies($id) { $k = Keuzes | ? { $_.Current.AutomationId -eq $id } | select -First 1; if ($k) { MuisOp $k; sleep 2 } else { Say "FOUT geen keuze $id" } }
Keus 'TrafficKind' 8; Say "alleen motor: $((Id (Main) 'TrafficCount').Current.Name) $(@(Lijn | ? { $_.Current.Name -notlike '*ENGINE*' }).Count) andere"; Zet2 'TrafficSearch' 'host:edge.microsoft.com'
Rechts; Say "menu motor: $((Keuzes | % { $_.Current.Name }) -join ' | ')"; Shot 'vk-motor'; Kies 'TrafficEngine'; Say "na blokkeren: $(Status) | $((Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).EngineBlocked -join ',')"
Rechts; Say "menu geblokkeerd: $((Keuzes | % { $_.Current.Name }) -join ' | ')"; Kies 'TrafficEngine'; Say "na toelaten: [$((Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).EngineBlocked -join ',')]"
Click (Id (Main) 'ClearFiltersButton'); sleep 1; Say "gewist: $((Id (Main) 'TrafficCount').Current.Name) knop weg: $(-not (Id (Main) 'ClearFiltersButton'))"
Keus 'TrafficKind' 9; if (@(Lijn).Count) { Rechts; Say "menu FreeW3: $((Keuzes | % { $_.Current.Name }) -join ' | ')"; Shot 'vk-eigen'; [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); sleep 1 } else { Say 'menu FreeW3: geen regels | Copy line' }; Keus 'TrafficKind' 0
Keus 'TrafficKind' 0; sleep 1; Shot 'vk-alles'; Keus 'TrafficKind' 2; $dicht = @(Lijn); Say "geblokkeerd: $($dicht.Count) lijnen, zonder etiket: $(@($dicht | ? { $_.Current.Name -notlike '*(blocked)' -and $_.Current.Name -notlike '*ERROR*' }).Count), motor: $(@($dicht | ? { $_.Current.Name -like '*ENGINE*' }).Count)"; Shot 'vk-dicht'; Keus 'TrafficKind' 0; Keus 'TrafficType' 2; $th = (Id (Main) 'TrafficThird').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern); $th.Toggle(); sleep 1; Say "scripts van derden: $((Id (Main) 'TrafficCount').Current.Name)"; Rechts; Say "menu pagina: $((Keuzes | % { $_.Current.Name }) -join ' | ')"; Shot 'vk-pagina'; Kies 'TrafficHide'; Say "verborgen: $((Id (Main) 'TrafficSearch').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value) $((Id (Main) 'TrafficCount').Current.Name)"; Click (Id (Main) 'ClearFiltersButton'); sleep 1
Menu 'Engine traffic'; sleep 2; Say "stand: $((Id (Main) 'StateText').Current.Name)"; Rijen | % { Say "motor: $_" }; Shot 'po-motor'
function Kop($n) { $h = (Id (Main) 'ContactList').FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::HeaderItem))) | ? { $_.Current.Name -like "$n*" } | select -First 1; if ($h) { MuisOp $h; sleep 1 } else { Say "FOUT geen kolom $n" } }
function Eerste { @(Rijen | % { ($_ -split ' ; ')[0] }) }
$gewoon = Eerste; Kop 'Server'; $op = Eerste; Shot 'po-sorteer'; Click (Id (Main) 'RefreshButton'); sleep 1; $na = Eerste; Kop 'Server'; $af = Eerste; Kop 'Server'; $terug = Eerste
Say "sorteren: op $(($op -join ',') -eq (($gewoon | sort) -join ',')), blijft $($na.Count -gt 1 -and ($na -join ',') -eq (($na | sort) -join ',')), af $(($af -join ',') -eq (($af | sort -Descending) -join ',')), terug $(($terug -join ',') -ne ($af -join ','))"; Say "   $($op -join ' ')"
Kijk 150; Click (Id (Main) 'RefreshButton'); sleep 1; Say '-- na 150 s rust'; Rijen | % { Say "motor: $_" }
$r = (Id (Main) 'ContactList').FindFirst($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))); if ($r) { $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; $was = (Id (Main) 'BlockButton').Current.Name; Click (Id (Main) 'BlockButton'); sleep 2; $d = Win 'Engine traffic'; if ($d) { Say 'waarschuwing gezien' } else { Say "knop: $was -> $((Id (Main) 'BlockButton').Current.Name)" } }
Set-Clipboard 'leeg'; $los = (Id (Main) 'ContactList').GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection(); if ($los) { $los[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).RemoveFromSelection() }; Click (Id (Main) 'AskButton'); sleep 6; $k = (Get-Clipboard -Raw); Say "claude-vraag: $($k -match '<servers>') smartscreen: $($k -match 'smartscreen') wikipedia: $($k -match 'wikipedia') $(([regex]::Match($k, 'Not shown.*')).Value)"; Shot 'po-claude'
Click (Nm (Main) 'Settings'); $w = DWin 'Settings'; (Id $w 'CatAll').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; (Id $w 'SuggestBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); $voor = (Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).SearchSuggestions; Click (Id $w 'ConfigButton'); Vraag 'Settings' '6'; sleep 4; Say "bewaard bij weggaan: $((Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).SearchSuggestions -ne $voor)"
Click (Nm (Main) 'Settings'); $w = DWin 'Settings'; (Id $w 'CatAll').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Click (Id $w 'ConfigButton'); sleep 3; Say "zonder wijziging geen vraag: $(-not (Win 'Settings'))"
Say "buiten de poortwachter om: $($global:Buiten.Count) $($global:Buiten.Keys -join ' ')"; Say "langs de poortwachter gezien: $($global:Binnen -gt 20)"
Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='.NET Runtime' } -MaxEvents 2 -ErrorAction SilentlyContinue | % { Say "FOUT crash: $($_.Message.Substring(0,[Math]::Min(900,$_.Message.Length)) -replace '\s+',' ')" }
$p.Kill(); Stop-Job $srv; Remove-Job $srv -Force; sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
Klaar @('geblokkeerd: [1-9]\d* lijnen, zonder etiket: 0', 'opties: --proxy-server="?socks5://127.0.0.1', 'open: Loaded: https://www.wikipedia', 'open: Loaded: https://www.youtube', 'onbekend: .*cannot be found', 'localhost: thuis=dicht', 'stand: The gatekeeper is on', 'bewaard bij weggaan: True', 'zonder wijziging geen vraag: True', 'buiten de poortwachter om: 0', 'langs de poortwachter gezien: True', 'sorteren: op True, blijft True, af True, terug True', 'alleen motor: .* 0 andere', 'menu motor: Block edge\.microsoft\.com.*Show only.*Look up.*Copy line', 'na blokkeren: .*blocked.*\| .*edge\.microsoft\.com', 'menu geblokkeerd: Allow edge', 'na toelaten: \[\]', 'knop weg: True', 'menu FreeW3: .*Copy line', 'menu pagina: Deny .*Copy line', 'verborgen: -host:', 'claude-vraag: True smartscreen: True wikipedia: False')

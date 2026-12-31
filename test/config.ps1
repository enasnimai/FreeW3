# about:config, help met uitleg bij de tools, en de schakelaar voor wachtwoordsleutels.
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

function Sluit { [void](Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); for ($i=0; $i -lt 60; $i++) { if (-not (Get-Process FreeW3 -ErrorAction SilentlyContinue)) { break }; sleep 1 }; Say "   gesloten na $i s" }
function Main { Win 'FreeW3 Browser*' }
function Slot { DWin 'FreeW3 is locked' 60 }
function Open1($w, $id, $tekst) { Val $w $id $tekst; Click (Id $w 'OpenButton'); sleep 5 }
function Toets($k) { [System.Windows.Forms.SendKeys]::SendWait($k); sleep 1 }
function Inst($id) { Click (Nm (Main) 'Settings'); $w = DWin 'Settings'; (Id $w 'CatAll').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Click (Id $w $id); sleep 2 }
function Lijst { (Id (Main) 'List').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))) | % { $_ } }

$web = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8501/'); $l.Start(); while ($true) { $q = $l.GetContext(); $r = $q.Response; $r.ContentType = 'text/html'; $r.AddHeader('Cache-Control','no-store')
  $t = '<title>wacht</title><canvas></canvas><script>(async()=>{const uit=[document.querySelector("canvas").getContext("webgl")?"webgl":"geen-webgl",typeof WebAssembly=="undefined"?"geen-wasm":"wasm",typeof PublicKeyCredential=="undefined"?"geen-sleutels":"sleutels"];if(typeof PublicKeyCredential=="undefined"){try{await navigator.credentials.get({publicKey:{challenge:new Uint8Array(16)}})}catch(e){uit.push(e.name)}}const t0=performance.now();let x=0;for(let i=0;i<3e7;i++)x=(x*31+i)|0;uit.push(performance.now()-t0>250?"traag":"snel");document.title=uit.join(" ")})()</script>'
  $b = [Text.Encoding]::UTF8.GetBytes($t); try { $r.OutputStream.Write($b,0,$b.Length); $r.Close() } catch {} } }
function Titels { (Id (Main) 'TabList').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | % { $_.Current.Name } }
function Zoek($w) { Val (Main) 'SearchBox' $w; sleep 1; Say "   $((Id (Main) 'CountText').Current.Name)" }
function Kies($naam) { Zoek $naam; $r = Lijst | ? { $_.Current.Name -like "$naam  *" } | select -First 1; if (-not $r) { Say "FOUT $naam ontbreekt"; return }; $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Say "   $((Id (Main) 'ItemText').Current.Name)" }
function Gezegd { Say "   -> $((Id (Main) 'StateText').Current.Name)" }
Zet '{"SettingsVersion":12,"AutoUpdateEngine":false,"IctBasics":false,"AdBlockEnabled":false,"FilterLists":[]}'
$p = Start-Process $exe -PassThru; sleep 25
Say '== about:config'; Go 'about:config'; sleep 3; Say "tabbladen: $((Titels) -join ' | ')  adres: $(Address)"; Say "   $((Id (Main) 'CountText').Current.Name)"; Shot 'cfg-lijst'
Go 'about:config'; sleep 2; Say "nog eens: $((Titels) -join ' | ')"
Kies 'edge.zoom'; Val (Main) 'ValueBox' '9999'; Click (Id (Main) 'SetButton'); sleep 1; Gezegd; Val (Main) 'ValueBox' '125'; Click (Id (Main) 'SetButton'); sleep 1; Gezegd
Kies 'theme'; Val (Main) 'ValueBox' 'licht'; Click (Id (Main) 'SetButton'); sleep 2; Gezegd; Shot 'cfg-licht'; Click (Id (Main) 'ResetButton'); sleep 1; Gezegd
Kies 'proMode'; Click (Id (Main) 'SwitchButton'); sleep 3; Gezegd; Say "   Pro: $((Id (Main) 'StrictModeButton').Current.Name)"; Click (Id (Main) 'SwitchButton'); sleep 3; Say "   Pro: $((Id (Main) 'StrictModeButton').Current.Name)"
Kies 'adBlockEnabled'; Click (Id (Main) 'SwitchButton'); sleep 3; Gezegd; Say "   $((Id (Main) 'AdBlockButton').Current.Name)"; Click (Id (Main) 'SwitchButton'); sleep 3
Kies 'wireGuardConfig'; Say "   knoppen: $([bool](Id (Main) 'SetButton')) $([bool](Id (Main) 'SwitchButton'))"
Zoek ''; MuisOp (Id (Main) 'ChangedBox'); sleep 1; Say "gewijzigd ($((Id (Main) 'CountText').Current.Name)):"; Lijst | % { Say "   $($_.Current.Name)" }
Say '== motor'; Go 'http://localhost:8501/'; sleep 6; Say "zonder wijziging: $((Titels) -join ' | ')"
Go 'about:config'; sleep 2; if ((Id (Main) 'ChangedBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On') { MuisOp (Id (Main) 'ChangedBox'); sleep 1 }
foreach ($n in 'engine.noWebGL','engine.noJit','engine.darkSites') { Kies $n; Click (Id (Main) 'SwitchButton'); sleep 1; Gezegd }
Kies 'edge.passkeys'; Click (Id (Main) 'SwitchButton'); sleep 1; Gezegd
Click (Id (Main) 'RestartButton'); sleep 12; Gezegd; Go 'http://localhost:8501/?na'; sleep 7; Say "na herstarten: $((Titels) -join ' | ')"; Shot 'cfg-motor'
Say '== help'; Toets '{F1}'; sleep 5; Say ((Titels) -join ' | '); Shot 'help'
Pro $true; Click (Id (Main) 'ToolsButton'); sleep 2; $k = El $A::RootElement $A::AutomationIdProperty 'Tool_subnet'; Click $k; sleep 3; Click (Id (Main) 'HelpButton'); sleep 5; Say ((Titels) -join ' | '); Shot 'help-tool'
Go 'about:help'; sleep 4; Say ((Titels) -join ' | ')
Sluit; $s = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json; Say "bewaard: zoom $($s.Edge.Zoom), vlaggen $($s.EngineFlags -join ','), sleutels $($s.Edge.Passkeys)"
Say '== ssh'; $pw = 'Proef-Wacht-19!x'; if (-not (Get-Service sshd -ErrorAction SilentlyContinue)) { Say 'sshd toevoegen'; Add-WindowsCapability -Online -Name OpenSSH.Server~~~~0.0.1.0 | Out-Null }
New-LocalUser fw3ssh -Password (ConvertTo-SecureString $pw -AsPlainText -Force) | Out-Null; Add-LocalGroupMember Administrators fw3ssh; Start-Service sshd; sleep 3; Say "sshd: $((Get-Service sshd).Status)"
function Menu($naam) { $e = $null; for ($i = 0; $i -lt 6 -and -not $e; $i++) { if (-not (El $A::RootElement $A::AutomationIdProperty 'Tool_help')) { Click (Id (Main) 'ToolsButton') }; sleep 1; $e = $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) | ? { $_.Current.AutomationId -match '^(Tool_|FirewallButton)' -and $_.Current.Name -like $naam } | select -First 1 }; if ($e) { Click $e } else { Say "FOUT niet in de Toolbox: $naam" }; sleep 3 }
function Vraag($titel, $knop) { $d = Dlg $titel 30; if (-not $d) { Say "FOUT geen venster $titel"; return }; $x = $d.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | % { $_.Current.Name }; Say "   [$titel] $(($x -join ' ') -replace '\s+',' ')"; MuisOp (El $d $A::AutomationIdProperty $knop); sleep 1 }
function Kop { (Id (Main) 'TitleText').Current.Name }
function Bewijs($n) { $f = "C:\Users\Public\$n.txt"; "$n $(Test-Path $f) $(if (Test-Path $f) { (Get-Content $f -Raw).Trim() })" }
$p = Start-Process $exe -PassThru; sleep 25; Menu 'SSH terminal*'; Shot 'ssh-form'
Val (Main) 'HostBox' 'fw3ssh@127.0.0.1:22'; Val (Main) 'NameBox' 'Proefserver'; Val (Main) 'PasswordBox' 'fout'; Click (Id (Main) 'ConnectButton'); Vraag 'New server' '6'; sleep 8; Say "fout wachtwoord: $((Id (Main) 'StateText').Current.Name)"
Val (Main) 'PasswordBox' $pw; Click (Id (Main) 'SaveButton'); sleep 1; Say (Id (Main) 'StateText').Current.Name; Click (Id (Main) 'ConnectButton'); for ($i=0; $i -lt 90 -and (Kop) -like 'Connecting to*'; $i++) { sleep 1 }; sleep 6; if (-not (Id (Main) 'TitleText')) { Say "FOUT verbinden: $((Id (Main) 'StateText').Current.Name)" }; Say "na $i s, kop: $(Kop)  tabs: $((Titels) -join ' | ')"
Toets 'echo hallo > C:\Users\Public\typ.txt{ENTER}'; sleep 3; Say (Bewijs 'typ'); $n = Tabs; Toets '^w'; sleep 2; Say "Ctrl+W sluit het tabblad niet: $((Tabs) -eq $n)"; Shot 'ssh-vol'; Toets '{ESC}'
[System.Windows.Forms.Clipboard]::SetText("whoami > C:\Users\Public\plak.txt`r`n"); $t1 = Nm (Main) 'Terminal'; $r = $t1.Current.BoundingRectangle; [void][M]::SetCursorPos([int]($r.X+$r.Width/2), [int]($r.Y+$r.Height/2)); [M]::mouse_event(8,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(16,0,0,0,[UIntPtr]::Zero); sleep 2; Vraag 'Run immediately?' '6'; sleep 3; Say (Bewijs 'plak')
Toets 'cls{ENTER}'; Toets 'echo kopieer-mij{ENTER}'; sleep 2; [System.Windows.Forms.Clipboard]::SetText('empty'); Drag ([int]$r.X+10) ([int]$r.Y+8) ([int]($r.X+400)) ([int]($r.Y+120)); sleep 1; Say "gekopieerd: $(([System.Windows.Forms.Clipboard]::GetText() -replace '\s+',' '))"; Shot 'ssh-kopie'
Add-Type 'using System; using System.Runtime.InteropServices; public static class K { [DllImport("user32.dll")] public static extern void keybd_event(byte k,byte s,uint f,UIntPtr e); }'
[K]::keybd_event(16,42,0,[UIntPtr]::Zero); Drag ([int]$r.X+10) ([int]$r.Y+8) ([int]($r.X+400)) ([int]($r.Y+120)); [K]::keybd_event(16,42,2,[UIntPtr]::Zero); sleep 1; Say "gekopieerd met Shift: $(([System.Windows.Forms.Clipboard]::GetText() -replace '\s+',' '))  terminal: $($r.X),$($r.Y),$($r.Width),$($r.Height)"; Shot 'ssh-terminal'
Click (Id (Main) 'BiggerButton'); sleep 1; Click (Id (Main) 'BiggerButton'); sleep 2; Toets 'mode con > C:\Users\Public\maat.txt{ENTER}'; sleep 2; Say (Bewijs 'maat' ) ; Toets 'exit{ENTER}'; sleep 4; Say "na exit: $(Kop)"; Shot 'ssh-exit'
Click (Id (Main) 'AgainButton'); sleep 1; Say "lijst: $((Id (Main) 'Servers').FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name })"
$raw = [IO.File]::ReadAllText("$data\ssh.dat"); Say "leesbaar op schijf: adres $($raw.Contains('127.0.0.1')) wachtwoord $($raw.Contains($pw))"
Stop-Service sshd; Remove-Item C:\ProgramData\ssh\ssh_host_*; Start-Service sshd; sleep 4; Val (Main) 'PasswordBox' $pw; Click (Id (Main) 'ConnectButton'); Vraag 'The server has changed' '7'; sleep 3; Say (Id (Main) 'StateText').Current.Name
Sluit; Remove-LocalUser fw3ssh
Stop-Job $web; Say "crash: $(@(Get-WinEvent -FilterHashtable @{LogName='Application';ProviderName='.NET Runtime'} -ErrorAction SilentlyContinue).Count)"

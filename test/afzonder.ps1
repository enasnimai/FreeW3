# Programma's nakijken en in afzondering proberen.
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
function Menu($naam) { $e = $null; for ($i = 0; $i -lt 6 -and -not $e; $i++) { if (-not (El $A::RootElement $A::AutomationIdProperty 'Tool_help')) { Click (Id (Main) 'ToolsButton') }; sleep 1; $e = $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) | ? { $_.Current.AutomationId -match '^(Tool_|FirewallButton)' -and $_.Current.Name -like $naam } | select -First 1 }; if ($e) { Click $e } else { Say "FOUT niet in de Toolbox: $naam" }; sleep 3 }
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
Say '== programma nakijken'
Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory C:\uit -Force | Out-Null
Zet '{"SettingsVersion":12,"AutoUpdateEngine":false,"AutoUpdateApp":false,"IctBasics":false,"AdBlockEnabled":false,"HttpsOnly":false,"FilterLists":[]}'
Set-Content "$env:USERPROFILE\Documents\geheim.txt" 'KROKODIL'
Set-Content C:\uit\p.cs @'
using System; using System.IO; using System.Net; using Microsoft.Win32; using System.Diagnostics; using System.Windows.Forms;
class P { static string s=""; static void T(string n, Action a){ try { a(); s+=n+" ok; "; } catch(Exception e){ s+=n+" nee; "; } }
 static void Main(){
 T("net", ()=>{ using(var w=new WebClient()) w.DownloadString("http://example.com/"); });
 T("doc", ()=>File.ReadAllText(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)+"\\geheim.txt"));
 T("freew3", ()=>File.ReadAllText(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)+"\\FreeW3\\settings.json"));
 T("run", ()=>Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run").SetValue("Kwaad","C:\\kwaad.exe"));
 T("hosts", ()=>File.AppendAllText("C:\\Windows\\System32\\drivers\\etc\\hosts","\r\n1.2.3.4 bank.be"));
 T("pf", ()=>{ Directory.CreateDirectory("C:\\Program Files\\Kwaad"); File.WriteAllText("C:\\Program Files\\Kwaad\\a.exe","x"); });
 T("svc", ()=>{ var p=Process.Start(new ProcessStartInfo("sc.exe","create KwaadSvc binPath= C:\\kwaad.exe start= auto"){UseShellExecute=false}); p.WaitForExit(); if(p.ExitCode!=0) throw new Exception(); });
 File.WriteAllText("C:\\verslag.txt", s); MessageBox.Show(s,"Kwaad programma"); } }
'@
& C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /out:C:\uit\kwaad.exe C:\uit\p.cs | Out-Null
[IO.File]::WriteAllText('C:\uit\eicar.exe', ('X5O!P%@AP[4\PZX54(P^)7CC)7}$' + 'EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*'))
Invoke-WebRequest 'https://github.com/enasnimai/FreeW3/releases/download/v0.21.1/FreeW3-0.21.1-x64.msi' -OutFile C:\uit\pakket.msi -ErrorAction SilentlyContinue; if (-not (Test-Path C:\uit\pakket.msi)) { $r = Invoke-RestMethod 'https://api.github.com/repos/enasnimai/FreeW3/releases/latest'; Invoke-WebRequest ($r.assets | ? { $_.name -like '*.msi' } | select -First 1).browser_download_url -OutFile C:\uit\pakket.msi }
Copy-Item C:\Windows\System32\curl.exe C:\uit\curl.exe
function Teksten { ((Id (Main) 'CheckPage').FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | % { $_.Current.Name } | ? { $_ -match '^(! )?(Signed by|Virus scanner|Kind|Rights|Built for|Packed|Says it is|Files|Services|Starts with|Own code|Background|Scheduled|Drivers|Changes|Programs in|SHA)' }) }
function Naam($id) { $x = Id (Main) $id; if ($x) { $x.Current.Name } }
function Kijk($n) { Bestanden; Kies $n; Click (Id (Main) 'OpenButton'); for ($i = 0; $i -lt 90; $i++) { sleep 1; $v = Naam 'VerdictText'; if ($v -and $v -ne 'Looking inside…' -and $v -notlike 'Looking*') { break } }; Say "$n na $i s: $v"; Teksten | % { Say "  $_" }; Shot "af-$($n -replace '\W','')" }
$p = Start-Process $exe -PassThru; sleep 25; Bestanden
foreach ($f in 'kwaad.exe','eicar.exe','pakket.msi','curl.exe') { Click (Id (Main) 'ImportButton'); Dialoog 'Import into FreeW3' "C:\uit\$f"; sleep 4 }
Kijk 'eicar.exe'; Kijk 'curl.exe'; Kijk 'pakket.msi'; Kijk 'kwaad.exe'
Say '== afzondering'
Say "zonder Sandboxie geen knop: $(-not (Id (Main) 'IsolateButton'))"; Menu 'Components*'; Say "niet aangeboden: $(-not (Id (Main) 'SandboxieState'))"
# De test zet Sandboxie zelf op de pc; FreeW3 doet dat niet meer.
$r = Invoke-RestMethod 'https://api.github.com/repos/sandboxie-plus/Sandboxie/releases/latest'; $u = $r.assets.browser_download_url | ? { $_ -match 'Sandboxie-Classic-x64-v[\d.]+\.exe$' } | select -First 1; Invoke-WebRequest $u -OutFile C:\uit\sandboxie.exe -UseBasicParsing; Start-Process C:\uit\sandboxie.exe '/S /install' -Wait; for ($i = 0; $i -lt 60 -and -not (Test-Path "$env:ProgramFiles\Sandboxie\Start.exe"); $i++) { sleep 1 }; Say "sandboxie staat er: $(Test-Path "$env:ProgramFiles\Sandboxie\Start.exe")"
Kijk 'kwaad.exe'; Click (Id (Main) 'IsolateButton'); for ($i = 0; $i -lt 60; $i++) { sleep 1; $k = Win '*Kwaad programma*'; if ($k) { break } }; sleep 1; Say "loopt na $i s: $(Naam 'RunText')"
Say "venster: $([bool]$k): $(Get-Content "C:\Sandbox\FreeW3-$env:USERNAME\FreeW3Check\drive\C\verslag.txt" -ErrorAction SilentlyContinue); vensters van Sandboxie: $(@(Get-Process SbieCtrl -ErrorAction SilentlyContinue).Count)"; Shot 'af-loopt'
function Klaarmaken { Click (Id (Main) 'FinishButton'); for ($i = 0; $i -lt 90; $i++) { sleep 1; if ((Naam 'RunText') -match 'suspicious|think about|Could not') { break } }; Say "verslag na $i s: $(Naam 'RunText')"; Teksten | ? { $_ -match '^(! )?(Files|Starts|Background|Changes|Programs in|Scheduled|Drivers)' } | % { Say "  > $_" }; Shot "af-verslag$args" }
Klaarmaken 1
Say "echt: run $([bool](Get-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Run -ErrorAction SilentlyContinue).Kwaad) dienst $([bool](Get-Service KwaadSvc -ErrorAction SilentlyContinue)) map $(Test-Path 'C:\Program Files\Kwaad') hosts $([bool]((gc C:\Windows\System32\drivers\etc\hosts) -match 'bank')) doos $(Test-Path "C:\Sandbox\FreeW3-$env:USERNAME\FreeW3Check")"
Kijk 'pakket.msi'; Click (Id (Main) 'IsolateButton'); sleep 20; Say "msi: $(Naam 'RunText')"; Shot 'af-msi'; Say "vensters: $(($A::RootElement.FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name } | ? { $_ -match 'Setup|FreeW3' }) -join ' | ')"
[void](Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); for ($i = 0; $i -lt 60; $i++) { if (-not (Get-Process FreeW3 -ErrorAction SilentlyContinue)) { break }; sleep 1 }; sleep 2
Say "na sluiten ($i s): doos $(Test-Path "C:\Sandbox\FreeW3-$env:USERNAME\FreeW3Check"), kopieen $(@(Get-ChildItem $env:TEMP -Filter 'FreeW3-check-*').Count), msiexec-vensters $(@($A::RootElement.FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.Name -like '*Setup*' }).Count)"
Say "sandboxie-resten: $((Get-ChildItem 'C:\Users\Public\Desktop',"$env:USERPROFILE\Desktop" -Filter '*andbox*').Name -join ', ')"
# Zoals een vroegere versie het achterliet.
New-Item -ItemType Directory -Force "$data\onderdelen\Sandboxie" | Out-Null; Set-Content "$data\onderdelen\Sandboxie\versie.txt" '5.0'
$p = Start-Process $exe -PassThru; sleep 25; Menu 'Components*'; Say "geen Add meer: $(-not (Id (Main) 'SandboxieAdd'))"; Click (Id (Main) 'SandboxieRemove'); for ($i = 0; $i -lt 60; $i++) { sleep 1; if (-not (Get-Service SbieSvc -ErrorAction SilentlyContinue)) { break } }; sleep 2; Say "verwijderd: $(Naam 'SandboxieState') dienst $([bool](Get-Service SbieSvc -ErrorAction SilentlyContinue))"; $p.Kill()
Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='.NET Runtime' } -MaxEvents 2 -ErrorAction SilentlyContinue | % { Say "FOUT crash: $($_.Message.Substring(0,[Math]::Min(900,$_.Message.Length)) -replace '\s+',' ')" }
sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; Klaar @('eicar.exe na .*infected', 'curl.exe na .*really comes from Microsoft', 'kwaad.exe na .*Be careful', '^  Kind: Windows Installer package', 'zonder Sandboxie geen knop: True', 'niet aangeboden: True', 'sandboxie staat er: True', 'geen Add meer: True', 'venster: True: net nee; doc nee; freew3 nee; run ok; hosts ok; pf ok; svc ok; .*Sandboxie: 0', 'verwijderd: .*False', '^  > ! Starts with Windows: Kwaad', '^  > ! Background services: KwaadSvc', '^  > ! Changes the address book', 'echt: run False dienst False map False hosts False doos False', 'msi: It is running', 'na sluiten .*doos False, kopieen 0')

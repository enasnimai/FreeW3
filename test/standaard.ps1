# Installatie met de MSI: standaard-app, links van andere programma's, logboek en Windows Logboeken.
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


$enc = New-Object Text.UTF8Encoding $false
function Tabs { $l = Id (Main) 'TabList'; @($l.FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition)).Count }
function Logs { Get-ChildItem "$data\logs\freew3-*.log" -ErrorAction SilentlyContinue | % { [IO.File]::ReadAllText($_.FullName, [Text.Encoding]::UTF8) } }
function Events { @(Get-WinEvent -FilterHashtable @{ LogName = 'FreeW3'; ProviderName = 'FreeW3' } -ErrorAction SilentlyContinue) }
function Zet($json) { New-Item -ItemType Directory -Force $data | Out-Null; [IO.File]::WriteAllText("$data\settings.json", $json, $enc) }
function Weg { Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 3 }
Weg
$srv = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8501/'); $l.Start(); while ($true) { $c = $l.GetContext(); $b = [Text.Encoding]::UTF8.GetBytes("<title>Pagina $($c.Request.Url.AbsolutePath)</title><h1>$($c.Request.Url.PathAndQuery)</h1>"); $c.Response.ContentType='text/html'; $c.Response.OutputStream.Write($b,0,$b.Length); $c.Response.Close() } }

Say '== MSI'
$msi = Resolve-Path .\FreeW3-test.msi
$p = Start-Process msiexec -ArgumentList "/i `"$msi`" /qn /l*v `"$env:TEMP\msi.log`"" -Wait -PassThru; Say "installatie: $($p.ExitCode)"
Say "RegisteredApplications: $((Get-ItemProperty 'HKLM:\SOFTWARE\RegisteredApplications').FreeW3)"
$cap = 'HKLM:\SOFTWARE\Clients\StartMenuInternet\FreeW3\Capabilities'
Say "url: $((Get-ItemProperty "$cap\URLAssociations").https); html: $((Get-ItemProperty "$cap\FileAssociations").'.html'); pdf: $((Get-ItemProperty "$cap\FileAssociations").'.pdf')"
$cmd = (Get-ItemProperty 'HKLM:\SOFTWARE\Classes\FreeW3HTML\shell\open\command').'(default)'; Say "opdracht: $cmd"
(wevtutil gl FreeW3 2>&1) | % { Say "  $_" }; try { [Diagnostics.EventLog]::WriteEntry('FreeW3','proef','Information',5); sleep 2; Say "proefregel: $((Events).Count)" } catch { Say "proefregel FOUT $_" }; Get-WinEvent -LogName FreeW3 -ErrorAction Continue 2>&1 | select -First 3 | % { Say "  $($_.Message) $_" }
Say "bron in Logboeken: $([Diagnostics.EventLog]::SourceExists('FreeW3'))"
function Via($u) { $c = $cmd.Replace('%1', $u); $i = $c.IndexOf('"', 1); $q = Start-Process $c.Substring(1, $i - 1) -ArgumentList $c.Substring($i + 2) -PassThru; $q }

Say '== starten met een link'
Zet '{"AutoUpdateEngine":false,"SettingsVersion":12,"FilterLists":[]}'
$p = Via 'http://localhost:8501/een?a=1&b=2'; sleep 20; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); sleep 1
Say "adres: $(Address); tabbladen: $(Tabs)"
Say '== tweede link'
$q = Via 'http://localhost:8501/twee'; [void]$q.WaitForExit(15000); sleep 4
Say "adres: $(Address); tabbladen: $(Tabs); processen: $(@(Get-Process FreeW3).Count); tweede gestopt: $($q.HasExited) $($q.ExitCode)"
Say '== geminimaliseerd'
(Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Minimized'); sleep 2
$q = Via 'http://localhost:8501/drie'; [void]$q.WaitForExit(15000); sleep 4
Say "adres: $(Address); stand: $((Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Current.WindowVisualState); tabbladen: $(Tabs)"
Say '== bestanden'
[IO.File]::WriteAllText("$env:TEMP\een pagina.html", '<title>Lokaal bestand</title><h1>lokaal</h1>', $enc)
$q = Via "$env:TEMP\een pagina.html"; [void]$q.WaitForExit(15000); sleep 4; Say "html: $(Address)"
$pdf = "%PDF-1.4`n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj`n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj`n3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 400 300]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>endobj`n4 0 obj<</Length 48>>stream`nBT /F1 28 Tf 40 150 Td (Pdf in FreeW3) Tj ET    `nendstream endobj`n5 0 obj<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>endobj`ntrailer<</Root 1 0 R>>"
[IO.File]::WriteAllText("$env:TEMP\een.pdf", $pdf, [Text.Encoding]::ASCII)
$q = Via "$env:TEMP\een.pdf"; [void]$q.WaitForExit(15000); sleep 6; Say "pdf: $(Address)"; Shot 'pdf'
$n = Tabs; $q = Via 'javascript:alert(1)'; [void]$q.WaitForExit(15000); $q = Via "$env:WINDIR\notepad.exe"; [void]$q.WaitForExit(15000); sleep 2; Say "rare vragen: tabbladen erbij $((Tabs) - $n)"

Say '== fouten in het logboek'
Go 'http://bestaat-niet.test/geheim?token=abc'; sleep 6; Say "status: $(Status)"
$k = Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | ? { $_.CommandLine -like '*--type=renderer*' }; $k | % { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }; sleep 4
Say '== instellingen'
Click (Nm (Main) 'Instellingen'); $w = DWin 'Instellingen'; sleep 1
$b = Id $w 'LogFolderButton'; $b.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern) 2>$null
Shot 'instellingen'
Click (Id $w 'EventsButton'); sleep 30; Shot 'logboeken'; Get-Process mmc -ErrorAction SilentlyContinue | Stop-Process -Force
Click (Id $w 'DefaultButton'); sleep 8; Shot 'standaard'; Get-Process SystemSettings -ErrorAction SilentlyContinue | Stop-Process -Force
Click (Nm $w 'Annuleren'); sleep 1

Say '== sluiten en meteen opnieuw'
[void](Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); $p = Via 'http://localhost:8501/vier'; sleep 15; Say "adres: $(Address); tabbladen: $(Tabs); processen: $(@(Get-Process FreeW3).Count)"
[void](Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); sleep 6
Say "blijft er iets draaien: $(@(Get-Process FreeW3 -ErrorAction SilentlyContinue).Count)"
Say 'logbestand:'; (Logs) -split "`r?`n" | ? { $_ } | % { Say "  $_" }
Say 'Windows Logboeken:'; Events | Sort-Object RecordId | % { Say "  $($_.Id) $($_.LevelDisplayName): $($_.Message -replace '\s+', ' ')" }
Say "adres gelekt: $(((Logs) + ((Events).Message -join ' ')) -match 'geheim|token|localhost:8501')"

Say '== privacy aan'
Remove-Item "$data\logs\*"; $voor = (Events).Count; Zet '{"AutoUpdateEngine":false,"SettingsVersion":12,"FilterLists":[],"PrivacyEnabled":true}'
$p = Start-Process $exe -PassThru; sleep 15; Go 'http://bestaat-niet.test/'; sleep 5; [void](Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); sleep 6
Say "logbestanden: $(@(Get-ChildItem "$data\logs").Count); events erbij: $((Events).Count - $voor)"
Say '== verwijderen'
Weg; $p = Start-Process msiexec -ArgumentList "/x `"$msi`" /qn" -Wait -PassThru
Say "verwijderd: $($p.ExitCode); app nog geregistreerd: $([bool](Get-ItemProperty 'HKLM:\SOFTWARE\RegisteredApplications').FreeW3); bron weg: $(-not (Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Services\EventLog\FreeW3')); .html intact: $(Test-Path 'HKLM:\SOFTWARE\Classes\.html')"
Stop-Job $srv
exit 0

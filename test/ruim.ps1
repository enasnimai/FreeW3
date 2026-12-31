# Favorieten opruimen, nakijken en gelijk houden met Nextcloud.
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
Say '== favorieten opruimen'
Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; Remove-Item C:\nc.txt -ErrorAction SilentlyContinue
$cert = New-SelfSignedCertificate -DnsName 'localhost' -CertStoreLocation Cert:\LocalMachine\My; $st = New-Object Security.Cryptography.X509Certificates.X509Store 'Root', 'LocalMachine'; $st.Open('ReadWrite'); $st.Add($cert); $st.Close()
netsh http add sslcert ipport=0.0.0.0:8643 certhash=$($cert.Thumbprint) appid='{11111111-2222-3333-4444-555555555555}' | Out-Null
$srv = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8613/'); $l.Prefixes.Add('https://localhost:8643/'); $l.Start(); $mark = [ordered]@{ 5 = @{ id = 5; url = 'https://localhost:8643/ginder'; title = 'Van ginder'; folders = @(3) } }; $map = [ordered]@{ 3 = @{ id = 3; title = 'Thuis'; parent_folder = -1; children = @() } }; $n = 20
  function Boom($ouder) { ,@($map.Values | ? { $_.parent_folder -eq $ouder } | % { @{ id = $_.id; title = $_.title; parent_folder = $_.parent_folder; children = (Boom $_.id) } }) }
  while ($true) { $c = $l.GetContext(); $q = $c.Request; $a = $c.Response; $pad = $q.Url.AbsolutePath; $uit = ''; $a.ContentType = 'application/json'
    try {
      $in = (New-Object IO.StreamReader $q.InputStream, ([Text.Encoding]::UTF8)).ReadToEnd()
      if ($pad -like '*/rest/v2/*' -or $pad -like '*/remote.php/*') { Add-Content C:\nc.txt "$($q.HttpMethod) $($pad -replace '.*/v2/','') $in" }
      if ($pad -like '*/remote.php/*') { if ($q.HttpMethod -eq 'MKCOL') { $a.StatusCode = 201 } else { $a.StatusCode = 207; $uit = '<?xml version="1.0"?><d:multistatus xmlns:d="DAV:"></d:multistatus>' } }
      elseif ($pad -like '*/rest/v2/*') {
        $deel = ($pad -replace '.*/v2/','').Split('/'); $o = if ($in) { $in | ConvertFrom-Json }
        $data2 = if ($deel[0] -eq 'lock') { $null } elseif ($q.HttpMethod -eq 'GET' -and $deel[0] -eq 'folder') { Boom -1 } elseif ($q.HttpMethod -eq 'GET') { @($mark.Values) }
        if ($q.HttpMethod -eq 'POST' -and $deel[0] -eq 'folder') { $n++; $map["$n"] = @{ id = $n; title = $o.title; parent_folder = $o.parent_folder; children = @() }; $uit = @{ status = 'success'; item = $map["$n"] } | ConvertTo-Json -Depth 5 }
        elseif ($q.HttpMethod -eq 'POST' -and $deel[0] -eq 'bookmark') { $n++; $mark["$n"] = @{ id = $n; url = $o.url; title = $o.title; folders = @($o.folders) }; $uit = @{ status = 'success'; item = $mark["$n"] } | ConvertTo-Json -Depth 5 }
        else { if ($q.HttpMethod -eq 'DELETE' -and $deel[0] -eq 'bookmark') { foreach ($k in @($mark.Keys)) { if ("$k" -eq $deel[1]) { $mark.Remove($k) } } }; $uit = @{ status = 'success'; data = @($data2) } | ConvertTo-Json -Depth 6 } }
      elseif ($pad -eq '/weg') { $a.StatusCode = 404 } elseif ($pad -eq '/oud') { $a.StatusCode = 301; $a.RedirectLocation = 'https://localhost:8643/nieuw' } elseif ($pad -eq '/nee') { $a.StatusCode = 403 }
      else { $a.ContentType = 'text/html'; $uit = '<title>pagina</title>ok' }
      $b = [Text.Encoding]::UTF8.GetBytes("$uit"); $a.OutputStream.Write($b, 0, $b.Length); $a.Close() } catch { Add-Content C:\nc.txt "FOUT $_"; try { $a.Abort() } catch { } } } }
$h = 'http://localhost:8613'
Zet ('{"SettingsVersion":12,"AutoUpdateEngine":false,"AutoUpdateApp":false,"IctBasics":false,"AdBlockEnabled":false,"FilterLists":[],"Favorites":[{"Title":"Goed","Url":"H/goed","Folder":""},{"Title":"Goed twee","Url":"H/goed/","Folder":"Werk"},{"Title":"Weg","Url":"H/weg","Folder":"Werk"},{"Title":"Verhuisd","Url":"H/oud","Folder":""},{"Title":"Weigert","Url":"H/nee","Folder":""},{"Title":"Bestaat niet","Url":"https://bestaat-niet-4242.invalid/","Folder":""}]}'.Replace('H/', "$h/"))
function St { (Id (Main) 'StateText').Current.Name }
function Care { $x = Id (Main) 'CareText'; if ($x) { $x.Current.Name -replace '\s+',' ' } else { '-' } }
function Regels { (Lijst | % { $_.Current.Name }) -join ' | ' }
function Favs { (Main).SetFocus(); Toets '^+o'; sleep 3 }
$p = Start-Process $exe -PassThru; sleep 25; Favs
Click (Id (Main) 'DoublesButton'); sleep 1; Say "dubbel: $(Care)"; Shot 'fa-dubbel'; Click (Id (Main) 'DoublesYes'); sleep 1; Say "na samenvoegen: $(Regels)"
Click (Id (Main) 'CheckButton'); for ($i = 0; $i -lt 60; $i++) { sleep 1; if ((Care) -match 'uncertain') { break } }; Say "nagekeken: $(Care)"; Say "lijst: $(Regels)"; Shot 'fa-nagekeken'
Click (Id (Main) 'MovedYes'); sleep 1; Click (Id (Main) 'GoneYes'); sleep 1; Click (Id (Main) 'CareDone'); sleep 1; Say "opgeruimd: $(Regels)"
Say '== slot en koppeling'
Inst 'LockSetButton'; $w = DWin 'Lock on FreeW3'; sleep 6; Val $w 'FirstBox' 'paard batterij nietje lamp'; Val $w 'SecondBox' 'paard batterij nietje lamp'; Click (Id $w 'NextButton'); sleep 1
(Id $w 'KeptBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep 1; Click (Id $w 'NextButton'); sleep 8; Say "slot: $(Status)"
Favs; Click (Id (Main) 'SyncButton'); sleep 4; Say "zonder koppeling: $((Id (Main) 'CloudState').Current.Name)"
Click (Id (Main) 'CloudConnectWebDav'); sleep 2; Val (Main) 'DavAddress' 'https://localhost:8643'; Val (Main) 'DavUser' 'ik'; (Id (Main) 'DavPassword').SetFocus(); Toets 'app-wachtwoord'; Click (Id (Main) 'DavConnectButton'); sleep 6; Say "verbonden: $((Id (Main) 'CloudState').Current.Name)"
function Sync { Favs; Click (Id (Main) 'SyncButton'); for ($i = 0; $i -lt 30; $i++) { sleep 1; if ((Id (Main) 'SyncYes') -or (St) -match 'same|Could not') { break } }; Say "plan: $(Care); $(St)" }
Sync; Shot 'fa-plan'; Click (Id (Main) 'SyncYes'); sleep 6; Say "gedaan: $(St)"; Say "hier: $(Regels)"; Shot 'fa-klaar'
Sync
$r = Lijst | ? { $_.Current.Name -like 'Weigert*' }; $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Click (Id (Main) 'RemoveButton'); sleep 1; Sync; Click (Id (Main) 'SyncYes'); sleep 6; Say "na verwijderen: $(St)"
Say "stand leesbaar op schijf: $((Get-ChildItem $data -File | ? { $s = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($_.FullName)); $s -match 'Van ginder|app-wachtwoord' }).Name -join ', ')."
Bestanden; Say "kopieen: $(Regels)"
Get-Content C:\nc.txt | % { Say "  $($_.Substring(0, [Math]::Min(190, $_.Length)))" }
$p.Kill(); Stop-Job $srv; Remove-Job $srv -Force
sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; Klaar @('dubbel: 1 favorites open', 'na samenvoegen: (?!.*Goed twee.*Goed ).*', 'nagekeken: 1 work, 1 moved, 2 gone, 1 uncertain', 'opgeruimd: .*Inactive/Werk', 'opgeruimd: .*https://localhost:8643/nieuw', 'verbonden: Connected', 'plan: In FreeW3: 1 added, 0 changed, 0 removed. In Nextcloud: 5 added', 'hier: .*Van ginder', 'plan: .*same in both', 'plan: .*In Nextcloud: 0 added, 0 changed, 1 removed', '^  DELETE bookmark/', 'stand leesbaar op schijf: \.$', 'kopieen: .*before sync')

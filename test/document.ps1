# Pdf bekijken en bewerken, LibreOffice toevoegen en gebruiken, en aanmelden met een certificaat (zoals eID).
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

$pdf = [Convert]::FromBase64String('JVBERi0xLjMKJZOMi54gUmVwb3J0TGFiIEdlbmVyYXRlZCBQREYgZG9jdW1lbnQgKG9wZW5zb3VyY2UpCjEgMCBvYmoKPDwKL0YxIDIgMCBSCj4+CmVuZG9iagoyIDAgb2JqCjw8Ci9CYXNlRm9udCAvSGVsdmV0aWNhIC9FbmNvZGluZyAvV2luQW5zaUVuY29kaW5nIC9OYW1lIC9GMSAvU3VidHlwZSAvVHlwZTEgL1R5cGUgL0ZvbnQKPj4KZW5kb2JqCjMgMCBvYmoKPDwvVHlwZSAvRW5jb2RpbmcgL0RpZmZlcmVuY2VzIFsyNCAvYnJldmUgL2Nhcm9uIC9jaXJjdW1mbGV4IC9kb3RhY2NlbnQgL2h1bmdhcnVtbGF1dCAvb2dvbmVrIC9yaW5nIC90aWxkZSAzOSAvcXVvdGVzaW5nbGUgOTYgL2dyYXZlIDEyOCAvYnVsbGV0IC9kYWdnZXIgL2RhZ2dlcmRibCAvZWxsaXBzaXMgL2VtZGFzaCAvZW5kYXNoIC9mbG9yaW4gL2ZyYWN0aW9uIC9ndWlsc2luZ2xsZWZ0IC9ndWlsc2luZ2xyaWdodCAvbWludXMgL3BlcnRob3VzYW5kIC9xdW90ZWRibGJhc2UgL3F1b3RlZGJsbGVmdCAvcXVvdGVkYmxyaWdodCAvcXVvdGVsZWZ0IC9xdW90ZXJpZ2h0IC9xdW90ZXNpbmdsYmFzZSAvdHJhZGVtYXJrIC9maSAvZmwgL0xzbGFzaCAvT0UgL1NjYXJvbiAvWWRpZXJlc2lzIC9aY2Fyb24gL2RvdGxlc3NpIC9sc2xhc2ggL29lIC9zY2Fyb24gL3pjYXJvbiAxNjAgL0V1cm8gMTY0IC9jdXJyZW5jeSAxNjYgL2Jyb2tlbmJhciAxNjggL2RpZXJlc2lzIC9jb3B5cmlnaHQgL29yZGZlbWluaW5lIDE3MiAvbG9naWNhbG5vdCAvLm5vdGRlZiAvcmVnaXN0ZXJlZCAvbWFjcm9uIC9kZWdyZWUgL3BsdXNtaW51cyAvdHdvc3VwZXJpb3IgL3RocmVlc3VwZXJpb3IgL2FjdXRlIC9tdSAxODMgL3BlcmlvZGNlbnRlcmVkIC9jZWRpbGxhIC9vbmVzdXBlcmlvciAvb3JkbWFzY3VsaW5lIDE4OCAvb25lcXVhcnRlciAvb25laGFsZiAvdGhyZWVxdWFydGVycyAxOTIgL0FncmF2ZSAvQWFjdXRlIC9BY2lyY3VtZmxleCAvQXRpbGRlIC9BZGllcmVzaXMgL0FyaW5nIC9BRSAvQ2NlZGlsbGEgL0VncmF2ZSAvRWFjdXRlIC9FY2lyY3VtZmxleCAvRWRpZXJlc2lzIC9JZ3JhdmUgL0lhY3V0ZSAvSWNpcmN1bWZsZXggL0lkaWVyZXNpcyAvRXRoIC9OdGlsZGUgL09ncmF2ZSAvT2FjdXRlIC9PY2lyY3VtZmxleCAvT3RpbGRlIC9PZGllcmVzaXMgL211bHRpcGx5IC9Pc2xhc2ggL1VncmF2ZSAvVWFjdXRlIC9VY2lyY3VtZmxleCAvVWRpZXJlc2lzIC9ZYWN1dGUgL1Rob3JuIC9nZXJtYW5kYmxzIC9hZ3JhdmUgL2FhY3V0ZSAvYWNpcmN1bWZsZXggL2F0aWxkZSAvYWRpZXJlc2lzIC9hcmluZyAvYWUgL2NjZWRpbGxhIC9lZ3JhdmUgL2VhY3V0ZSAvZWNpcmN1bWZsZXggL2VkaWVyZXNpcyAvaWdyYXZlIC9pYWN1dGUgL2ljaXJjdW1mbGV4IC9pZGllcmVzaXMgL2V0aCAvbnRpbGRlIC9vZ3JhdmUgL29hY3V0ZSAvb2NpcmN1bWZsZXggL290aWxkZSAvb2RpZXJlc2lzIC9kaXZpZGUgL29zbGFzaCAvdWdyYXZlIC91YWN1dGUgL3VjaXJjdW1mbGV4IC91ZGllcmVzaXMgL3lhY3V0ZSAvdGhvcm4gL3lkaWVyZXNpc10+PgplbmRvYmoKNCAwIG9iago8PCAvQmFzZUZvbnQgL0hlbHZldGljYSAvU3VidHlwZSAvVHlwZTEgL05hbWUgL0hlbHYgL1R5cGUgL0ZvbnQgL0VuY29kaW5nIDMgMCBSID4+CmVuZG9iago1IDAgb2JqCjw8Ci9CQm94IFsgMCAwIDIwMCAyNCBdIC9GaWx0ZXIgWyAvRmxhdGVEZWNvZGUgXSAvRm9ybVR5cGUgMSAvTGVuZ3RoIDk3IC9NYXRyaXggWyAxIDAgMCAxIDAgMCBdIC9SZXNvdXJjZXMgPDwgL1Byb2NTZXQgWy9QREYgL1RleHRdIC9Gb250IDw8L0hlbHYgNCAwIFI+PiA+PiAKICAvU3VidHlwZSAvRm9ybSAvVHlwZSAvWE9iamVjdAo+PgpzdHJlYW0KeJwljDEKg1AQBft3ijnBd3c1wd8qYmURCeQEiZ2gFnp8+QTeVDO81JLapsbZFxlGmBEN+1c/Jee/eZRzytKDgudM1KU5VL0vuqlHm4LA85Owoj5aZZTTUS8NU68bkvIVnWVuZHN0cmVhbQplbmRvYmoKNiAwIG9iago8PAovQVAgPDwKL04gNSAwIFIKPj4gL0JTIDw8Ci9TIC9TIC9XIDEKPj4gL0RBICgvSGVsdiAxMiBUZiAuMSAuMSAuMSByZykgL0RWICgpIC9GIDQgL0ZUIC9UeCAKICAvRmYgMCAvTUsgPDwKL0JDIFsgLjEgLjEgLjEgXSAvQkcgWyAuOCAuODQzIDEgXQo+PiAvTWF4TGVuIDEwMCAvUCA3IDAgUiAvUmVjdCBbIDQwIDEwMCAyNDAgMTI0IF0gL1N1YnR5cGUgL1dpZGdldCAKICAvVCAobmFhbSkgL1RVIChuYWFtKSAvVHlwZSAvQW5ub3QgL1YgKCkKPj4KZW5kb2JqCjcgMCBvYmoKPDwKL0Fubm90cyBbIDYgMCBSIF0gL0NvbnRlbnRzIDEzIDAgUiAvTWVkaWFCb3ggWyAwIDAgNDAwIDMwMCBdIC9QYXJlbnQgMTIgMCBSIC9SZXNvdXJjZXMgPDwKL0ZvbnQgMSAwIFIgL1Byb2NTZXQgWyAvUERGIC9UZXh0IC9JbWFnZUIgL0ltYWdlQyAvSW1hZ2VJIF0KPj4gL1JvdGF0ZSAwIAogIC9UcmFucyA8PAoKPj4gL1R5cGUgL1BhZ2UKPj4KZW5kb2JqCjggMCBvYmoKPDwKL0NvbnRlbnRzIDE0IDAgUiAvTWVkaWFCb3ggWyAwIDAgNDAwIDMwMCBdIC9QYXJlbnQgMTIgMCBSIC9SZXNvdXJjZXMgPDwKL0ZvbnQgMSAwIFIgL1Byb2NTZXQgWyAvUERGIC9UZXh0IC9JbWFnZUIgL0ltYWdlQyAvSW1hZ2VJIF0KPj4gL1JvdGF0ZSAwIC9UcmFucyA8PAoKPj4gCiAgL1R5cGUgL1BhZ2UKPj4KZW5kb2JqCjkgMCBvYmoKPDwKL0NvbnRlbnRzIDE1IDAgUiAvTWVkaWFCb3ggWyAwIDAgNDAwIDMwMCBdIC9QYXJlbnQgMTIgMCBSIC9SZXNvdXJjZXMgPDwKL0ZvbnQgMSAwIFIgL1Byb2NTZXQgWyAvUERGIC9UZXh0IC9JbWFnZUIgL0ltYWdlQyAvSW1hZ2VJIF0KPj4gL1JvdGF0ZSAwIC9UcmFucyA8PAoKPj4gCiAgL1R5cGUgL1BhZ2UKPj4KZW5kb2JqCjEwIDAgb2JqCjw8Ci9BY3JvRm9ybSAxNiAwIFIgL1BhZ2VNb2RlIC9Vc2VOb25lIC9QYWdlcyAxMiAwIFIgL1R5cGUgL0NhdGFsb2cKPj4KZW5kb2JqCjExIDAgb2JqCjw8Ci9BdXRob3IgKGFub255bW91cykgL0NyZWF0aW9uRGF0ZSAoRDoyMDI2MTIyNDEzNDkzNyswMCcwMCcpIC9DcmVhdG9yIChhbm9ueW1vdXMpIC9LZXl3b3JkcyAoKSAvTW9kRGF0ZSAoRDoyMDI2MTIyNDEzNDkzNyswMCcwMCcpIC9Qcm9kdWNlciAoUmVwb3J0TGFiIFBERiBMaWJyYXJ5IC0gXChvcGVuc291cmNlXCkpIAogIC9TdWJqZWN0ICh1bnNwZWNpZmllZCkgL1RpdGxlICh1bnRpdGxlZCkgL1RyYXBwZWQgL0ZhbHNlCj4+CmVuZG9iagoxMiAwIG9iago8PAovQ291bnQgMyAvS2lkcyBbIDcgMCBSIDggMCBSIDkgMCBSIF0gL1R5cGUgL1BhZ2VzCj4+CmVuZG9iagoxMyAwIG9iago8PAovRmlsdGVyIFsgL0FTQ0lJODVEZWNvZGUgL0ZsYXRlRGVjb2RlIF0gL0xlbmd0aCAxMjYKPj4Kc3RyZWFtCkdhcTRIV3NYQVImNFAiNz02dWppU1ttTmAoLFFtO28pZmU5Li86VTlwUFU0dDowO0pEK3BlJF9bbUZmaVtBIi1NOzRpLThUc0VtJ2s5Im46PHJCKy1fQCcqQT5EXylnYyEqSERfRj9iL1NHT3VlZlJmc0dNcyg/TGxQaGh+PmVuZHN0cmVhbQplbmRvYmoKMTQgMCBvYmoKPDwKL0ZpbHRlciBbIC9BU0NJSTg1RGVjb2RlIC9GbGF0ZURlY29kZSBdIC9MZW5ndGggMTMwCj4+CnN0cmVhbQpHYXBRaDBNakgiMEVkVF1cSSZbPStVXCdgTCdpWikkNmEqakwqaDNuJDZfUz9YcyUlSEU/Yy1ZXDwySzoiW151VUM0cUZwSnJ0Vjg2OmU4MjdSMUYvQW1WM2BPWzwyW1NqSCZMNjoiSXRDNzsiZDg8dVN1KC5hYm4oQj1bRSlgZH4+ZW5kc3RyZWFtCmVuZG9iagoxNSAwIG9iago8PAovRmlsdGVyIFsgL0FTQ0lJODVEZWNvZGUgL0ZsYXRlRGVjb2RlIF0gL0xlbmd0aCAxMzAKPj4Kc3RyZWFtCkdhcFFoME1qSCIwRWRUXVxJJls9K1VcJ2BMJ2laKSQ2YSpqTCpoM24kNl9TP1hzJSVIRT9jLVlcPDJLOiJbXnVVQzRxRnBKcnRWODY6ZTgyN1IxRi9BbVYzYFlzTVQmU2pIJkw2OiJJdEM3OyJkODx1U3UoLmFibihCPVtgKWBufj5lbmRzdHJlYW0KZW5kb2JqCjE2IDAgb2JqCjw8Ci9EQSAoL0hlbHYgMCBUZiAwIGcpIC9EUiA8PCAvRW5jb2RpbmcKPDwKL1JMQUZlbmNvZGluZwozIDAgUgo+PgovRm9udCA8PCAvSGVsdiA0IDAgUiA+Pgo+PiAvRmllbGRzIFsgNiAwIFIgXQo+PgplbmRvYmoKeHJlZgowIDE3CjAwMDAwMDAwMDAgNjU1MzUgZiAKMDAwMDAwMDA2MSAwMDAwMCBuIAowMDAwMDAwMDkyIDAwMDAwIG4gCjAwMDAwMDAxOTkgMDAwMDAgbiAKMDAwMDAwMTUyMSAwMDAwMCBuIAowMDAwMDAxNjE5IDAwMDAwIG4gCjAwMDAwMDE5NDEgMDAwMDAgbiAKMDAwMDAwMjIxMiAwMDAwMCBuIAowMDAwMDAyNDI1IDAwMDAwIG4gCjAwMDAwMDI2MjAgMDAwMDAgbiAKMDAwMDAwMjgxNSAwMDAwMCBuIAowMDAwMDAyOTAyIDAwMDAwIG4gCjAwMDAwMDMxNjQgMDAwMDAgbiAKMDAwMDAwMzIzNiAwMDAwMCBuIAowMDAwMDAzNDUzIDAwMDAwIG4gCjAwMDAwMDM2NzQgMDAwMDAgbiAKMDAwMDAwMzg5NSAwMDAwMCBuIAp0cmFpbGVyCjw8Ci9JRCAKWzxmYzM4YTM4YTg3YmQ3ZmE5MmRkMjZhYzM0MTBlYWJiZT48ZmMzOGEzOGE4N2JkN2ZhOTJkZDI2YWMzNDEwZWFiYmU+XQolIFJlcG9ydExhYiBnZW5lcmF0ZWQgUERGIGRvY3VtZW50IC0tIGRpZ2VzdCAob3BlbnNvdXJjZSkKCi9JbmZvIDExIDAgUgovUm9vdCAxMCAwIFIKL1NpemUgMTcKPj4Kc3RhcnR4cmVmCjQwMjYKJSVFT0YK'); New-Item -ItemType Directory -Force C:\doc | Out-Null; Get-ChildItem C:\doc | Remove-Item -Recurse -Force; [IO.File]::WriteAllBytes('C:\doc\proef.pdf', $pdf)
$srv = Start-Job -ArgumentList (,$pdf) { param($pdf) $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8503/'); $l.Start(); while ($true) { $c = $l.GetContext(); $u = $c.Request.Url.AbsolutePath; if ($u -eq '/kalender.pdf') { $c.Response.ContentType='application/pdf'; $b = $pdf } else { $c.Response.ContentType='text/html'; $b = [Text.Encoding]::UTF8.GetBytes("<title>ok</title>$u") }; if ($u -like '/host*' -or $u -like '/ext*') { [IO.File]::AppendAllText('C:\doc\ext.txt', "$($c.Request.Url.PathAndQuery)`n") }; $c.Response.OutputStream.Write($b,0,$b.Length); $c.Response.Close() } }
function Open($p) { $q = Start-Process $exe -ArgumentList "--open `"$p`"" -PassThru; [void]$q.WaitForExit(15000) }
function Web($type, $naam) { $c = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $type)), (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $naam))); for ($i=0; $i -lt 20; $i++) { $f = (Main).FindFirst($T::Descendants, $c); if ($f) { return $f }; sleep -m 500 } }
function Toets($k) { [System.Windows.Forms.SendKeys]::SendWait($k); sleep 1 }
function Bewaar($titel, $pad) { $d = Dlg $titel 30; if (-not $d) { Say "FOUT geen venster '$titel'"; Shot 'geen-venster'; return }; sleep 1; Say "   voorstel: $((El $d $A::AutomationIdProperty '1001').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value)"; Toets ('^a' + $pad.Replace('~','{~}')); Toets '{ENTER}'; sleep 2; $o = Dlg 'Confirm Save As' 3; if ($o) { Say '   vraagt om te overschrijven'; Toets '%y'; sleep 1 }; sleep 2 }
function Tekst($p) { $s = [Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes($p)); $s }
Zet '{"AutoUpdateEngine":false,"SettingsVersion":12,"FilterLists":[],"IctBasics":false}'

Say '== pdf van de pc'
$p = Start-Process $exe -ArgumentList '--open C:\doc\proef.pdf' -PassThru; sleep 20; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); sleep 3
Say "adres: $(Address) status: $(Status)"; Shot 'pdf-open'
Muis 405 493; Toets 'Robin'; sleep 1; Shot 'pdf-ingevuld'
Click (Id (Main) 'HomeButton'); sleep 2; Shot 'pdf-weg'; Toets '{ESC}'; sleep 2; Say "nog op: $(Address)"
if ((Address) -notlike '*proef.pdf') { Open 'C:\doc\proef.pdf'; sleep 5; Muis 405 493; Toets 'Robin' }
Muis 405 493; Toets '^s'; Bewaar 'Pdf bewaren' 'C:\doc\ingevuld.pdf'; Say "bewaard: $(Test-Path C:\doc\ingevuld.pdf) naam erin: $((Tekst C:\doc\ingevuld.pdf) -match 'Robin') origineel gelijk: $((Get-Item C:\doc\proef.pdf).Length -eq $pdf.Length) adres: $(Address) status: $(Status)"
Muis 405 493; Toets ' twee'; Toets '^s'; sleep 3; Say "tweede keer zonder vragen: $((Tekst C:\doc\ingevuld.pdf) -match 'Robin twee')"
Muis 763 163; sleep 5; Muis 520 600; Toets '^s'; sleep 3; Say "na draaien: $(Status)"; Shot 'pdf-gedraaid'
Say '== pdf van het web'
Go 'http://localhost:8503/kalender.pdf'; sleep 6; $k = Id (Main) 'DocEdit'; Say "knop: $($k.Current.Name)"; Shot 'pdf-web'; Click $k; sleep 7; Say "adres: $(Address) status: $(Status) tabbladen: $(Tabs)"; Shot 'pdf-web2'
Say '== tabblad sluiten met wijziging'
Muis 405 493; Toets 'x'; sleep 1; $n = Tabs; (Id (Main) 'AddressBox').SetFocus(); Toets '^w'; $v = DWin 'Niet bewaard' 8; Say "vraagt: $([bool]$v)"; if ($v) { MuisOp (Nm $v 'No'); sleep 2; Say "blijft open: $((Tabs) -eq $n)"; (Id (Main) 'AddressBox').SetFocus(); Toets '^w'; MuisOp (Nm (DWin 'Niet bewaard' 8) 'Yes'); sleep 2; Say "dicht: $((Tabs) -eq $n - 1)" }

Say '== LibreOffice'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
function Docx($pad, $tekst) { $tmp = "$pad.tmp"; Remove-Item $tmp -ErrorAction SilentlyContinue; $z = [IO.Compression.ZipFile]::Open($tmp, 'Create'); foreach ($f in @{ '[Content_Types].xml' = '<?xml version="1.0"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>'; '_rels/.rels' = '<?xml version="1.0"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="r1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>'; 'word/document.xml' = "<?xml version=`"1.0`"?><w:document xmlns:w=`"http://schemas.openxmlformats.org/wordprocessingml/2006/main`"><w:body><w:p><w:r><w:t>$tekst</w:t></w:r></w:p></w:body></w:document>" }.GetEnumerator()) { $e = $z.CreateEntry($f.Key).Open(); $by = [Text.Encoding]::UTF8.GetBytes($f.Value); $e.Write($by,0,$by.Length); $e.Close() }; $z.Dispose(); Move-Item $tmp $pad -Force }
Docx 'C:\doc\brief.docx' 'Brief van FreeW3'
Open 'C:\doc\brief.docx'; sleep 4; Say "zonder LibreOffice: $(Status)"; Shot 'lo-nodig'
$klok = [Diagnostics.Stopwatch]::StartNew(); Click (Id (Main) 'LibreOfficeAdd'); sleep 8; Say "bezig: $((Id (Main) 'LibreOfficeState').Current.Name)"; Shot 'lo-bezig'
for ($i=0; $i -lt 300; $i++) { $s = (Id (Main) 'LibreOfficeState').Current.Name; if ($s -match 'Toegevoegd|lukte|Gestopt') { break }; sleep 3 }; Say "resultaat na $([int]$klok.Elapsed.TotalSeconds) s: $s"
Say "op schijf: $([int]((Get-ChildItem "$data\onderdelen" -Recurse -File | Measure-Object Length -Sum).Sum/1MB)) MB; losse resten: $((Get-ChildItem "$data\onderdelen").Name -join ', ')"
Open 'C:\doc\brief.docx'; for ($i=0; $i -lt 60; $i++) { sleep 2; if ((Status) -notmatch 'omzetten') { break } }; sleep 5; Say "brief: $(Address) | $(Status) | balk: $((Id (Main) 'DocEdit').Current.Name)"; Shot 'lo-brief'
Click (Id (Main) 'DocEdit'); sleep 30; Shot 'lo-bewerken'; Say "soffice draait: $(@(Get-Process soffice.bin -ErrorAction SilentlyContinue).Count)"; Get-Process soffice, soffice.bin -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 2
Docx 'C:\doc\brief.docx' 'Aangepaste brief'; sleep 20; Shot 'lo-vernieuwd'; Say "na bewaren: $(Status)"

Say '== certificaat, zoals eID'
$ca = New-SelfSignedCertificate -Type Custom -KeyUsage CertSign, DigitalSignature -Subject 'CN=Proef CA' -CertStoreLocation Cert:\LocalMachine\My -TextExtension '2.5.29.19={text}ca=1&pathlength=2'; Export-Certificate $ca C:\doc\ca.cer | Out-Null; Import-Certificate C:\doc\ca.cer -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
$site = New-SelfSignedCertificate -DnsName 'localhost' -CertStoreLocation Cert:\LocalMachine\My; Export-Certificate $site C:\doc\site.cer | Out-Null; Import-Certificate C:\doc\site.cer -CertStoreLocation Cert:\LocalMachine\Root | Out-Null; $kaart = New-SelfSignedCertificate -Signer $ca -Type Custom -Subject 'CN=Robin (Authentication)' -KeyUsage DigitalSignature -CertStoreLocation Cert:\CurrentUser\My -TextExtension '2.5.29.37={text}1.3.6.1.5.5.7.3.2'
(netsh http add sslcert ipport=0.0.0.0:8543 certhash=$($site.Thumbprint) appid='{D7B5D6A4-3C20-4D9A-AF12-61DCA0E3A782}' clientcertnegotiation=enable) | ? { $_ } | % { Say "   $_" }
$tls = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('https://localhost:8543/'); $l.Start(); while ($true) { $c = $l.GetContext(); $k = $c.Request.GetClientCertificate(); $b = [Text.Encoding]::UTF8.GetBytes("<title>kaart: $($k.Subject)</title><h1>$($k.Subject)</h1>"); $c.Response.ContentType='text/html'; $c.Response.OutputStream.Write($b,0,$b.Length); $c.Response.Close() } }; sleep 3
Go 'https://localhost:8543/'; sleep 6; Muis 500 300; Toets 'thisisunsafe'; sleep 5; Shot 'eid-keuze'; Toets '{ENTER}'; sleep 5; Shot 'eid-na'; Say "titel: $((Main).FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::TabItem))) | % { $_.Current.Name }) | $(Status)"

Say '== extensie die met een programma op de pc praat, zoals BeIDConnect'
Weg; $x = 'C:\doc\ext'; New-Item -ItemType Directory -Force $x | Out-Null
[IO.File]::WriteAllText("$x\manifest.json", '{"manifest_version":3,"name":"Proef","version":"1","permissions":["nativeMessaging"],"host_permissions":["http://localhost/*"],"background":{"service_worker":"b.js"}}', $enc)
[IO.File]::WriteAllText("$x\b.js", 'const s=t=>fetch("http://localhost:8503/ext?"+encodeURIComponent(t));s("start "+chrome.runtime.id);try{chrome.runtime.sendNativeMessage("be.proef.host",{vraag:1},a=>s(chrome.runtime.lastError?"fout "+chrome.runtime.lastError.message:"antwoord "+JSON.stringify(a)))}catch(e){s("uitzondering "+e)}', $enc)
@'
$in=[Console]::OpenStandardInput();$l=New-Object byte[] 4;[void]$in.Read($l,0,4);$n=[BitConverter]::ToInt32($l,0);$b=New-Object byte[] $n;[void]$in.Read($b,0,$n)
$o=[Text.Encoding]::UTF8.GetBytes('{"kaart":"gevonden"}');$u=[Console]::OpenStandardOutput();$u.Write([BitConverter]::GetBytes($o.Length),0,4);$u.Write($o,0,$o.Length);$u.Flush();Start-Sleep 2
'@ | Set-Content C:\doc\host.ps1
"@echo off`r`npowershell -NoProfile -ExecutionPolicy Bypass -File C:\doc\host.ps1" | Set-Content C:\doc\host.bat -Encoding ascii
function Proef($id) { [IO.File]::WriteAllText('C:\doc\host.json', '{"name":"be.proef.host","description":"x","path":"C:\\doc\\host.bat","type":"stdio","allowed_origins":["chrome-extension://' + $id + '/"]}', $enc); foreach ($r in 'Microsoft\Edge','Google\Chrome','Chromium') { New-Item "HKCU:\Software\$r\NativeMessagingHosts\be.proef.host" -Force -Value 'C:\doc\host.json' | Out-Null } }
foreach ($ronde in 1, 2) { Remove-Item C:\doc\ext.txt -ErrorAction SilentlyContinue; Zet '{"AutoUpdateEngine":false,"SettingsVersion":12,"FilterLists":[],"HomePage":"http://localhost:8503/thuis","Extensions":[{"Id":"proef","Name":"Proef","Folder":"C:\\doc\\ext","Page":null,"Enabled":true}]}'; $p = Start-Process $exe -PassThru; sleep 18; $r = (Get-Content C:\doc\ext.txt -ErrorAction SilentlyContinue | % { [Uri]::UnescapeDataString($_) }) -join ' ; '; Say "ronde ${ronde}: $r"; if ($r -match 'start ([a-p]{32})') { Proef $Matches[1] }; $p.Kill(); sleep 3 }
Get-ChildItem Cert:\CurrentUser\My, Cert:\LocalMachine\My, Cert:\LocalMachine\Root | ? { $_.Issuer -eq 'CN=Proef CA' } | Remove-Item
Say 'logboek:'; (Logs) -split "`r?`n" | ? { $_ -match 'Onderdeel|FOUT' } | % { Say "  $_" }
Stop-Job $srv, $tls
exit 0

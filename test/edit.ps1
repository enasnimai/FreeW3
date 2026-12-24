# Past verzoeken aan in strikte modus en controleert op een lokale server wat er echt aankomt.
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


$th = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize'; Set-ItemProperty $th AppsUseLightTheme 0 -Type DWord; Set-ItemProperty $th SystemUsesLightTheme 0 -Type DWord
$log = "$env:TEMP\echo.log"; $srv = "$env:TEMP\echo.ps1"
@'
param($log)
$l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8123/'); $l.Start()
$page = @"
<html><head><meta charset=utf-8><title>proef</title></head><body><h1>proef</h1><form id=f method=post action='/form/orig'><input name=naam value=jan><input name=password value=geheim></form><pre id=o></pre><script>
(async()=>{ const o=document.getElementById('o'), J={'Content-Type':'application/json','X-Orig':'a','X-Weg':'w'}; const go=async(u,i)=>{try{const r=await fetch(u,i); o.textContent+=await r.text()+'\n'}catch(e){o.textContent+=u+' '+e+'\n'}};
await go('/api/alles',{method:'POST',headers:J,body:JSON.stringify({bedrag:10,password:'geheim'})});
await go('/api/body',{method:'POST',headers:J,body:JSON.stringify({bedrag:10})});
await go('/api/gelijk',{method:'POST',headers:J,body:JSON.stringify({bedrag:10})});
await go('/api/get?a=1',{headers:J});
const fd=new FormData(); fd.append('veld','waarde'); fd.append('foto',new Blob([new Uint8Array([255,216,1])]),'f.bin'); await go('/api/upload',{method:'POST',body:fd});
await go('/api/groot',{method:'POST',body:new Uint8Array(3000000).fill(255)});
await go('/api/bestand',{method:'POST',body:new Uint8Array([255,216,255,0,1])});
document.getElementById('f').submit(); })();</script></body></html>
"@
while ($true) { $c = $l.GetContext(); $q = $c.Request; $ms = New-Object IO.MemoryStream; $q.InputStream.CopyTo($ms); $b = $ms.ToArray()
 $t = if ($b.Length -gt 0 -and $b[0] -eq 255) { if ($b.Length -gt 99) { "groot $($b.Length) som=$(($b | measure -Sum).Sum)" } else { [BitConverter]::ToString($b) } } else { [Text.Encoding]::UTF8.GetString($b) }
 $line = "$($q.HttpMethod) $($q.RawUrl) | orig=$($q.Headers['X-Orig']) weg=$($q.Headers['X-Weg']) nieuw=$($q.Headers['X-Nieuw']) ua=$($q.Headers['User-Agent'].Substring(0,12)) type=$($q.ContentType) len=$($q.ContentLength64) | $t"
 [IO.File]::AppendAllText($log, "$line`n"); $r = $c.Response
 if ($q.RawUrl -like '/page*') { $o = [Text.Encoding]::UTF8.GetBytes($page); $r.ContentType = 'text/html' } else { $o = [Text.Encoding]::UTF8.GetBytes("ok $line"); $r.ContentType = 'text/plain' }
 $r.OutputStream.Write($o, 0, $o.Length); $r.Close() }
'@ | Set-Content $srv -Encoding UTF8
$s = Start-Process powershell "-NoProfile -ExecutionPolicy Bypass -File $srv -log $log" -PassThru -WindowStyle Hidden; sleep 4
Remove-Item "$data\settings.json" -ErrorAction SilentlyContinue
$p = Start-Process $exe -PassThru; sleep 40; Say "start: $(Status)"
function Val($w, $id, $v) { $x = (Id $w $id).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern); if ($PSBoundParameters.ContainsKey('v')) { $x.SetValue($v) } else { $x.Current.Value } }
function Dialog { $c = New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, 'Verzoek beoordelen'); $A::RootElement.FindFirst($T::Descendants, $c) }
Click (Id (Main) 'StrictModeButton'); sleep 1; Click (Id (Main) 'StepButton'); sleep 1; Go 'http://localhost:8123/page?x=orig'
$shot = $false
for ($n = 0; $n -lt 90; $n++) {
  $d = Dialog; if (-not $d) { sleep -m 500; continue }
  $u = Val $d 'UrlBox'; $m = Val $d 'MethodBox'; Say "venster: $m $u | $((Val $d 'BodyBox') -replace '\s+',' ')"
  if ($u -match '/page\?x=orig|/api/alles|/api/body|/api/get|/form/orig|/api/bestand') {
    (Id $d 'EditBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep -m 400
    Say "  bewerken: $(Val $d 'UrlBox') | $((Val $d 'BodyBox') -replace '\s+',' ')"; $h = Val $d 'HeadersBox'
    if ($u -match 'page') { Val $d 'UrlBox' 'http://localhost:8123/page?x=AANGEPAST'; Val $d 'HeadersBox' (($h -replace 'User-Agent: .*', 'User-Agent: TestAgent1.0') + "`r`nX-Nieuw: ja") }
    if ($u -match 'alles') { Val $d 'HeadersBox' 'fout'; Click (Nm $d 'Toestaan'); sleep -m 500; Say "  foutmelding: $((Id $d 'ErrorText').Current.Name)"
      Val $d 'UrlBox' 'http://localhost:8123/api/ANDERS'; Val $d 'MethodBox' 'PUT'; Val $d 'HeadersBox' ((($h -replace '(?i)X-Orig: a', 'X-Orig: b') -replace '(?im)^X-Weg:.*$', '') + "`r`nX-Nieuw: ja"); Val $d 'BodyBox' '{"bedrag":99999,"password":"véél langer dan het origineel"}'; Shot 'aanpassen' }
    if ($u -match 'body') { Val $d 'BodyBox' '{}' }
    if ($u -match 'get') { Val $d 'MethodBox' 'POST'; Val $d 'BodyBox' 'nu met inhoud' }
    if ($u -match 'form') { Val $d 'BodyBox' 'naam=piet&password=nieuw&extra=1' }
  }
  Click (Nm $d 'Toestaan'); sleep -m 900
  if ((Test-Path $log) -and (Select-String -Path $log -Pattern '/form/' -Quiet)) { break }
}
sleep 3; Shot 'na'; Pro $true; (Id (Main) 'NetworkButton').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); sleep 3; Shot 'netdonker'; [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); sleep 1; Set-ItemProperty $th AppsUseLightTheme 1 -Type DWord; Add-Type 'using System;using System.Runtime.InteropServices;public class B{[DllImport("user32.dll",CharSet=CharSet.Unicode)]public static extern IntPtr SendMessageTimeout(IntPtr h,uint m,IntPtr w,string l,uint f,uint t,out IntPtr r);}'; $r=[IntPtr]::Zero; [void][B]::SendMessageTimeout([IntPtr]0xffff,0x1A,[IntPtr]::Zero,'ImmersiveColorSet',2,3000,[ref]$r); sleep 3; Shot 'wissel'; foreach ($i in (Id (Main) 'TrafficList').FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition)) { if ($i.Current.Name -match 'DIAG|EDITED|ERROR') { Say "LOG $($i.Current.Name)" } }; Get-Content $log -Encoding UTF8 | % { Say "SERVER $_" }
$p.Kill(); $s.Kill(); exit 0

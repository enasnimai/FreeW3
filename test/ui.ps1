param([switch]$NetOnly)
# Bedient de geïnstalleerde browser op een echte Windows. Alleen voor een wegwerpmachine (GitHub Actions).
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

Say "scherm $([System.Windows.Forms.SystemInformation]::VirtualScreen)"
Get-NetAdapter | % { Say "adapter $($_.Name) | $($_.InterfaceDescription) | $($_.Status) | $($_.MacAddress) | $($_.InterfaceGuid)" }
if (-not $NetOnly) {
$p = Start-Process $exe -PassThru; sleep 45
Say "== start: draait=$(-not $p.HasExited) status=$(Status) adres=$(Address)"; Say (Buttons); Shot 'start'
if ($env:QUICK) { Pro $true; Click (Id (Main) 'FloatButton'); sleep 3; Shot 'icoon'; $p.Kill(); exit 0 }
Go 'https://example.com/'; sleep 6; Say "== example: $(Status) | $(Address) | $(Buttons)"
Go 'https://www.theverge.com/'; sleep 20; Say "== nieuwssite: $(Status) | $(Buttons)"; Shot 'nieuws'
Click (Id (Main) 'BackButton'); sleep 5; Say "== vorige: $(Address)"
Click (Id (Main) 'ForwardButton'); sleep 5; Say "== volgende: $(Address)"
Click (Id (Main) 'HomeButton'); sleep 6; Say "== home: [$(Address)] $(Status) paneel zichtbaar=$([bool](Id (Main) 'TrafficList'))"; Shot 'home'; Go 'https://example.com/'; sleep 5
Click (Id (Main) 'FavoriteButton'); sleep 1; Click (Id (Main) 'FavoritesButton'); sleep 1; Shot 'favorieten'; [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); sleep 1
Click (Id (Main) 'StrictModeButton'); sleep 1; Say "expert aan: paneel zichtbaar=$([bool](Id (Main) 'TrafficList'))"; $s = Id (Main) 'TrafficSplitter'; $r = $s.Current.BoundingRectangle; Say "splitter voor $r"
Drag ([int]($r.X+3)) ([int]($r.Y+200)) ([int]($r.X+250)) ([int]($r.Y+200)); Say "splitter na $((Id (Main) 'TrafficSplitter').Current.BoundingRectangle)"; Shot 'smal'
Click (Id (Main) 'FloatButton'); sleep 2; $w = Win 'Pro Mode*'; Say "== los: $($w.Current.BoundingRectangle) hoofd=$((Main).Current.BoundingRectangle)"; Shot 'los'
$wp = $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern); $wp.SetWindowVisualState('Maximized'); sleep 1; Say "maximaliseren: $($wp.Current.WindowVisualState) hoofd=$((Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Current.WindowVisualState)"
$wp.SetWindowVisualState('Normal'); sleep 1; Click (Id (Win 'Pro Mode*') 'FloatButton'); sleep 2; Say "== vast: los venster weg=$(-not (Win 'Pro Mode*')) lijst=$([bool](Id (Main) 'TrafficList'))"; Shot 'vast'; Click (Id (Main) 'StrictModeButton'); sleep 1; Say "expert uit: paneel zichtbaar=$([bool](Id (Main) 'TrafficList'))"
Click (Id (Main) 'PrivacyButton'); sleep 15; Say "== privacy uit: $(Status) | $(Buttons)"
Click (Id (Main) 'PrivacyButton'); sleep 15; Say "== privacy aan: $(Status) | $(Buttons)"
Click (Id (Main) 'StrictModeButton'); sleep 1; Click (Id (Main) 'StepButton'); sleep 1; Go 'https://example.com/?strikt'; sleep 4; $c = Nm $A::RootElement 'Toestaan'; Say "== strikt vraagt: $([bool]$c)"; Shot 'strikt'
$n=0; while (($c = Nm $A::RootElement 'Annuleren / blokkeren') -and $n -lt 40) { Click $c; $n++; sleep -m 700 }; Say "vensters: $n"; Click (Id (Main) 'StrictModeButton'); sleep 1
Pro $true; $btn = Id (Main) 'NetworkButton'; $j = Start-Job { }; $btn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); sleep 3; Shot 'netwerk'; [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); sleep 2; Pro $false
Click (Id (Main) 'EngineButton'); sleep 25; Say "== motor: $(Status)"
Click (Id (Main) 'StrictModeButton'); sleep 1; Click (Id (Main) 'FloatButton'); sleep 2; (Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); sleep 4; Say "== gesloten: draait nog=$(-not $p.HasExited)"
Say ((Get-Content "$data\settings.json" -Raw) -replace '\s+', ' ')
$p = Start-Process $exe -PassThru; sleep 15; Say "== herstart: los venster=$([bool](Win 'Pro Mode*'))"; Pro $false; Pro $true; Say "na pro: los venster=$([bool](Win 'Pro Mode*'))"; Pro $false; Say "na pro uit: los venster=$([bool](Win 'Pro Mode*'))"; Shot 'herstart'; $p.Kill()
Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='.NET Runtime'} -MaxEvents 3 -ErrorAction SilentlyContinue | % { Say "CRASH $($_.Message.Substring(0, [Math]::Min(1500, $_.Message.Length)))" }

}
# Netwerk: nooit op de adapter waar de machine zelf op draait.
Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class Loop {
 [StructLayout(LayoutKind.Sequential)] public struct D { public int cb; public Guid g; public int i; public IntPtr r; }
 [DllImport("setupapi.dll",SetLastError=true)] static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid g, IntPtr h);
 [DllImport("setupapi.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool SetupDiCreateDeviceInfoW(IntPtr s,string n,ref Guid g,string d,IntPtr h,int f,ref D o);
 [DllImport("setupapi.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr s,ref D d,int p,byte[] b,int n);
 [DllImport("setupapi.dll",SetLastError=true)] static extern bool SetupDiCallClassInstaller(int f,IntPtr s,ref D d);
 [DllImport("newdev.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool UpdateDriverForPlugAndPlayDevicesW(IntPtr h,string id,string inf,int f,out bool r);
 public static string Add(string inf) { var g=new Guid("4d36e972-e325-11ce-bfc1-08002be10318"); var s=SetupDiCreateDeviceInfoList(ref g,IntPtr.Zero); var d=new D(); d.cb=Marshal.SizeOf(typeof(D));
  if(!SetupDiCreateDeviceInfoW(s,"NET",ref g,null,IntPtr.Zero,1,ref d)) return "1:"+Marshal.GetLastWin32Error(); var b=Encoding.Unicode.GetBytes("*MSLOOP\0\0");
  if(!SetupDiSetDeviceRegistryPropertyW(s,ref d,1,b,b.Length)) return "2:"+Marshal.GetLastWin32Error(); if(!SetupDiCallClassInstaller(0x19,s,ref d)) return "3:"+Marshal.GetLastWin32Error();
  bool r; return UpdateDriverForPlugAndPlayDevicesW(IntPtr.Zero,"*MSLOOP",inf,0,out r) ? "ok" : "4:"+Marshal.GetLastWin32Error(); } }
"@
Say "testadapter: $([Loop]::Add("$env:windir\INF\netloop.inf"))"; sleep 8
$ad = Get-NetAdapter -IncludeHidden | ? InterfaceDescription -like '*KM-TEST*' | select -First 1
if (-not $ad) { Say 'NETWERK geen testadapter'; exit }
$v = Get-NetAdapter | ? Name -like 'vEthernet*' | select -First 1
if ($v) { $b = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes((@{AdapterId=$v.InterfaceGuid;RandomMacAtBoot=$true} | ConvertTo-Json -Compress))); $q = Start-Process $exe "--network-apply $b" -PassThru; sleep 10; Say "ongeschikte adapter geweigerd: $(-not $q.HasExited) taak aangemaakt: $([bool](Get-ItemProperty 'HKLM:\SOFTWARE\TransparentBrowser' -ErrorAction SilentlyContinue).RandomMacAdapter)"; if (-not $q.HasExited) { $q.Kill() } }
$guid = $ad.InterfaceGuid; $orig = $ad.MacAddress
function Net($h) { $h.AdapterId = $guid; $b = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($h | ConvertTo-Json -Compress))); $q = Start-Process $exe "--network-apply $b" -PassThru; if (-not $q.WaitForExit(60000)) { Shot 'netfout'; $t = Nm $A::RootElement 'Netwerkinstellingen niet aangepast'; Say "NETFOUT $(($t.FindAll($T::Descendants,[System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -join ' / ')"; $q.Kill(); return 'hangt' }; $q.ExitCode }
function State { $x = Get-NetAdapter -InterfaceIndex $ad.ifIndex; $i = Get-NetIPAddress -InterfaceIndex $ad.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue; "$($x.Status) mac=$($x.MacAddress) ip=$($i.IPAddress -join ',')/$($i.PrefixLength -join ',') dhcp=$((Get-NetIPInterface -InterfaceIndex $ad.ifIndex -AddressFamily IPv4).Dhcp) dns=$((Get-DnsClientServerAddress -InterfaceIndex $ad.ifIndex -AddressFamily IPv4).ServerAddresses -join ',')" }
Say "NET $($ad.Name): $(State)"
Say "vast: $(Net @{Dhcp=$false;Address='10.77.0.5';Mask='255.255.255.0';Gateway='';AutoDns=$false;Dns1='1.1.1.1';Dns2='9.9.9.9'})"; sleep 3; Say (State)
Say "dhcp: $(Net @{Dhcp=$true;AutoDns=$true})"; sleep 3; Say (State)
Say "mac eigen: $(Net @{Mac=3;MacAddress='02-11-22-33-44-55'})"; sleep 2; Say (State)
Say "mac origineel: $(Net @{Mac=1})"; sleep 2; Say (State)
Say "mac willekeurig + opstarten: $(Net @{Mac=2;RandomMacAtBoot=$true})"; sleep 3; Say (State)
schtasks /Query /TN 'TransparentBrowser\RandomMac' /V /FO LIST | sls 'Task To Run|Run As|Schedule Type|Power Management' | % { Say $_ }
schtasks /Run /TN 'TransparentBrowser\RandomMac' | Out-Null; sleep 25; Say "na opstarttaak: $(State)"
$q = Start-Process $exe '--network-reset' -PassThru -Wait; sleep 5; Say "reset $($q.ExitCode): $(State) origineel=$orig"
schtasks /Query /TN 'TransparentBrowser\RandomMac' 2>&1 | select -First 1 | % { Say "taak: $_" }
exit 0

# AI naar keuze: koppeling met een eigen adres, limiet, geen AI, en de websites.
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
function Slot { DWin 'FreeW3 is locked' 60 }
function Open1($w, $id, $tekst) { Val $w $id $tekst; Click (Id $w 'OpenButton'); sleep 5 }
function Toets($k) { [System.Windows.Forms.SendKeys]::SendWait($k); sleep 1 }
function Inst($id) { Click (Nm (Main) 'Settings'); $w = DWin 'Settings'; (Id $w 'CatAll').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Click (Id $w $id); sleep 2 }
Say '== AI naar keuze'
$log = "$env:TEMP\ai-vragen.txt"; Remove-Item $log -ErrorAction SilentlyContinue
$srv = Start-Job -ArgumentList $log { param($log)
  $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:11434/'); $l.Start()
  while ($true) { $c = $l.GetContext(); $q = $c.Request; $r = $c.Response; $body = (New-Object IO.StreamReader $q.InputStream, ([Text.Encoding]::UTF8)).ReadToEnd()
    Add-Content $log "$($q.HttpMethod) $($q.Url.AbsolutePath) [$($q.Headers['Authorization'])] $(($body -replace '\s+', ' '))"
    if ($q.Url.AbsolutePath -eq '/v1/models') { $t = '{"object":"list","data":[{"id":"proef:8b"},{"id":"alpha:1b"}]}' }
    elseif ($body -match 'GEWEIGERD') { $r.StatusCode = 401; $t = '{"error":{"message":"Wrong key sk-proef-123456"}}' }
    else { if ($body -match 'TRAAG') { Start-Sleep 20 }; $t = '{"choices":[{"message":{"role":"assistant","content":"## Summary\nThis page is an **example**. Points:\n- one\n- two with `code`\n\n```\nping host=example.com\n```\nThat is all."},"finish_reason":"stop"}],"usage":{"prompt_tokens":1000,"completion_tokens":500,"total_tokens":1500}}' }
    $b = [Text.Encoding]::UTF8.GetBytes($t); $r.ContentType = 'application/json'; try { $r.OutputStream.Write($b,0,$b.Length); $r.Close() } catch { } } }
function Vragen { @(Get-Content $log -ErrorAction SilentlyContinue | ? { $_ -like 'POST*' }).Count }
function Keus($e, $like) { $e.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); sleep 1; $i = $e.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | ? { $_.Current.Name -like $like } | select -First 1; if ($i) { $i.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } else { Say "FOUT geen keuze $like" }; sleep -m 500; try { $e.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse() } catch { }; sleep 1 }
function Tekst($id) { $x = Id (Main) $id; if ($x) { $x.Current.Name } }
function Tot($id, $patroon, $n = 30) { for ($i = 0; $i -lt $n; $i++) { if ((Tekst $id) -match $patroon) { break }; sleep 1 }; Tekst $id }
function Zend($wat) { if ($wat) { Val (Main) 'AskBox' $wat; sleep -m 500 }; Click (Id (Main) 'SendButton'); sleep 1; for ($i = 0; $i -lt 30; $i++) { if ((Id (Main) 'SendButton').Current.Name -eq 'Send') { break }; sleep 1 }; sleep 1 }
function Paneel($id) { (Id (Main) $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1 }
Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null
[IO.File]::WriteAllText("$data\settings.json", '{"SettingsVersion":13,"IctBasics":false,"AutoUpdateEngine":false,"AutoUpdateApp":false,"ProMode":true,"PanelTab":"claude","HomePage":"https://example.com/"}', (New-Object Text.UTF8Encoding $false))
$p = Start-Process $exe -PassThru; sleep 25
Say "standaard: $((Id (Main) 'OpenAiButton').Current.Name) | $(Tekst 'AiIntroText')"; Shot 'ai-begin'
Click (Id (Main) 'AiServicesButton'); sleep 3; Say "pagina: $([bool](Id (Main) 'DefaultBox')) koppelingen=$(-not (Id (Main) 'NoLinks'))"
MuisOp (Id (Main) 'AddButton'); sleep 1; Say "zonder slot: $([bool](Dlg 'Set a lock first' 6))"; Vraag 'Set a lock first' '7'; Say "geen formulier: $(-not (Id (Main) 'KeyBox'))"
Inst 'LockSetButton'; $w = DWin 'Lock on FreeW3'; sleep 6; Val $w 'FirstBox' 'paard batterij nietje lamp'; Val $w 'SecondBox' 'paard batterij nietje lamp'; Click (Id $w 'NextButton'); sleep 1; (Id $w 'KeptBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); sleep 1; Click (Id $w 'NextButton'); sleep 8; Say "slot: $(Status)"
Inst 'AiButton'; sleep 2; Click (Id (Main) 'AddButton'); sleep 1; Shot 'ai-formulier'
Keus (Id (Main) 'MakerBox') 'Own address*'; Val (Main) 'OwnAddressBox' 'http://ai.example.com'; Click (Id (Main) 'ModelsButton'); sleep 1; Say "onveilig adres: $(Tekst 'AiPageState')"
Val (Main) 'OwnAddressBox' 'localhost:11434'; Val (Main) 'KeyBox' 'sk-proef-123456'; Click (Id (Main) 'ModelsButton'); Say "lijst: $(Tot 'AiPageState' 'It works|Could|No |not')"
Val (Main) 'ModelBox' 'proef:8b'; Val (Main) 'QuestionsBox' '5'; Val (Main) 'EuroBox' '1,50'; Click (Id (Main) 'SaveButton'); sleep 1; Say "euro zonder prijs: $(Tekst 'AiPageState')"
Val (Main) 'PriceInBox' '2'; Val (Main) 'PriceOutBox' '10'; Shot 'ai-ingevuld'; Click (Id (Main) 'SaveButton'); sleep 2; Say "bewaard: $(Tekst 'AiPageState')"; Say "teller op de kaart: $(Tekst 'AiMeter')"; Shot 'ai-kaart'
Say "sleutel op schijf leesbaar: $([bool](Get-ChildItem $data -Recurse -File -ErrorAction SilentlyContinue | ? { $_.Length -lt 5MB } | ? { try { [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($_.FullName)).Contains('sk-proef-123456') } catch { $false } })) bestand=$(Test-Path "$data\ai.dat")"
Toets '^t'; Go 'https://example.com/'; sleep 8; Paneel 'AiTab'; Click (Id (Main) 'AskPageButton'); sleep 3
Say "klaargezet: $((Val (Main) 'AskBox') -match 'Example Domain') verstuurd=$(Vragen) | $(Status)"; Shot 'ai-klaar'
Zend; Say "antwoord: verstuurd=$(Vragen) code=$(Val (Main) 'AnswerCode') | $(Tekst 'MeterText') | $(Tekst 'AiState')"; Shot 'ai-antwoord'
Zend 'GEWEIGERD'; Say "geweigerd: $(Tekst 'AiState') | $(Tekst 'MeterText') | terug in het vak: $(Val (Main) 'AskBox')"
Zend 'vraag twee'; Say "gesprek gaat mee: $([bool](Get-Content $log | select -Last 1 | sls 'Example Domain.*assistant.*vraag twee')) geweigerde niet: $(-not (Get-Content $log | select -Last 1 | sls 'GEWEIGERD'))"
Val (Main) 'AskBox' 'TRAAG'; Click (Id (Main) 'SendButton'); sleep 3; Say "knop: $((Id (Main) 'SendButton').Current.Name)"; Click (Id (Main) 'SendButton'); sleep 2; Say "gestopt: $(Tekst 'AiState') | $(Tekst 'MeterText')"; sleep 18
Click (Id (Main) 'AskPageButton'); sleep 2; Say "eigen tekst blijft: $(Val (Main) 'AskBox') | $(Tekst 'AiState')"
Zend 'vraag vier'; Say "bij 80: $(Tekst 'AiState')"; Say "nieuw onderwerp gaat los: $(-not (Get-Content $log | select -Last 1 | sls 'vraag twee'))"
Zend 'vraag vijf'; $voor = Vragen; Zend 'vraag zes'; Say "bij 100: extra verstuurd=$((Vragen) - $voor) | $(Tekst 'AiState') | $(Tekst 'MeterText')"; Shot 'ai-op'
Say '== in Basic en in een tabblad'
Click (Id (Main) 'StrictModeButton'); sleep 2; Click (Id (Main) 'StrictModeButton'); sleep 2; Say "paneel houdt het gesprek: $([bool](Id (Main) 'AnswerCode'))"
Say '== geen AI'
Inst 'AiButton'; sleep 2; Keus (Id (Main) 'DefaultBox') 'None'; Say "zonder AI: tab=$([bool](Id (Main) 'AiTab')) pagina=$([bool](Id (Main) 'AskPageButton'))"; Paneel 'TrafficTab'; Say "verkeer: knop=$([bool](Id (Main) 'AskTrafficButton'))"; Shot 'ai-geen'
Say '== na herstart'
[void](Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); for ($i=0; $i -lt 60; $i++) { if (-not (Get-Process FreeW3 -ErrorAction SilentlyContinue)) { break }; sleep 1 }
$p = Start-Process $exe -PassThru; sleep 8; $w = Slot; Open1 $w 'SecretBox' 'paard batterij nietje lamp'; sleep 20; Say "tab weg na herstart: $(-not (Id (Main) 'AiTab'))"
Inst 'AiButton'; sleep 2; Say "teller na herstart: $(Tekst 'AiMeter')"
Click (Id (Main) 'AiRemove'); Vraag 'Remove connection' '6'; sleep 1; Say "verwijderd: bestand=$(Test-Path "$data\ai.dat") | $(Tekst 'AiPageState')"
Say '== de websites, zonder aangemeld te zijn'
foreach ($n in 'Claude','ChatGPT','Gemini','Copilot','Mistral','Grok') { Inst 'AiButton'; sleep 2; Keus (Id (Main) 'DefaultBox') "$n, on its website"; Toets '^t'; Go 'https://example.com/'; sleep 6; Paneel 'AiTab'; Click (Id (Main) 'AskPageButton'); sleep 28; Say "WEB ${n}: $(Status)"; Shot "ai-web-$n" }
Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='.NET Runtime' } -MaxEvents 2 -ErrorAction SilentlyContinue | % { Say "FOUT crash: $($_.Message.Substring(0,[Math]::Min(900,$_.Message.Length)) -replace '\s+',' ')" }
Say "log: $((Get-ChildItem "$data\logs" -ErrorAction SilentlyContinue | % { Get-Content $_.FullName } | sls 'unexpected|problem' | select -First 5) -join ' / ')"
Klaar @('^standaard: Open Claude', 'zonder slot: True', 'geen formulier: True', 'onveilig adres: Use https', '^lijst: It works. Choose one of 2', 'euro zonder prijs: For a limit in euro', '^bewaard: Saved', 'op schijf leesbaar: False bestand=True', '^klaargezet: True verstuurd=0', 'verstuurd=1 code=ping host=example.com \| This month: 1 of 5 questions, about . 0[.,]01', '^geweigerd: The service does not accept this key.*\[key\].*1 of 5.*GEWEIGERD', 'gaat mee: True geweigerde niet: True', '^knop: Stop', '^gestopt: Stopped.*3 of 5', '^eigen tekst blijft: TRAAG', '^bij 80: You have used more', 'nieuw onderwerp gaat los', '^bij 100: extra verstuurd=0.*reached your limit of 5.*5 of 5', 'houdt het gesprek: True', '^zonder AI: tab=False pagina=False', '^verkeer: knop=False', 'weg na herstart: True', '^teller na herstart: This month: 5 of 5', '^verwijderd: bestand=False')

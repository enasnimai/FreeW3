# Voor de test: twee versies met een eigen proefsleutel, 0.97.0 om te installeren en 0.98.0 als update op een server op deze pc.
$ErrorActionPreference = 'Stop'
dotnet tool install --global wix --version 5.0.2
wix extension add --global WixToolset.UI.wixext/5.0.2
$env:FREEW3_PROEF = '1'; $k = powershell -NoProfile -ExecutionPolicy Bypass -Command "`$s = .\tools\sleutel-maken.ps1; `$s.prive; `$s.publiek"
$env:SIGNING_KEY = $k[0]; $publiek = $k[1]
$bewaard = Get-Content TransparentBrowser\update.json -Raw; $wxs = Get-Content installer\Product.wxs -Raw
@{ latest = 'http://localhost:8620/l/'; files = 'http://localhost:8620/f/v{version}/'; key = $publiek } | ConvertTo-Json | Set-Content TransparentBrowser\update.json
New-Item -ItemType Directory -Force update-proef\server\f\v0.98.0 | Out-Null
foreach ($v in '0.97.0','0.98.0') {
  dotnet publish .\TransparentBrowser\TransparentBrowser.csproj -c Release -r win-x64 --self-contained true -p:Version=$v -o ".\update-proef\p$v" | Select-Object -Last 1
  $wxs -replace 'Version="\d+\.\d+\.\d+"', "Version=`"$v`"" | Set-Content installer\Proef.wxs
  wix build .\installer\Proef.wxs -ext WixToolset.UI.wixext -arch x64 -d PublishDir="$PWD\update-proef\p$v" -d IconFile="$PWD\TransparentBrowser\app.ico" -o ".\update-proef\$v.msi"
  if ($LASTEXITCODE) { throw "wix $v" }
}
Move-Item update-proef\0.97.0.msi update-proef\oud.msi
.\tools\onderteken.ps1 -Msi update-proef\0.98.0.msi -Version 0.98.0 -Out update-proef\server\l
Move-Item update-proef\server\l\*.msi update-proef\server\f\v0.98.0\
[IO.File]::WriteAllText("$PWD\TransparentBrowser\update.json", $bewaard)

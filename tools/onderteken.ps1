# Ondertekent een MSI voor het zelf bijwerken. De privesleutel komt uit de omgeving (SIGNING_KEY, PKCS#8 in base64) en komt nergens op schijf.
param([Parameter(Mandatory)][string]$Msi, [Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Out, [string]$PublicKey)
$ErrorActionPreference = 'Stop'
if (-not $PublicKey) { $PublicKey = (Get-Content TransparentBrowser\update.json -Raw | ConvertFrom-Json).key }
$sleutel = [Security.Cryptography.ECDsa]::Create()
$gelezen = 0
$sleutel.ImportPkcs8PrivateKey([Convert]::FromBase64String($env:SIGNING_KEY.Trim()), [ref]$gelezen)
if ([Convert]::ToBase64String($sleutel.ExportSubjectPublicKeyInfo()) -ne $PublicKey) { throw 'De sleutel hoort niet bij de publieke sleutel in TransparentBrowser/update.json.' }
# Wat er in deze versie veranderde, uit CHANGELOG.md.
$regels = Get-Content CHANGELOG.md -Encoding UTF8
$begin = [array]::IndexOf($regels, "## $Version")
$notes = if ($begin -ge 0) { $rest = $regels[($begin + 1)..($regels.Count - 1)]; $eind = 0; while ($eind -lt $rest.Count -and $rest[$eind] -notlike '## *') { $eind++ }; ($rest[0..([Math]::Max(0, $eind - 1))] -join "`n").Trim() } else { '' }
New-Item -ItemType Directory -Force $Out | Out-Null
$naam = "FreeW3-$Version-x64.msi"
Copy-Item $Msi (Join-Path $Out $naam)
$hash = (Get-FileHash (Join-Path $Out $naam) -Algorithm SHA256).Hash.ToLowerInvariant()
$tekst = [ordered]@{ version = $Version; file = $naam; size = (Get-Item (Join-Path $Out $naam)).Length; sha256 = $hash; notes = $notes.Replace('**', '').Replace('`', '') } | ConvertTo-Json
$bytes = [Text.UTF8Encoding]::new($false).GetBytes($tekst)
[IO.File]::WriteAllBytes((Join-Path (Resolve-Path $Out) 'FreeW3-update.json'), $bytes)
[IO.File]::WriteAllText((Join-Path (Resolve-Path $Out) 'FreeW3-update.sig'), [Convert]::ToBase64String($sleutel.SignData($bytes, [Security.Cryptography.HashAlgorithmName]::SHA256)))
[IO.File]::WriteAllText((Join-Path (Get-Location) 'uit-notes.md'), "$notes`n`nDownload **$naam** en open het bestand. Windows kan waarschuwen voor een onbekende uitgever.`n`nSHA-256: ``$hash```n")
"Ondertekend: $naam $hash"

param(
    [Parameter(Mandatory=$true)][string]$Archive,
    [Parameter(Mandatory=$true)][string]$Version,
    [Parameter(Mandatory=$true)][string]$Build,
    [Parameter(Mandatory=$true)][string]$Repository
)
$ErrorActionPreference='Stop'
if ($Repository -notmatch '^[\w.-]+/[\w.-]+$' -or $Version -notmatch '^\d+\.\d+\.\d+$' -or $Build -notmatch '^\d+\.\d+$') { throw 'Invalid release metadata' }
$file=Get-Item -LiteralPath $Archive
if ($file.Name -cne "MabiSense-v$Version-win-x64.zip") { throw 'Unexpected archive name' }
$sha=(Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash.ToLowerInvariant()
if ((Get-Content -Raw -LiteralPath "$Archive.sha256").Trim() -cne "$sha  $($file.Name)") { throw 'Checksum mismatch' }
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$site=Join-Path $root '.dev-verify/site'
New-Item -ItemType Directory -Path $site -Force | Out-Null
$url="https://github.com/$Repository"
$tag="v$Version-build.$Build"
$asset="$url/releases/download/$tag/$($file.Name)"
$size=($file.Length/1MB).ToString('0.0',[cultureinfo]::InvariantCulture)
$date=[DateTime]::UtcNow.AddHours(9).ToString('yyyy.MM.dd')
$values=@{REPO=$url; ZIP=$asset; VERSION=$Version; BUILD=$Build; SIZE=$size; DATE=$date; HASH=$sha}
$html=Get-Content -LiteralPath "$root/site/index.html" -Encoding UTF8 -Raw
foreach($key in $values.Keys) { $html=$html.Replace("@$key@",$values[$key]) }
if ($html -match '@[A-Z]+@' -or !$html.Contains($asset)) { throw 'Incomplete download page' }
$utf8=[Text.UTF8Encoding]::new($false)
[IO.File]::WriteAllText("$site/index.html",$html,$utf8)
Copy-Item -LiteralPath "$root/recovered/source/assets/MabiSense.png" -Destination "$site/icon.png"
Copy-Item -LiteralPath "$root/site/sky.svg" -Destination "$site/sky.svg"
Copy-Item -LiteralPath "$root/site/compass.svg" -Destination "$site/compass.svg"
$notes=@"
**Windows x64 · $size MiB · $date**

[$($file.Name)]($asset) · [SHA-256]($asset.sha256)

ZIP 전체를 풀고 MabiSense.exe를 실행하세요. 기본 알람음 6종과 .NET 런타임이 포함되어 있습니다.
업데이트할 때는 트레이에서 기존 앱을 종료한 뒤 새 폴더에 압축을 풀어 주세요.

[설치 안내](https://$($Repository.Replace('/','.github.io/'))/#start)
"@
[IO.File]::WriteAllText("$root/.dev-verify/notes.md",$notes,$utf8)

param(
    [Parameter(Mandatory=$true)][string]$Archive,
    [switch]$Trial
)
$ErrorActionPreference='Stop'
$file=Get-Item -LiteralPath $Archive
if ($file.Name -cnotmatch '^MabiSense-v(\d+\.\d+\.\d+)-win-x64\.zip$') { throw 'Unexpected archive' }
$version=$Matches[1]
$build="$env:GITHUB_RUN_NUMBER.$env:GITHUB_RUN_ATTEMPT"
$hash=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
if ($Trial) {
    $key=[Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256)
    $public=$key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)
    [IO.File]::WriteAllBytes((Join-Path $file.DirectoryName 'trial.pub'),$public)
} else {
    if ($env:GITHUB_REF -ne 'refs/heads/main' -or !$env:MABISENSE_UPDATE_KEY) { throw 'Missing production signing configuration' }
    $key=[Security.Cryptography.CngKey]::Import(
        [Convert]::FromBase64String($env:MABISENSE_UPDATE_KEY),
        [Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob)
}
$signer=[Security.Cryptography.ECDsaCng]::new($key)
try {
    $payload=[Text.Encoding]::ASCII.GetBytes("MabiSense-win-x64|$version|$build|$($file.Length)|$hash")
    $signature=$signer.SignData($payload,[Security.Cryptography.HashAlgorithmName]::SHA256)
    $json=[ordered]@{Version=$version;Build=$build;Size=$file.Length;Sha256=$hash;Signature=[Convert]::ToBase64String($signature)} | ConvertTo-Json -Compress
    [IO.File]::WriteAllText((Join-Path $file.DirectoryName 'update.json'),$json,[Text.UTF8Encoding]::new($false))
} finally {
    $signer.Dispose()
    $key.Dispose()
}

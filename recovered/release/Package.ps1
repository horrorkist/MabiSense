# All OGGs are embedded. Preserve the v0.16.0 installer file list for older clients.
param(
    [Parameter(Mandatory=$true)][string] $Executable,
    [Parameter(Mandatory=$true)][string] $Checks,
    [string] $OutputDirectory,
    [switch] $Preview
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$exe=Get-Item -LiteralPath $Executable
$check=(Get-Item -LiteralPath $Checks).FullName
& $check --dark-panels
if($LASTEXITCODE -ne 0){throw 'Detection checks failed'}
$version=$exe.VersionInfo.ProductVersion
if($exe.Name -ne 'MabiSense.exe' -or $version -notmatch '^\d+\.\d+\.\d+$'){throw 'Not a versioned MabiSense executable'}
if(!$OutputDirectory){$OutputDirectory=Join-Path $root 'artifacts'}
$appName='MabiSense'
$channel=''
$update='자동 업데이트는 기본으로 켜져 있습니다. 게임 중에는 다운로드가 끝나면 창 하단에서 마비센스만 재시작할 수 있습니다.'
if($Preview){
    $build="$env:GITHUB_RUN_NUMBER.$env:GITHUB_RUN_ATTEMPT"
    if($build -notmatch '^[1-9]\d*\.[1-9]\d*$'){throw 'Missing preview build number'}
    $appName='MabiSense-Preview'
    $channel=" Preview · 빌드 $build"
    $update='정식 버전을 트레이에서 종료하고 별도 폴더에서 실행하세요. 프리뷰는 1분마다 업데이트를 확인합니다. 게임 중에는 다른 창으로 전환하면 마비센스만 자동으로 재시작합니다.'
}
$base="$appName-v$version-win-x64"
$archiveName=if($Preview){"$base-build.$build.zip"}else{"$base.zip"}
$folder=Join-Path $root ('.dev-verify/dist-'+[Guid]::NewGuid().ToString('N'))
$dist=Join-Path $folder $base
$notices=Join-Path $dist 'Notices'
$zip=Join-Path $folder $archiveName
$dest=Join-Path $OutputDirectory $archiveName
if((Test-Path -LiteralPath $dest) -or (Test-Path -LiteralPath "$dest.sha256")){throw "Release already exists: $dest"}
New-Item -ItemType Directory -Path $notices -Force | Out-Null
Copy-Item -LiteralPath $exe.FullName -Destination $dist
Copy-Item -LiteralPath "$root/recovered/source/THIRD-PARTY-NOTICES.txt" -Destination $notices
$assets=Get-Content "$root/recovered/source/obj/project.assets.json" -Encoding UTF8 -Raw | ConvertFrom-Json
$packages=$assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1
function Get-PackageVersion([string]$package){
    $framework=$assets.project.frameworks.PSObject.Properties.Value | Select-Object -First 1
    $ref=$framework.downloadDependencies | Where-Object { $_.name -eq $package }
    if(!$ref){throw "No restored version for $package"}
    $ref.version.Split(',')[0].TrimStart('[')
}
$runtimeVersion=Get-PackageVersion 'Microsoft.NETCore.App.Runtime.win-x64'
$desktopVersion=Get-PackageVersion 'Microsoft.WindowsDesktop.App.Runtime.win-x64'
$sdkVersion=Get-PackageVersion 'Microsoft.Windows.SDK.NET.Ref'
$runtime=Join-Path $packages "Microsoft.NETCore.App.Runtime.win-x64/$runtimeVersion"
$desktop=Join-Path $packages "Microsoft.WindowsDesktop.App.Runtime.win-x64/$desktopVersion"
Copy-Item -LiteralPath "$runtime/LICENSE.TXT" -Destination "$notices/DOTNET-LICENSE.txt"
Copy-Item -LiteralPath "$runtime/THIRD-PARTY-NOTICES.TXT" -Destination "$notices/DOTNET-THIRD-PARTY-NOTICES.txt"
Copy-Item -LiteralPath "$desktop/LICENSE" -Destination "$notices/WINDOWSDESKTOP-LICENSE.txt"
$guide=Get-Content -LiteralPath "$PSScriptRoot/README.ko.txt" -Encoding UTF8 -Raw
$guide=$guide.Replace('@CHANNEL@',$channel).Replace('@UPDATE@',$update).Replace('@PROFILE@',$appName)
$guide.Replace('@VERSION@',$version).Replace('@RUNTIME@',$runtimeVersion).Replace('@DESKTOP@',$desktopVersion).Replace('@SDK@',$sdkVersion) | Set-Content -LiteralPath "$dist/README.txt" -Encoding UTF8

$catalog=Import-Csv "$root/DBM_Alerts/all-sounds.csv" -Encoding UTF8
if($catalog.Count -ne 144 -or ($catalog.file | Sort-Object -Unique).Count -ne $catalog.Count){throw 'Incomplete or duplicate sound catalog'}
$loose=@('AddOns/BigWigs/Alarm.ogg','AddOns/BigWigs/Info.ogg','AddOns/BigWigs/Long.ogg','AddOns/BigWigs/Alert.ogg','AddOns/NSRT/Debuff.ogg','AddOns/NSRT/Charge.ogg')
$credits=foreach($entry in $catalog){
    $file=$entry.file
    $src=Join-Path $root "DBM_Alerts/$file"
    if((Get-FileHash -LiteralPath $src).Hash -ne $entry.sha256){throw "Incorrect audio: $file"}
    if($loose -ccontains $file){
        $destFile=Join-Path $dist "DBM_Alerts/$file"
        New-Item -ItemType Directory -Path (Split-Path -Parent $destFile) -Force | Out-Null
        Copy-Item -LiteralPath $src -Destination $destFile
    }
    "$file   $($entry.source)   $($entry.also)"
}
$credits | Set-Content -LiteralPath "$notices/AUDIO-SOURCES.txt" -Encoding UTF8
$licenses=Get-ChildItem -LiteralPath "$root/DBM_Alerts" -File -Recurse | Where-Object { $_.Extension -eq '.txt' -or $_.Name -eq 'LICENSE' }
foreach($license in ($licenses | Sort-Object FullName)){
    $heading=$license.FullName.Substring("$root/DBM_Alerts/".Length).Replace('\','/')
    "`n--- $heading ---`n"+(Get-Content -LiteralPath $license.FullName -Raw -Encoding UTF8) | Add-Content -LiteralPath "$notices/AUDIO-SOURCES.txt" -Encoding UTF8
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($dist,$zip,[IO.Compression.CompressionLevel]::Optimal,$true)
$proof=Join-Path $folder 'verification'
[IO.Compression.ZipFile]::ExtractToDirectory($zip,$proof)
$unpacked=Join-Path $proof $base
$files=Get-ChildItem -LiteralPath $unpacked -File -Recurse -Force
if($files.Count -ne (7+$loose.Count)){throw 'Unexpected file count'}
foreach($f in $files){
    $rel=$f.FullName.Substring($unpacked.Length+1)
    if((Get-FileHash -LiteralPath $f.FullName).Hash -ne (Get-FileHash -LiteralPath (Join-Path $dist $rel)).Hash){throw $rel}
}
$catalog | ForEach-Object { "$($_.sha256)  $($_.file)" } | Set-Content -LiteralPath "$folder/audio.sha256" -Encoding UTF8
& $check --release-sounds $unpacked "$folder/audio.sha256"
if($LASTEXITCODE -ne 0){throw 'Audio check failed'}
$process=Start-Process -FilePath "$unpacked/MabiSense.exe" -WorkingDirectory $unpacked -WindowStyle Hidden -ArgumentList '--check-ui' -Wait -PassThru
if($process.ExitCode -ne 0){throw 'UI check failed'}
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
[IO.File]::Copy($zip,$dest,$false)
$hash=(Get-FileHash -LiteralPath $zip).Hash.ToLowerInvariant()
if((Get-FileHash -LiteralPath $dest).Hash -ne $hash){throw 'Archive hash mismatch'}
"$hash  $archiveName" | Set-Content -LiteralPath "$dest.sha256" -Encoding ASCII
Write-Output $dest
Write-Output $hash

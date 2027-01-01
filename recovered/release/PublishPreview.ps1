# Run after Checks.exe has verified the signed manifest and installed this ZIP.
param([Parameter(Mandatory=$true)][string]$Archive)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
if($env:GITHUB_REPOSITORY -ne 'horrorkist/MabiSense' -or $env:GITHUB_REF -cne 'refs/heads/preview'){
    throw 'Only the preview branch can publish Preview'
}
$tag='preview-latest'
$repo="repos/$env:GITHUB_REPOSITORY"
$zip=Get-Item -LiteralPath $Archive
$feed=Join-Path $zip.DirectoryName 'update.json'
$info=Get-Content -LiteralPath $feed -Raw | ConvertFrom-Json
$build="$env:GITHUB_RUN_NUMBER.$env:GITHUB_RUN_ATTEMPT"
if($info.Build -cne $build -or $zip.Name -cne "MabiSense-Preview-v$($info.Version)-win-x64-build.$build.zip" -or
   $info.Sha256 -ne (Get-FileHash -LiteralPath $zip.FullName).Hash){
    throw 'Preview archive and update manifest disagree'
}
$title="MabiSense Preview v$($info.Version) · 빌드 $build"
$url="https://github.com/$env:GITHUB_REPOSITORY/releases/download/$tag/$($zip.Name)"
$notes=@"
[프리뷰 ZIP 다운로드]($url)

정식 버전을 트레이에서 종료하고 새 폴더에 압축을 풀어 MabiSense.exe를 실행하세요.
프리뷰는 처음 실행할 때 정식 버전의 프로필을 복사하고 이후에는 별도로 저장합니다.
1분마다 새 빌드를 확인합니다. 게임 중에 업데이트가 준비되면 다른 창으로 전환할 때 마비센스만 자동으로 재시작합니다.

[변경 내용](https://github.com/$env:GITHUB_REPOSITORY/commit/$env:GITHUB_SHA)
"@

$head=gh api "$repo/git/ref/heads/preview" --jq .object.sha
if($head -ne $env:GITHUB_SHA){
    Write-Output 'A newer commit is on preview. Skipping stale release.'
    return
}
$release=Invoke-RestMethod "https://api.github.com/$repo/releases/tags/$tag" -Headers @{
    Authorization="Bearer $env:GH_TOKEN"
} -SkipHttpErrorCheck -StatusCodeVariable status
if($status -eq 404){
    gh release create $tag $zip.FullName "$Archive.sha256" $feed --target $env:GITHUB_SHA --prerelease --latest=false --title $title --notes $notes
} else {
    if($status -ne 200 -or $release.tag_name -cne $tag -or !$release.prerelease -or $release.draft -or $release.immutable){
        throw 'Expected a mutable Preview prerelease'
    }
    # Keep the last signed build available for clients that cached its manifest.
    $previous=$null
    if($release.assets.name -ccontains 'update.json'){
        $backup=Join-Path $env:RUNNER_TEMP 'previous/update.json'
        gh release download $tag --pattern update.json --dir (Split-Path -Parent $backup)
        $old=Get-Content -LiteralPath $backup -Raw | ConvertFrom-Json
        if([version]$old.Version -gt [version]$info.Version -or
           ($old.Version -eq $info.Version -and [version]$old.Build -ge [version]$build)){
            throw 'Refusing to roll back the Preview feed'
        }
        $previous="MabiSense-Preview-v$($old.Version)-win-x64-build.$($old.Build).zip"
    }

    # A build-specific ZIP must be downloadable before the shared feed changes.
    gh release upload $tag $zip.FullName "$Archive.sha256"
    gh api --method PATCH "$repo/git/refs/tags/$tag" -f "sha=$env:GITHUB_SHA" -F force=true --silent
    try {
        gh release upload $tag $feed --clobber
    } catch {
        # --clobber removes the previous asset before uploading the replacement.
        if($previous){ gh release upload $tag $backup --clobber }
        throw
    }
    gh release edit $tag --prerelease --latest=false --title $title --notes $notes
    foreach($name in $release.assets.name){
        if($name -cmatch '^MabiSense-Preview-v\d+\.\d+\.\d+-win-x64-build\.\d+\.\d+\.zip(?:\.sha256)?$' -and
           $name -notin @($previous,"$previous.sha256")){
            gh release delete-asset $tag $name --yes
        }
    }
}
$published=gh api "$repo/releases/tags/$tag" | ConvertFrom-Json
$latest=gh api "$repo/releases/latest" --jq .tag_name
$binary=$published.assets | Where-Object name -CEQ $zip.Name
$manifest=$published.assets | Where-Object name -CEQ 'update.json'
if($latest -eq $tag -or $published.tag_name -cne $tag -or !$published.prerelease -or
   $binary.digest -ne "sha256:$($info.Sha256)" -or $manifest.digest -ne "sha256:$((Get-FileHash -LiteralPath $feed).Hash)"){
    throw 'Preview publication check failed'
}
"[Download $title]($url)" >> $env:GITHUB_STEP_SUMMARY

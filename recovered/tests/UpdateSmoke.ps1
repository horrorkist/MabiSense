# End-to-end smoke test on a disposable Windows runner, with an isolated older
# build. Preview uses the real verification key and a loopback feed.
param([Parameter(Mandatory=$true)][string]$Archive,[string]$PreviousSource='recovered/source',[switch]$Preview)
$ErrorActionPreference='Stop'
if($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows'){throw 'Requires a GitHub-hosted Windows runner'}
$artifacts=Split-Path -Parent $Archive
if(!$Preview){$public=[Convert]::ToBase64String([IO.File]::ReadAllBytes("$artifacts/trial.pub"))}
$manifest=Get-Content "$artifacts/update.json" -Raw | ConvertFrom-Json
$work=Join-Path $env:RUNNER_TEMP ('ms-upgrade-'+[Guid]::NewGuid().ToString('N'))
$source="$work/recovered/source"
$install=Join-Path $work 'portable install'
$www="$work/fixture"
$tag=if($Preview){'preview-latest'}else{"v$($manifest.Version)-build.$($manifest.Build)"}
$feed=if($Preview){"download/$tag"}else{'latest/download'}
New-Item -ItemType Directory -Path $source,"$work/design","$www/$feed","$www/download/$tag" -Force | Out-Null
Copy-Item "$artifacts/update.json" "$www/$feed/"
Copy-Item $Archive "$www/download/$tag/"
Copy-Item design/boss-hp-presets.json "$work/design/"
Copy-Item DBM_Alerts "$work/DBM_Alerts" -Recurse
Get-ChildItem $PreviousSource | Where-Object { $_.Name -notin 'bin','obj' } | Copy-Item -Recurse -Destination $source
$client="$source/GameOverlayCapture/Services/UpdateRelease.cs"
$code=[IO.File]::ReadAllText($client).Replace('https://github.com/horrorkist/MabiSense/releases/','http://127.0.0.1:18670/')
if(!$Preview){$code=$code -replace 'private const string PublicKey="[^"]+";',('private const string PublicKey="'+$public+'";')}
[IO.File]::WriteAllText($client,$code)
if($Preview){
    # Shorten the poll interval in the disposable client only. Its first check
    # will see a missing manifest. The second must succeed without user input.
    $service="$source/GameOverlayCapture/Services/UpdateService.cs"
    $code=[IO.File]::ReadAllText($service).Replace('Interval=TimeSpan.FromMinutes(1)','Interval=TimeSpan.FromSeconds(5)')
    [IO.File]::WriteAllText($service,$code)
}
$env:GITHUB_RUN_NUMBER='0'
dotnet publish "$source/GameOverlayCapture.csproj" -c Release -r win-x64 --self-contained true "-p:MabiSensePreview=$($Preview.IsPresent)" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o $install
if($LASTEXITCODE -ne 0){throw 'Fixture build failed'}
$exe="$install\MabiSense.exe"
$expected=(Get-FileHash .dev-verify/publish/MabiSense.exe).Hash
if((Get-FileHash $exe).Hash -eq $expected){throw 'Missing previous build'}
$server=Start-Process python -ArgumentList '-u','-m','http.server','18670','--bind','127.0.0.1' -WindowStyle Hidden -WorkingDirectory $www -PassThru -RedirectStandardError "$work/http.log"
try {
    Invoke-WebRequest "http://127.0.0.1:18670/$feed/update.json" -MaximumRetryCount 3 -RetryIntervalSec 1 | Out-Null
    if($Preview){Remove-Item -LiteralPath "$www/$feed/update.json"}
    $old=Start-Process $exe -ArgumentList '--minimized' -WindowStyle Hidden -PassThru -WorkingDirectory $install
    if($Preview){
        for($attempt=0;$attempt -lt 100;$attempt++){
            if(Select-String -Path "$work/http.log" -Pattern 'update.json HTTP/.*" 404' -Quiet){break}
            Start-Sleep -Milliseconds 200
        }
        if($attempt -eq 100){throw 'Initial Preview request not observed'}
        Copy-Item "$artifacts/update.json" "$www/$feed/"
    }
    if(!$old.WaitForExit(50000)){throw 'Old application did not hand off'}
    for($i=0;$i -lt 60;$i++){
        Start-Sleep -Milliseconds 500
        $new=Get-Process -Name MabiSense -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe -and $_.Id -ne $old.Id }
        if($new -and (Get-FileHash $exe).Hash -eq $expected -and !(Get-ChildItem $install -Directory -Filter '.mabisense-update-*')){
            Write-Output 'PASS background download, same-version build update, helper handoff, restart and cleanup'
            return
        }
    }
    throw 'Updated build did not restart cleanly'
} finally {
    Get-Content "$work/http.log"
    Get-ChildItem $install -Force | Select-Object Name,Length
    if(!$server.HasExited){$server.Kill()}
    Get-Process -Name MabiSense -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($install+'\') } | Stop-Process -Force
}

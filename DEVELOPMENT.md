# MabiSense 개발 안내

현재 배포 버전은 v0.8이다. 작업 폴더의 이름에는 초기 버전명이 남아 있다. [알람 설정 및 정렬](README_v0.8.md), [영역 지정](README_v0.7.md), [프로필 사용법](README_v0.6.md)을 참고한다.

## 작업 위치

- `recovered/source/GameOverlayCapture.csproj`는 Windows x64 WPF 앱이다. 소스와 XAML, 매니페스트, 아이콘을 함께 유지한다.
- `recovered/tests/Checks.csproj`는 Windows 화면 캡처, 오버레이, 연결과 설정 저장을 검사한다. 사용자 세션의 바탕 화면에서 실행한다. 실행 위치에 `check-*` 폴더를 생성한다.
- `recovered/preview`에는 영역 지정과 아이콘 시안, 예시 이미지, 별도 미리보기 프로젝트가 있다.
- 제품명과 실행 파일 이름은 MabiSense다. 기존 프로젝트 경로와 네임스페이스, 프로필 경로는 호환성을 위해 그대로 사용한다. 아이콘의 원본은 `recovered/preview/Artwork.cs`의 `Logo`다. 빌드한 `CapturePreview.exe --icons`를 빈 작업 폴더에서 실행하면 10개 크기의 ICO, 512px PNG, 비교용 시트를 생성한다. ICO와 PNG는 `recovered/source/assets`에 넣고 앱을 다시 빌드한다.
- [전투 알림 계획](design/DBM-alert-plan.md)과 [보스 체력 규칙](design/boss-hp-plan.md)은 자동 감지 설계 초안이다. v0.8에서 던전별 설정과 미리듣기만 구현했다. 쿨타임 타이머 및 그리드 정렬은 제외한다.
- 알람 설정은 기존 프로필의 `Alerts`에 저장한다. 음원 키는 내장 신호음, 사용자 폴더, 실행 파일 옆 비교 음원 폴더에서 조회한다. 내보낸 프로필에는 파일이 포함되지 않는다. 재생 라이브러리 고지는 [THIRD-PARTY-NOTICES](recovered/source/THIRD-PARTY-NOTICES.txt)에 있다.
- [알림 시뮬레이터](design/boss-hp-preview.html)와 [알림음 비교](DBM_Alerts/index.html)는 폴더 구조를 유지한 채 브라우저로 연다. DBM_Alerts는 비공개 개발용 비교 자료다. 배포본에 자동으로 포함하지 않는다.

## Windows 빌드

프로젝트는 .NET 8 Windows와 C# 14를 사용한다. .NET 10 SDK와 Windows 대상 참조 팩이 필요하다. 아래 명령은 프로젝트 최상위에서 PowerShell로 실행한다. 첫 복원 시 NuGet 연결이 필요할 수 있다.

```powershell
$dotnet = if (Test-Path '.\analysis_tools\dotnet\dotnet.exe') {
    $env:DOTNET_ROOT = (Resolve-Path '.\analysis_tools\dotnet').Path
    Join-Path $env:DOTNET_ROOT 'dotnet.exe'
} else { 'dotnet' }
& $dotnet build .\recovered\source\GameOverlayCapture.csproj -c Release -r win-x64 --self-contained true
& $dotnet build .\recovered\preview\CapturePreview.csproj -c Release -r win-x64 --self-contained true
Push-Location .\recovered\tests
try {
    & $dotnet build .\Checks.csproj -c Release -r win-x64 --self-contained true
    if ($LASTEXITCODE -eq 0) { & '.\bin\Release\net8.0-windows10.0.19041.0\win-x64\Checks.exe' }
} finally { Pop-Location }
```

Windows 이외의 환경에서는 설계 자료와 브라우저 시안을 확인할 수 있다. WPF 교차 빌드에는 `-p:EnableWindowsTargeting=true` 옵션과 참조 팩이 필요하며 실제 캡처 및 창 동작은 Windows에서 검사한다.

### 단일 실행 파일 만들기

```powershell
& $dotnet publish .\recovered\source\GameOverlayCapture.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o .\publish
& .\publish\MabiSense.exe --check-ui
```

`--check-ui`는 사용자 프로필을 열지 않고 창 제목, 아이콘, 전투 알람 탭, 기본 신호음과 Windows 캡처 API를 확인한다.

## 개발용 압축본

SDK와 빌드 출력, 과거 배포 파일, 사용자 프로필, 게임 클라이언트 추출 자료는 제외한다. 압축을 푼 뒤 최상위에서 아래 명령으로 포함 파일을 검증한다. 경로는 압축 해제 위치를 기준으로 한다.

```powershell
Import-Csv .\SHA256.csv | ForEach-Object {
    if ((Get-FileHash -LiteralPath $_.Path -Algorithm SHA256).Hash -ne $_.SHA256) { throw $_.Path }
}
```

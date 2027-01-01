# MabiSense 개발 안내

현재 개발 버전은 v0.16.2이다. 작업 폴더의 이름에는 초기 버전명이 남아 있다. [보스 체력 감지와 자동 추천](README_v0.9.md), [알람 설정 및 정렬](README_v0.8.md), [영역 지정](README_v0.7.md), [프로필 사용법](README_v0.6.md)을 참고한다.

## 자동 배포

`main`에 푸시하면 [Publish MabiSense](https://github.com/horrorkist/MabiSense/actions/workflows/release.yml)가 Windows에서 x64 실행 파일을 빌드하고 음원, UI, 압축 파일을 검사한다. 검사에 통과한 최신 커밋으로 GitHub Releases에 ZIP과 SHA-256 파일을 올리고 [다운로드 페이지](https://horrorkist.github.io/MabiSense/)를 갱신한다. Actions에서 같은 워크플로를 수동으로 실행할 수도 있다.

릴리스 태그는 실행 파일 버전과 실행 번호, 시도 횟수로 자동 생성된다. 패키지 구성은 `recovered/release/Package.ps1`에서, 페이지와 릴리스 안내는 `site/`와 `recovered/release/RenderPage.ps1`에서 관리한다. 공개 저장소이므로 개인 프로필, 원본 스크린샷, 인증 정보는 커밋하지 않는다.

## 앱 자동 업데이트

- v0.16.0부터 정식 단일 파일 빌드는 시작할 때 GitHub Releases의 `latest/download/update.json`을 읽는다. 버전이 같아도 빌드 번호와 재시도 횟수가 더 크면 업데이트한다. 설정에서 끄면 프로필 폴더에 `auto-update.disabled`가 생긴다.
- `SignUpdate.ps1`은 GitHub Actions의 `MABISENSE_UPDATE_KEY`로 버전, 빌드, 파일 크기와 ZIP 해시에 서명한다. `UpdateRelease.cs`에 검증용 공개 키가 있다. 기존 앱은 다른 키로 서명한 배포본을 거부하므로 키를 교체할 때는 기존 키로 먼저 새 공개 키를 지원하는 버전을 배포한다.
- 설치 폴더에 쓰기 권한이 필요하다. v0.16.2부터 게임 중 자동 다운로드가 끝나면 창 하단, 설정, 트레이 메뉴에서 마비센스만 재시작할 수 있다. 선택하지 않으면 게임 종료까지 기다린다. 수동 업데이트 확인은 이번 설치에만 적용되며, 편집 및 저장이 끝나지 않으면 설치를 보류한다.
- 별도 프로세스가 마비센스의 종료를 기다린 뒤 배포 파일만 교체한다. 시작 실패 시 백업을 복구하고 복구하지 못한 백업은 `.mabisense-update-*` 폴더에 남긴다.
- 배포 전 `Checks.exe --check-updates <ZIP> production`에서 실제 서명, 파일 교체와 실패 복구를 검사한다. 시험용 Windows 러너에서는 `SignUpdate.ps1 -Trial`과 `--check-updates <ZIP> trial`로 일회용 키를 사용한 뒤 `UpdateSmoke.ps1 -Archive <ZIP>`으로 이전 빌드에서 자동 재시작까지 확인할 수 있다.

## 알람 감지 영역 자동 탐색

- 전하 면역(1215)은 적용 직후부터 깜빡인다. 적용·해제 판정은 1.4초 안에 두 번 확인한 아이콘을 같은 효과로 추적한다. 어두운 즐겨찾기 아이콘은 같은 행의 초 표시를 함께 확인한다. `Checks.exe --dark-panels`로 깜빡임, 재적용, 가림, 타이머와 토글 판정을 검사한다.

- 브리 레흐 3·4관은 기본 글꼴에서 보스 이름과 회한 두 글자를 대조하고, 다른 크기에서는 OCR 결과의 구분 기호를 처리한다. `Checks.exe --muir-frame <204248 PNG 경로>`로 81.41% 화면의 자동 탐색과 추적, 3관에서 4관으로의 전환을 확인한다.

- 개인 버프 목록은 24px 행 간격과 즐겨찾기 구분선의 추가 간격 10px을 사용한다. 아이콘이 깜빡여도 아래 행을 계속 탐색한다. 같은 위치의 자동 감지 영역은 더 작은 높이가 800ms 동안 유지될 때만 줄인다. 확장과 전체 가림은 즉시 반영하고 이동한 목록은 두 프레임에서 재확인한다.

- BossCapture.ReadHudAsync는 하나의 게임 창 프레임을 공유한다. 수동 체력 영역이 없거나 창 크기가 다르면 BossBarDetector.Discover가 수평 경계가 이어진 곳을 찾고, 기존 판독기로 이름과 체력을 검증한다. 확인된 체력바 위에서 디버프를 읽는다.
- EffectScan.Locate는 탐색한 버프, 파티, 투아림 위치를 두 프레임에서 확인한다. HudSearch는 확인된 위치부터 검사하고 목록이 사라지면 미확인 상태를 전달한다. 전체 재탐색 간격은 체력 1초, 버프 1.4초, 투아림 1.6초, 파티 2초다. 위치를 잃은 직후에는 즉시 탐색한다.
- AlertSettings.Live는 현재 창에 대한 편집 안내와 알림 배치용이다. 자동 탐색 결과를 사용자 프로필에 저장하지 않는다. 직접 지정한 영역은 원래 크기로 돌아오면 다시 사용한다.
- `Checks.exe --effect-frame <PNG 경로>`는 기존 3장에 대한 전체 화면 판독을 검증한다. 204842 화면으로 가림, 위치 이동, 창 테두리, 수동 지정 우선순위와 직렬화도 검사한다.

## 파티원 버프와 가림 판정

- 파티원별로 일반 배치와 체크 표시 때문에 20px 밀린 배치를 모두 읽는다. 아이콘 내부 12×12px를 가로줄별로 밝기 보정해 대조하고 일부만 어두워진 경우에는 깜빡임으로 세지 않는다. `Checks.exe --party-frame <PNG 경로>`는 204248과 211503 화면에서 4인 파티의 음악과 미적용 현황을 확인한다.

- 파티원 감지를 켜면 기존 캡처 프레임에서 PartyScan이 좌측 상단의 파티 제목과 체력 표시를 찾는다. 직접 지정한 영역은 좌측 상단 기준 픽셀 좌표를 사용한다. 16px 아이콘과 18px 간격, 한국어 제목을 기준으로 한다.
- 파티원 체력바는 이름 아래의 100×3px 영역에서 판독한다. 검은 줄과 불확실한 줄은 알림 추적에서 제외하며 다시 살아나면 이전 깜빡임 기록을 넘기지 않는다. --effect-frame은 원본과 검은 줄을 합성한 메모리 복사본을 각각 확인한다.
- PartyWindow는 편집 미리보기와 실제 게임에서 같은 표시 요소와 좌표 계산을 사용한다. DisplaySettings.Party에 별도 저장하며 HudWindow와 NoticePresenter가 미적용 디버프와 파티 현황의 수명과 창 배치를 관리한다.
- PartyTracker는 순번과 이름의 픽셀 특징으로 파티원을 구분한다. 행 전체가 사라지면 깜빡임 근거를 버린다. 처음부터 없는 음악은 1.5초간 확인한 뒤 PartyNeed로 현황에만 표시한다. 음악 아이콘이 3.2초 안에 두 번 깜빡일 때만 PartyAlert를 생성한다. PartyChecks에 모의 상황, --effect-frame에 첨부 화면 검사가 있다.
- EffectScan은 기본 크기 전환형 버프의 직전 행에 다른 아이콘이 들어왔는지, 목록 경계가 사라졌는지, 중간 행만 비었는지 확인한다. 가림으로 판단하면 미확인 상태로 전달한다. --dark-panels에서 가림과 실제 해제를 구분해 검사한다.

## 화면 배치 편집

[설계안](design/notice-layout-plan.md)과 [초기 시안](design/notice-layout-lab.html)을 참고한다. 제품에서는 LayoutEditorWindow가 프로필 복사본으로 화면을 구성하고 적용 시 검증한다. GameProfile.Display가 비어 있으면 기존 배치를 유지한다. Display.Items가 비어 있고 Overrides만 있는 경우에는 해당 규칙에만 사용자 스타일을 적용한다. 전투는 단계 ID와 체력, 효과는 EffectRule.Id로 재생 설정을 찾는다. Routes는 기본 표시 그룹에서 다른 그룹으로 옮긴 규칙만 기록한다.

- NoticePresenter와 편집기의 순차 재생은 NoticeEntry에서 표시 순서, 상한, 교체, 재배치를 공유한다. 편집기는 다음 도착과 만료 중 더 이른 시점에만 타이머를 깨우고 남은 요소의 애니메이션을 유지한다.
- 미적용 디버프는 EffectTracker의 3회 연속 부재 판정을 사용한다. 정체를 확인할 수 없는 보스나 가려진 영역은 미적용으로 간주하지 않는다. 표시 목록은 등록 순서를 따르고 기존 알림의 개수 제한과 별개다.
- TuairimGauge는 직접 지정한 영역이나 HudDiscovery가 화살표 버튼 아래에서 찾은 영역에서 %와 숫자의 획을 검사한다. 7픽셀 간격의 숫자를 읽어 200ms 주기로 TuairimThreshold 이상, 100% 미만을 두 번 연속 확인하면 알린다. 100% 도달 시 해당 주기의 사전 알림을 마감하고 기준 미만이 3회 연속 확인된 후 다시 허용한다. 미판독은 충전 초기화로 보지 않는다. DisplaySettings.Missing과 Boost는 기존 고정 카드 모드에서도 따로 저장한다.
- 자동 알림은 프레임을 가져올 때와 출력할 때 모두 대상 창이 활성화되어 있어야 한다. TargetWindowService.IsActive는 설정 창 활성화도 허용하므로 알람은 NoticePresenter.IsForeground에서 HWND를 직접 비교한다. 포커스를 잃으면 진행 중인 자동 알림과 소리를 중단하되 패턴 통과와 버프 상태 기록을 유지한다.
- AlertChannels는 전투, 버프, 디버프, 파티원, 투아림마다 독립된 출력을 사용한다. 버프와 디버프는 각각 재생 간격을 250ms로 제한한다. 오디오 출력 장치가 있는 환경에서 전체 회귀 검사 시 무음 WAV로 동시 재생을 확인한다.
- DisplayGeometry는 물리 픽셀 사각형과 DIP 간격을 사용한다. CaptureLayout의 타일 계산은 가상 화면, DWM 썸네일과 그룹 분리에서 공유한다. 캡처 소스와 표시 위치는 별도로 유지한다.
- `Checks.exe --display`로 새 편집기, 적용과 되돌리기, 표시 그룹, 개별 예외, 좌표, 만료 시간 제약과 화면 알림을 검사할 수 있다. 전체 테스트에도 포함된다.

## 작업 위치

- `recovered/source/GameOverlayCapture.csproj`는 Windows x64 WPF 앱이다. 소스와 XAML, 매니페스트, 아이콘을 함께 유지한다.
- `recovered/tests/Checks.csproj`는 Windows 화면 캡처, 오버레이, 연결과 설정 저장을 검사한다. 사용자 세션의 바탕 화면에서 실행한다. 실행 위치에 `check-*` 폴더를 생성한다.
- Windows SDK 대상은 22000이며 최소 실행 버전은 19041이다. `WindowSnapshot`과 `BossCapture`는 세션마다 `CaptureSession.StartAsync`를 사용한다. 빌드 20348 이상에서는 최초 캡처 시 UI 스레드에서 [테두리 없는 캡처 권한](https://learn.microsoft.com/uwp/api/windows.graphics.capture.graphicscaptureaccess.requestaccessasync)을 요청한다. 최초 결과를 공유하고 허용된 경우에만 테두리를 끈다. 거부 또는 미지원 시 기본 방식으로 캡처한다.
- `BossBarDetector`는 마비노기 체력바 테두리를 찾아 왼쪽 이름과 오른쪽 수치 영역을 제안한다. `BossHudDigits`는 기본 크기의 숫자와 소수점, 퍼센트 기호가 모두 일치할 때만 체력을 읽는다. 다른 글꼴이나 배율에서는 Windows OCR을 사용한다. 이름의 흰 획은 3.5배와 4배에서 차례로 확인한다. `BossAreaFinder`가 실시간 감지와 같은 판독 방식으로 퍼센트를 확인한다. 테두리를 찾지 못하면 기존 문자 탐색으로 이어진다. `Checks.exe --ocr`에서 디버프 줄과 이동 가능한 버프 창이 함께 보이는 합성 장면을 검사한다.
- `recovered/preview`에는 영역 지정과 아이콘 시안, 예시 이미지, 별도 미리보기 프로젝트가 있다.
- 제품명과 실행 파일 이름은 MabiSense다. 기존 프로젝트 경로와 네임스페이스는 호환성을 위해 그대로 사용한다. 아이콘의 원본은 `recovered/preview/Artwork.cs`의 `Logo`다. 빌드한 `CapturePreview.exe --icons`를 빈 작업 폴더에서 실행하면 10개 크기의 ICO, 512px PNG, 비교용 시트를 생성한다. ICO와 PNG는 `recovered/source/assets`에 넣고 앱을 다시 빌드한다.
- [보스 체력 규칙](design/boss-hp-plan.md)의 `design/boss-hp-presets.json`을 빌드 시 포함한다. 파일을 수정했으면 다시 빌드한다. `BossCapture`가 선택한 HWND에서 이름과 체력을 따로 판독한다. 이름 영역이 없는 프로필에서는 체력 좌표와 겹치는 같은 줄의 체력바에서 이름을 찾는다. `HpGuard`는 같은 보스의 체력이 40%p 이상 급감할 때 다음 판독으로 확인한다. `Encounter`는 600ms 이내에 같은 보스와 단계에서 연속으로 읽은 두 수치 중 큰 값으로 구간 통과를 확정한다. 이미 확정된 최저 체력을 단계별로 보관하고 `BossPattern.TriggerHp`를 통과 표시와 알림에 함께 사용한다. `ReentryDetector`는 체력 표시가 3초 이상 사라진 뒤 처음 돌아온 값이 100%일 때 해당 단계의 기록을 초기화한다. 프로필이 바뀌면 기존 캡처를 취소한다. 활성화된 체력 또는 아이콘 감지에 필요한 영역이 준비되면 공통 캡처를 유지한다. `BossRoute`는 인식한 보스 이름과 탈라 가흐의 수동 난이도로 현재 단계를 결정한다. 글렌 베르나는 중간 공상 0% 후 양수, 10% 이하에서 60% 이상으로 바뀌는 경우, 또는 중간 90% 기준 통과 후 3초 이상 사라진 체력바가 5%p 이상 높게 돌아오는 경우 본전으로 전환한다. 겨울의 찬탈자 이름은 본전으로 바로 연결한다. 보스 이름은 공백 제거와 NFC 정규화 후 같은 음절 수의 등록명과 비교한다. 음절마다 초성·중성·종성의 차이를 합산한다. 받침 없음도 한 칸으로 두고 한글 외 문자의 교체는 허용하지 않는다. 전체 이름에서 허용하는 자모 차이는 음절 수를 3으로 나눈 몫으로 최대 두 개이며, 가장 가까운 이름이 하나일 때만 채택한다. 탈라 가흐는 왼쪽 목록의 일반·어려움 버튼으로 난이도를 설정한다. `PatternAlert`는 프로필의 `Patterns`에 단계 ID와 기준 체력으로 구분해 저장한다. 소리가 null이면 던전 기본음을 사용하고 `silent`면 화면만 표시한다. 꺼진 패턴도 통과로 기록하되 알림 대상에서 제외한다. 수동으로 둘러보는 설정 화면과 감지된 단계는 별도로 관리한다.
- [내 버프와 보스 디버프](README_v0.10.md)는 별도 상단 탭에서 설정한다. `EffectPanel`과 `AlertPanel`은 같은 `SoundCatalog`와 전체 음량을 사용하며 `BossCapture`의 프레임을 공유한다. 내 버프만 켜면 보스 이름 및 체력 OCR을 생략한다. `EffectRegion`은 드래그한 영역 주변의 반투명 경계를 찾고 `EffectScan`은 목록 안에서 등록된 아이콘을 찾는다. 연속 2회 검출하면 적용, 연속 3회 미검출이면 해제로 판정한다. 첫 상태는 알리지 않는다. 보스 디버프는 인식된 보스와 체력이 유효할 때만 판정한다.
- `assets/conditions.tsv`와 `assets/conditions/*.png`를 내장한다. `image`는 같은 그림을 공유하는 ID 중 대표 파일의 번호다. `timing`은 효과별 권장 알림 조건이다. `keywords`에는 스킬 이름과 줄임말을 넣는다. 원본 주소는 `THIRD-PARTY-NOTICES.txt`에 있다. 등록 후에는 직접 캡처와 같은 형식으로 프로필에 저장한다. 일반 크기의 보스 디버프 줄에서는 16픽셀 원본과 24·32픽셀 확대본을 비교한다.
- 내 버프 등록과 검색은 `SameEffect`에서 그림과 게임 이름을 함께 확인한다. 그림이 겹치는 경우 `BuffLabelReader`는 선택하지 않은 후보도 대조해 같은 줄에 있는 이름을 확인한다. 기본 크기에서 `BuffGlyphs`가 글자 획과 간격을 대조하고, 결과가 명확하지 않으면 한국어 OCR을 시도한다. 타이머는 일치하는 줄에서만 읽고 불확실한 판독은 보류한다. 이름이 없는 보스 디버프는 그림만 비교한다.
- 내 버프는 `EffectGroup.SelectedRules`에서 공통 버프와 선택한 아르카나를 필터링한다. 목록, 상태 집계, 캡처 모두 이 범위를 사용한다. `SelectedArcanas`가 없을 때만 v0.11.1 기본값을 이전한다. v0.12.0의 배열 형식은 유지하되 마지막 유효한 선택 하나만 읽는다. 빈 배열은 아르카나 선택 해제다. 런타임은 단일 값인 `SelectedArcana`를 사용한다. 카탈로그의 아르카나 분류에는 최고 랭크 참고 시간 또는 효과 유형을 함께 기록한다. 마지막 칸의 `legacy`는 이전에 아르카나로 잘못 분류했던 항목을 가리킨다.
- `EffectGroup.DefaultsAdded`는 기본 목록을 한 번 추가했는지 저장한다. `EffectCatalog`에서 지정한 순서대로 이름과 그림 중복을 제외하고 현재 설정에 추가한다. `DefaultRevision`이 0인 기존 디버프 목록에는 누락된 불협화음을 보완한다. 버전 2로 이전할 때 매달린 남자와 불협화음 중 기존 기본 설정과 일치하는 항목만 한 번 끈다. 버전 3에서는 카트 물풍선의 방어/보호 감소(598)만 한 번 추가한다. 이동 속도 감소(594)는 검색으로 추가할 수 있다. 저장 후 삭제한 항목은 다시 추가하지 않는다. 표준 16픽셀 버프의 만료 판정은 공통 테두리 후보를 프레임당 한 번 찾아 공유한다.
- `EffectTime`은 감지된 아이콘의 위치를 기준으로 버프 행 오른쪽 끝이나 보스 아이콘 바로 아래의 숫자와 단위를 비교한다. `EffectTracker`는 28~30초 구간에서 같은 값 또는 1초 감소를 연속 확인하면 한 번 알린다. 같은 보스의 UI가 돌아오면 아직 알리지 않은 디버프는 남은 시간이 30초 이하여도 두 번 연속 확인해 한 번 알린다. 30초 초과 두 번, 미검출 세 번 또는 보스 변경 시 복귀 판정을 종료하고 다음 만료에 다시 알릴 수 있다. 보스 아이콘 아래의 흰색 숫자는 초로, M이 붙은 숫자는 분으로 읽는다. 분 단위 표시나 빈 칸에서 초를 추정하지 않는다.
- `Checks.exe --effects`로 테스트 창에서 효과 추가, 이동, 해제, 목록 가림, 보스 전환, 양방향 토글 및 흰색 30 및 빨간 30s 모의 만료 알림을 검사한다. 전체 검사에도 포함된다. `Checks.exe --effect-frame <경로>`는 개발 중 제공된 세 원본 화면 전용이며, 해당 이미지는 저장소에 포함하지 않는다.
- `Library.ThemeColor`는 대표 색상의 RGB 값을 저장한다. `InterfacePalette`는 마비노기 설정 화면에서 읽은 14개 견본을 표시 순서로 관리한다. 글자와 배경에 쓰는 보조색은 MabiSense에 맞춰 따로 조합하며, WPF 동적 리소스로 열린 창에 반영한다. 설정이 없거나 잘못된 색이면 아이보리로 시작한다.
- `ProfileService.UserDirectory`는 첫 실행 시 `%APPDATA%\GameOverlayCapture`의 설정과 음원을 `%APPDATA%\MabiSense`로 복사한다. 새 폴더의 기존 프로필이 우선이다.
- 휠은 한 칸에 한 줄로 고정하고 저장된 `WheelLines` 값은 무시한다. `PointerScroll`은 목록의 항목 단위 이동과 일반 스크롤 영역의 줄 단위 이동을 구분한다. 기존 `AutoSwitch` 값은 무시하고, 프로필의 게임 경로는 체력 감지 창을 다시 찾는 데 사용한다.
- 프로필의 `Alerts`에 저장한 `library/` 경로는 실행 파일 옆 `DBM_Alerts`에서 먼저 찾고 없으면 같은 경로의 내장 음원을 사용한다. `local/`은 사용자 폴더의 개인 음원이다. 프로필을 내보낼 때 개인 음원은 포함되지 않는다.
- [알림 시뮬레이터](design/boss-hp-preview.html)와 [알림음 비교](DBM_Alerts/index.html)는 폴더 구조를 유지한 채 브라우저로 연다. 배포본에는 `DBM_Alerts/all-sounds.csv`의 OGG 144개가 내장된다. v0.16.0 자동 업데이트와 호환되도록 BigWigs의 Alarm, Info, Long, Alert와 NSRT의 Debuff, Charge는 별도 파일로도 유지한다.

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
    if ($LASTEXITCODE -eq 0) { & '.\bin\Release\net8.0-windows10.0.22000.0\win-x64\Checks.exe' }
} finally { Pop-Location }
```

Windows 이외의 환경에서는 설계 자료와 브라우저 시안을 확인할 수 있다. WPF 교차 빌드에는 `-p:EnableWindowsTargeting=true` 옵션과 참조 팩이 필요하며 실제 캡처 및 창 동작은 Windows에서 검사한다.

### 단일 실행 파일 만들기

```powershell
& $dotnet publish .\recovered\source\GameOverlayCapture.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o .\publish
& .\publish\MabiSense.exe --check-ui
```

`--check-ui`는 사용자 프로필을 열지 않고 창 제목, 아이콘, 전투 알람 탭, 기본 신호음, 보스 패턴 리소스, 경고 창과 Windows 캡처 API를 확인한다. `recovered/tests`에서 `Checks.exe --ocr`를 실행하면 보스 전용 검사를 진행한다. OCR을 사용할 수 있는 Windows 사용자 세션에서 합성 이미지와 테스트 창을 사용한다. 실제 게임 클라이언트의 인식률은 별도로 측정해야 한다.

### 음원 포함 배포본

단일 파일 게시와 Checks의 Release 빌드를 마친 뒤 프로젝트 루트에서 실행한다. 음원 144개의 SHA-256과 디코딩 결과, 압축을 푼 앱의 UI 및 safenow 재생 경로를 확인하고 artifacts에 ZIP과 체크섬을 생성한다. 음원 출처와 사용 조건은 ZIP의 `Notices/AUDIO-SOURCES.txt`에 모은다. 같은 버전의 배포본이 있으면 다른 출력 폴더를 지정한다.

```powershell
.\recovered\release\Package.ps1 -Executable .\publish\MabiSense.exe -Checks .\recovered\tests\bin\Release\net8.0-windows10.0.22000.0\win-x64\Checks.exe
```

로컬에 원본 스크린샷이 있으면 `Checks.exe --winter-frame <PNG 경로>`로 3818×1998 화면의 찬탈자 이름과 체력 0.00% 판독, 본전 연결을 검사한다. 스크린샷과 개인 프로필은 패키지에 넣지 않는다.

## 개발용 압축본

SDK와 빌드 출력, 과거 배포 파일, 사용자 프로필, 게임 클라이언트 추출 자료는 제외한다. 압축을 푼 뒤 최상위에서 아래 명령으로 포함 파일을 검증한다. 경로는 압축 해제 위치를 기준으로 한다.

```powershell
Import-Csv .\SHA256.csv | ForEach-Object {
    if ((Get-FileHash -LiteralPath $_.Path -Algorithm SHA256).Hash -ne $_.SHA256) { throw $_.Path }
}
```

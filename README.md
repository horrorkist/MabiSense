# MabiSense

![MabiSense 아이콘과 로고](recovered/preview/icons.png)

Windows 게임 창의 일부를 별도 오버레이로 표시하는 WPF 앱입니다. 상단 **버프·디버프** 탭에서 내 버프 134개와 보스 디버프 후보 52개를 검색해 등록할 수 있습니다. 효과별로 만료 30초 전, 적용 시, 해제 시, 적용·해제 시 중 하나를 선택합니다. 마비노기 보스 이름과 체력을 함께 읽고 감지한 보스에 맞춰 던전과 관문을 전환합니다. 보스별로 각 패턴의 알람 여부와 소리, 화면 안내 문구를 설정할 수 있습니다. 체력 영역은 프로필의 모든 던전에서 공유합니다. 원하는 던전의 알람을 켜 두면 연결된 게임 창에서 체력을 감지하고, 남은 체력이 패턴 기준에 0.1%p를 더한 값 이하로 2회 연속 확인될 때 행동 안내와 알람음을 출력합니다.

## 시작하기

v0.12.2에서는 [내 버프](recovered/preview/default-buffs.png)에 공통 버프 14개만 먼저 표시됩니다. 왼쪽 [사용 아르카나](recovered/preview/arcana-mage.png)에서 하나를 고르거나 **선택 안 함**으로 두세요. 공통 버프를 끄면 선택한 아르카나의 효과만 감지합니다. [보스 디버프](recovered/preview/default-debuffs.png)에는 기본 효과 9개가 있습니다. 매달린 남자와 불협화음은 처음에 꺼져 있습니다. 기본 알람음은 NSRT의 Debuff입니다.

v0.11.0에서는 [만료 알림](recovered/preview/expiry-notice.png)에 필요한 시간을 버프 목록 오른쪽과 보스 디버프 아이콘 아래에서 읽습니다. [마나실드 설정](recovered/preview/toggle-settings.png)은 켜짐과 꺼짐을 모두 알리는 것이 기본값입니다.

v0.10.3부터 전투 알람과 버프·디버프 감지, 영역 지정 시 Windows가 허용하면 게임 창의 노란 캡처 테두리를 숨깁니다. 처음 캡처할 때 Windows가 테두리 없는 캡처 권한을 요청하면 허용하세요. 지원되지 않거나 권한이 없으면 기본 테두리로 계속 동작합니다. [다른 앱이 같은 창의 테두리 표시를 요청할 때](https://learn.microsoft.com/uwp/api/windows.graphics.capture.graphicscapturesession.isborderrequired)도 테두리가 보일 수 있습니다.

- [내 버프와 보스 디버프 설정](README_v0.10.md) · [버프 아이콘 검색](recovered/preview/buff-library.png) · [디버프 검색](recovered/preview/debuff-catalog.png) · [해제 알림 예시](recovered/preview/buff-notice.png)
- [보스 체력 감지 시작하기](README_v0.9.md) · [알람음과 정렬](README_v0.8.md) · [영역 지정](README_v0.7.md) · [빌드 및 검증 방법](DEVELOPMENT.md)
- [앱 프로젝트](recovered/source/GameOverlayCapture.csproj)와 [Windows 동작 검사](recovered/tests/Checks.csproj)
- [대표 색상과 환경설정](recovered/preview/settings.png) · [전투 알람 화면](recovered/preview/glenn.png) · [알람음 설정](recovered/preview/dungeon-sounds.png) · [드롭 위치 미리보기](recovered/preview/reorder.png) · [영역 지정](recovered/preview/picker.png)

## 전투 알림 자료

[보스 체력 구간](design/boss-hp-plan.md)은 공략 자료 기반의 초안입니다. 게임 없이도 `design/boss-hp-preview.html`에서 판정 방식을 시험하고 `DBM_Alerts/index.html`에서 소리를 비교할 수 있습니다. [전투 알림 설계 기록](design/DBM-alert-plan.md)에서 초기 구상과 검증 항목을 확인할 수 있습니다.

개발용 음원은 비공개 비교용입니다. 재배포 조건은 [출처 안내](DBM_Alerts/license%20info.txt)와 [조사 기록](design/DBM-alert-plan.md)을 확인해 주세요. 로컬 SDK, 실행 파일, 사용자 프로필은 저장소에서 제외합니다.

# MabiSense

![MabiSense 아이콘과 로고](recovered/preview/icons.png)

Windows 게임 창의 일부를 별도 오버레이로 표시하는 WPF 앱입니다. 상단 **버프·디버프** 탭에서 내 버프 134개와 보스 디버프 후보 52개를 검색해 등록할 수 있습니다. 효과별로 만료 30초 전, 적용 시, 해제 시, 적용·해제 시 중 하나를 선택합니다. 마비노기 보스 이름과 체력을 함께 읽고 감지한 보스에 맞춰 던전과 관문을 전환합니다. 보스별로 각 패턴의 알람 여부와 소리, 화면 안내 문구를 설정할 수 있습니다. 체력 영역은 프로필의 모든 던전에서 공유합니다. 원하는 던전의 알람을 켜 두면 연결된 게임 창에서 체력을 감지하고, 남은 체력이 패턴 기준에 0.1%p를 더한 값 이하로 2회 연속 확인될 때 행동 안내와 알람음을 출력합니다.

## 시작하기

v0.13.2에서 [화면 배치 편집](recovered/preview/display-editor.png)을 열면 연결된 게임 창 위에 바로 [편집 도구](recovered/preview/live-controls.png)가 나타납니다. 게임 창을 찾지 못했거나 최소화한 경우에는 별도 편집 창을 사용합니다. 게임 위에서도 **편집 창으로**를 눌러 전환할 수 있습니다.

[감지 영역](recovered/preview/live-regions.png)을 켜면 지정해 둔 보스 이름, 체력, 내 버프와 보스 디버프 영역이 색상별로 표시됩니다. 실제 게임 UI와 대조하려면 **보스바 예시**만 끄세요. 점선은 창 크기가 달라져 위치를 추정한 영역입니다. 테두리는 편집할 때만 보이며 감지 좌표를 변경하지 않습니다.

**3개 연속 → 전체 재생**을 누르면 전투 알림에 이어 버프와 디버프가 번갈아 나타납니다. 각 알림은 등장한 시점부터 설정된 시간만큼 유지됩니다. **선택 재생**으로 한 그룹만 확인하거나 **초과**로 표시 상한을 넘겼을 때의 교체를 시험할 수 있습니다. 편집 중 시험 재생은 무음입니다.

실전에서는 전투, 내 버프, 보스 디버프의 소리가 서로 끊기지 않고 함께 재생됩니다. 버프끼리 또는 디버프끼리 0.25초 안에 연속으로 발생하면 첫 소리만 재생됩니다. 이 제한은 화면 표시에는 영향을 주지 않습니다.

- 화면의 항목을 끌어 이동합니다. 움직이지 않으면 우측의 **위치 잠금**을 확인하세요. Alt는 맞춤선을 잠시 끄고, 방향키는 미세 이동, Shift와 방향키는 10칸 이동, Ctrl+Z는 되돌리기입니다.
- **실제 크기**에서 카드, 한 줄, 아이콘, 텍스트를 비교하세요. '전체 표시 시간'에는 등장과 퇴장 시간이 포함됩니다.
- **위치와 연결**에서 게임 창, 보스 체력바 또는 다른 캡처 항목을 선택하고 두 기준점과 간격을 지정하세요. 체력바 연결에는 이름과 숫자를 포함한 체력 영역이 필요합니다. 창 크기가 바뀐 후 표시 위치를 보정해도 OCR 영역은 다시 지정해야 할 수 있습니다.
- 캡처 그룹은 **자리 유지**와 **빈칸 접기**를 지원합니다. 중간 칸 숨김 시험은 원본 표시 상태를 바꾸지 않습니다. 평소에는 사용자가 숨긴 항목만 접힙니다.
- 특정 패턴이나 효과만 다른 곳에 표시하려면 해당 종류의 편집 패널 맨 아래에서 **별도 표시 그룹 추가**를 펼치고 이름을 입력합니다. 적용한 뒤 패턴 또는 효과 설정의 [화면 스타일](recovered/preview/rule-style.png)에서 표시 그룹을 선택합니다. 여기서 화면만 끄거나, 개별 알림의 크기와 색상 등을 변경할 수도 있습니다.
- **적용**은 현재 프로필에 반영합니다. 자동 저장이 꺼져 있으면 메인 창에서 **저장**을 눌러 주세요. **기존 알림 복원**은 추가 그룹과 개별 스타일도 초기화하므로 미리 확인하세요.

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

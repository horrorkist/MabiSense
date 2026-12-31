# MabiSense

![MabiSense 아이콘과 로고](recovered/preview/icons.png)

Windows 게임 창에서 원하는 부분을 골라 별도의 오버레이로 표시하는 WPF 앱입니다. v0.8은 던전별 알람 설정과 미리듣기, 드롭 위치 미리보기, 새 항목의 중복 이름 방지를 지원합니다. 게임 화면을 보고 자동으로 알리는 기능은 아직 개발 전입니다.

## 시작하기

- [전투 알람과 정렬](README_v0.8.md) · [영역 지정](README_v0.7.md) · [빌드 및 검증 방법](DEVELOPMENT.md)
- [앱 프로젝트](recovered/source/GameOverlayCapture.csproj)와 [Windows 동작 검사](recovered/tests/Checks.csproj)
- [전투 알람 화면](recovered/preview/alarms.png) · [드롭 위치 미리보기](recovered/preview/reorder.png) · [영역 지정](recovered/preview/picker.png)

## 다음 버전 설계

[전투 알림](design/DBM-alert-plan.md)과 [보스 체력 구간](design/boss-hp-plan.md)은 설계 중입니다. 저장소를 내려받은 뒤 `design/boss-hp-preview.html`과 `DBM_Alerts/index.html`을 브라우저에서 열면 게임을 실행하지 않고도 알림 시안을 시험할 수 있습니다.

개발용 음원은 비공개 비교용입니다. 재배포 조건은 [출처 안내](DBM_Alerts/license%20info.txt)와 [조사 기록](design/DBM-alert-plan.md)을 확인해 주세요. 로컬 SDK, 실행 파일, 사용자 프로필은 저장소에서 제외합니다.

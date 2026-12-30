# Where Is My Head

게임 렌더링 일부를 정책 기반으로 제어해 GPU 자원 사용을 줄이는 Dalamud 플러그인입니다.

[Where-Is-My-Head](https://github.com/bloooowfish/Where-Is-My-Head)의 Dalamud Plugin 버전입니다.

## 주요 기능

- **2창 카드·사이드바 UI (`WindowSystem`)**:
  - **메인 컨트롤 창**:
    - 상태 및 빠른 전환 카드: 상태 점·현지화 헤드라인, 절약/일시정지 경과 시간, 세션이 저장값과 다를 때 표시되는 기본값 저장 아이콘 버튼, 3D 워밍업 진행률(120회 호출), 4단 세그먼트 모드(`전체` / `3D 끔` / `UI만` / `블랙아웃`).
    - 렌더 레이어 카드: `3D 월드`, `월드 공간 UI`, `게임 2D UI` 각각의 설명, 활성 자동/안전/훅 오류 배지, 캡슐 토글 스위치.
    - 자동화 및 자원 카드: 자동 절약 마스터 스위치, 실시간 상태 요약, `GPU % · FPS`, VRAM 사용량 바 및 DXGI Trim 버튼, 선택형 전력 표시.
    - 상황에 맞는 하단 버튼: `모든 렌더링 다시 켜기`, `자동 절약 다시 켜기` / `저장된 절약 다시 적용` / `일시정지 해제`, `3D만 끄기` + `자동 절약 잠시 멈춤`.
  - **설정 및 진단 창**: 스크롤 가능한 좌측 사이드바(`설정`: `일반`, `자동화`, `단축키`, `복구`, `보기` / `진단`: `훅 상태`, `정책 기록`, `활동 로그`, `개발자`), 하단 고정 `리포트 복사`(Markdown), 커스텀 다크 테마 ON/OFF 옵션(`UseCustomDarkTheme`, 기본 ON).
- **4계층 정책 우선순위** (`Safety > Manual > AutoRestore > AutoSave > Saved`):
  - **Safety**: 로그아웃, 훅 격리, 임무 입장 준비(DutyPop 60초), 외부 IPC 복구 임대 시 강제 ON(수동 OFF보다 우선).
  - **Manual**: 세션 전용 수동 오버라이드 및 임시 복구(`Restore all` / 일시정지). 저장된 기본값을 덮어쓰지 않습니다.
  - **AutoRestore**: 전투, 임무, 컷신, GPose, 초상화 편집 중 자동 ON(수동 OFF는 존중).
  - **AutoSave**: 창 비활성(최소화 전용 옵션 포함), AFK, 입력 대기(읽기 전용 `InputTimerModule`), 제작, 배터리 전용 모드. **Game 2D UI는 절대 자동으로 끄지 않습니다.** 지역 이동(`BetweenAreas`) 중에는 새로운 OFF 전환을 미룹니다.
  - **멀티 클라이언트 안전**: `Dispose()`에서 `configuration.Save()`를 호출하지 않아 여러 클라이언트를 종료해도 다른 클라이언트의 설정을 덮어쓰지 않습니다.
- **복구 안전장치**:
  - Game 2D UI를 처음 끌 때 **15초 자동 복귀 확인 모달**을 띄웁니다.
  - Game 2D UI가 꺼진 동안 모서리 **플로팅 복구 바**가 표시되며, 복구 단축키가 없으면 강제로 표시됩니다. 임무 준비 알림과 파티/대기열 상태도 확인할 수 있습니다.
  - 선택형 **블랙아웃 대기 화면**(기본 OFF, 클릭 통과, 1분 간격 ±12px OLED 번인 방지 이동)을 제공하며 복구 바/창 아래에 그려집니다.
  - 억제 또는 확인 모달 활성 시 `DisableCutsceneUiHide` / `DisableUserUiHide`를 자동으로 켜 Dalamud UI와 복구 경로를 유지합니다.
- **실시간 성능 및 자원 표시**:
  - **GPU 3D %**: 백그라운드 스레드에서 현재 프로세스 PID의 `3D` 엔진 PDH 카운터만 수집(실패 시 `--` 표시).
  - **FPS / VRAM**: `Stopwatch` 타임스탬프 기반의 소수점 둘째 자리 1초 평균 FPS 및 DXGI 프로세스 VRAM 사용량/예산.
  - **선택형 전력 / 메모리 (기본 OFF)**: 시스템 전체 배터리 방전 전력(`GetSystemPowerStatus` + `CallNtPowerInformation`), NVIDIA 전용 동적 `nvml.dll` 보드 전력/온도(다른 앱 포함), 최소화+3D OFF 60초 연속 유지 시 1회성 자동 DXGI Trim.
- **인게임 FPS 안내 및 선택형 Eco FPS 제한기**:
  - `IGameConfig`를 읽기 전용으로 확인해 비활성/AFK FPS 제한 설정을 안내하고, `ChillFrames` 로드 시 자동으로 양보합니다.
- **자동 언어 연동**:
  - Dalamud `UiLanguage` 및 `LanguageChanged`에 따라 한국어(`ko`) / 영어(`en`)가 자동 적용됩니다(별도 수동 언어 옵션 없음).

## 명령어 (`/wimh`)

대소문자를 구분하지 않으므로 인게임 매크로에서 그대로 사용할 수 있습니다.

| 명령어 | 동작 |
| --- | --- |
| `/wimh` | 메인 컨트롤 창 열기/닫기 |
| `/wimh 3d\|2d\|worldui [on\|off\|toggle]` | 개별 레이어 수동 전환 (별칭: `world`, `ui`, `ws`) |
| `/wimh mode full\|3doff\|eco\|ui\|blackout` | 프리셋 전환 |
| `/wimh all [on\|off]` | 전체 임시 복구(`on`) 또는 블랙아웃(`off`) |
| `/wimh restore` | 임시 복구 (저장 기본값 유지) |
| `/wimh resume` | 임시 복구/수동 오버라이드 해제 및 절약 재개 |
| `/wimh pause [1..1440]` | 지정한 분(생략 시 해제 전까지) 동안 일시정지 |
| `/wimh auto [on\|off\|toggle]` | 자동 절약 토글 |
| `/wimh apply` | 저장된 기본값 적용 |
| `/wimh status` | 현재 정책 및 레이어 상태 출력 |
| `/wimh config` | 설정 창 열기 |
| `/wimh diag` | 진단 창 열기 |
| `/wimh trim` | Manual DXGI Trim 요청 |
| `/wimh help` | 사용법 출력 |

## 단축키

`Settings -> Shortcuts`에서 6개 단축키를 등록할 수 있으며 모든 쌍의 중복 충돌을 감지합니다. `Ctrl`/`Alt`/`Shift` 조합을 지원하고 `Esc`로 등록을 취소합니다.

- `ToggleWorld3D` (3D 월드 토글)
- `ToggleSaving` (마지막 절약 프리셋 ↔ 임시 복구)
- `CyclePreset` (`Full → 3D off → UI only`)
- `ToggleGame2DUi` (게임 2D UI 토글, 최초 OFF 시 15초 확인)
- `RestoreAll` (전체 임시 복구)
- `ToggleWindow` (메인 창 토글)

Game 2D UI가 꺼져 있을 때 숨겨진 채팅 입력창에 포커스가 남아 있어도 `RestoreAll`, `ToggleGame2DUi`, `ToggleWindow`는 정상 동작합니다.

## DTR (서버 정보 바)

- `VramOnly`(기본값: `VRAM: X / Y MB`), `Hidden`, `Compact`, `StatusOnly`, `Detailed` 모드를 지원합니다.
- 좌클릭: 메인 창 토글, 우클릭: 절약 토글.
- 이벤트 기반으로 갱신되며 Game 2D UI가 꺼져 있을 때는 보이지 않습니다(복구 수단이 아닌 편의 기능).

## IPC v1

다른 플러그인과의 안전한 연동을 위해 읽기 및 **복구 전용** 엔드포인트만 제공합니다(외부 억제/끄기 엔드포인트는 제공하지 않습니다).

| 엔드포인트 | 시그니처 | 설명 |
| --- | --- | --- |
| `WhereIsMyHead.v1.GetState` | `() -> (bool Game2DUi, bool WorldSpaceUi, bool World3D, bool IsAnySuppressed, string State, string Reason)` | 현재 정책 상태 조회 |
| `WhereIsMyHead.v1.StateChanged` | `(bool Game2DUi, bool WorldSpaceUi, bool World3D, string State)` | 상태 변경 브로드캐스트 |
| `WhereIsMyHead.v1.RequestRestore` | `(string owner, int seconds) -> bool` | 일시적 복구 임대 요청 (`1..300`초 클램핑) |

## 렌더 함수 참조 및 안정성

- **3D world**: FFXIVClientStructs `Manager.MemberFunctionPointers.Render` / `Manager.Delegates.Render` 사용. 120회 호출 안정성 관찰 후 무장합니다.
- **Game 2D UI**: FFXIVClientStructs `UIModule.MemberFunctionPointers.Draw2D` / `UIModule.Delegates.Draw2D` 사용.
- **World-space UI**: `UI3DModule.Update` 패턴·오프셋·스트라이드 검증(6개 typed 필드 + 8개 field marker)을 통과할 때만 활성화합니다.
- 훅 실행 중 불안정이나 예외가 감지되면 해당 훅을 격리하고 원본 함수로 넘기며, 지역 이동/로그아웃 시 한 번 재시도합니다.

## Custom repository URL

```text
https://raw.githubusercontent.com/bloooowfish/MyPluginMaster/refs/heads/main/repo.json
```

## 참고

- Manual/Auto DXGI Trim은 드라이버에 메모리 정리를 요청할 뿐이며 즉각적인 VRAM 감소를 보장하지 않습니다.
- 단위 테스트는 정책·수식·레이아웃·다국어 정합성을 검증하며, 실제 렌더링 결과와 훅 안정성은 인게임 환경에서 최종 확인이 필요합니다.

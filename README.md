# Where Is My Head

게임 렌더링 일부를 정책 기반으로 차단해 그래픽카드 자원 사용을 줄이는 PoC Dalamud Plugin.

[Where-Is-My-Head](https://github.com/bloooowfish/Where-Is-My-Head)의 Dalamud Plugin 버전입니다.

## 기능

- Game 2D UI / World-space UI / 3D world ON/OFF 정책 전환
- Dalamud UI를 유지한 상태의 내부 렌더 hook 제어
- VRAM current / budget 표시
- `/wimh` 명령어와 3D world 토글·전부 복구 단축키

## 명령어

| 명령어 | 동작 |
| --- | --- |
| `/wimh` | 창 열기/닫기 |
| `/wimh 3d [on\|off\|toggle]` | 3D world 전환. 생략하면 toggle. 별칭 `world` |
| `/wimh 2d [on\|off\|toggle]` | Game 2D UI 전환. 별칭 `ui` |
| `/wimh worldui [on\|off\|toggle]` | World-space UI 전환. 별칭 `ws` |
| `/wimh all [on\|off]` | 세 영역을 한 번에 전환. 생략하면 on |
| `/wimh apply` | 저장된 설정을 런타임에 다시 적용 |
| `/wimh trim` | Manual DXGI Trim 요청 |
| `/wimh help` | 사용법 출력 |

- 명령어·단축키·체크박스는 지정한 영역의 저장 설정과 런타임 정책만 바꾸고 다른 영역은 건드리지 않습니다. toggle은 현재 런타임 상태를 기준으로 뒤집습니다.
- 대소문자를 구분하지 않으므로 인게임 매크로에서 그대로 쓸 수 있습니다.

## 단축키

- 3D world 토글 단축키는 3D world 체크박스 옆, 전부 복구 단축키는 Settings에서 등록합니다. Ctrl/Alt/Shift 조합을 지원하고 Esc로 등록을 취소합니다.
- 조합키 없이 등록한 단축키는 Ctrl·Alt·Shift·Win을 함께 누르면 반응하지 않습니다. 조합키를 등록한 경우에도 조합이 정확히 일치해야 합니다.
- Game 2D UI를 끄면 채팅·핫바·서버 정보 바(DTR)도 함께 숨겨집니다. 이때 복구 수단은 플러그인 창, 전부 복구 단축키, 그리고 선택한 모서리에 반투명하게 뜨는 조건부 플로팅 복구 바입니다. 플로팅 복구 바는 Game 2D UI가 꺼져 있는 동안 선택한 모서리에 반투명 상태로 나타나며 마우스를 올리면 선명해집니다. 표시 여부와 네 모서리 위치는 Settings에서 설정할 수 있고, 전부 복구 단축키는 Game 2D UI가 꺼져 있는 동안 보이지 않는 채팅 입력창에 포커스가 남아 있어도 동작합니다.
- 서버 정보 바의 VRAM 항목을 왼쪽 클릭하면 창을 열고 닫습니다. Game 2D UI가 켜져 있을 때만 보이는 편의 기능입니다.

## 화면과 진단

- 기본 화면에는 렌더링 토글 3개, VRAM 사용량/예산, Manual DXGI Trim을 표시합니다. DTR·로그인 자동 적용·자동 창 열기·전부 복구 단축키는 Settings에 있습니다.
- 로그인 자동 적용을 끄면 플러그인 시작 후 첫 로그인과 재로그인 모두 렌더링을 전부 켠 상태로 시작합니다. 저장된 설정은 Apply saved settings 또는 `/wimh apply`로 적용합니다.
- 경고는 노란색, 현재 오류는 빨간색, 지난 오류와 도움말은 회색으로 표시합니다.
- Diagnostics는 저장한 요청 설정과 런타임 정책을 구분하고 훅 설치/호출 관측 상태·호출 횟수·차단 분기 실행 횟수·최근 호출 시각·최근 오류를 표시합니다. 불일치 시 Apply saved settings로 재적용할 수 있습니다.
- 횟수는 플러그인 세션 누적이며 지역 이동과 로그아웃에도 유지합니다. 3D 안정성 관찰(120회 호출)은 최초 설치 후 무장되면 지역 이동에도 유지되며, 로그아웃이나 런타임 격리 복구 때만 재시작합니다. 카운터는 훅 실행을 나타내며 최종 화면 픽셀이나 GPU 부하 감소를 증명하지 않습니다.
- 오류는 복구 후에도 Previous error로 남습니다. 함수 주소와 마지막 주소 해석 결과는 Developer details에서 확인합니다.
- 훅 실행 중 런타임 불안정이나 Detour 예외가 감지되면 해당 훅을 격리하고 이후 호출은 원본 함수로 그대로 넘깁니다(차단하지 않음). 격리는 지역 이동이나 로그아웃 때 풀려 한 번 다시 시도합니다.
- Summary/Verbose는 Activity log 하나로 통합했습니다. 최근 100개 또는 최대 1,000개 기록을 표시·복사·삭제할 수 있고, 전체 건수와 표시 건수를 함께 보여 줍니다. Auto-scroll을 켜 두면 맨 아래를 보고 있을 때 새 기록을 따라 내려갑니다. 설정·단축키 변경·훅 상태/오류·로그인·지역 이동·GPU 조회 상태 전환·Trim 요청을 기록하며 매 정상 렌더 호출은 기록하지 않습니다.
- VRAM 분모는 DXGI 프로세스 예산입니다. Diagnostics에는 마지막 성공한 GPU 측정 이후 경과 시간도 표시합니다.

## 렌더 함수 참조

- 3D world: FFXIVClientStructs `Manager.MemberFunctionPointers.Render`와 `Manager.Delegates.Render`를 직접 사용합니다. `Manager*`의 `Is3DRenderingDisabled` 필드를 호출 중에만 설정하고 복구합니다.
- Game 2D UI: FFXIVClientStructs `UIModule.MemberFunctionPointers.Draw2D`와 `UIModule.Delegates.Draw2D`를 직접 사용합니다.
- 두 함수의 시그니처·delegate·필드 오프셋은 FFXIVClientStructs가 소유합니다. 플러그인에서는 함수 포인터가 0이거나 게임 `.text` 밖이면 후킹을 중단합니다.
- World-space UI: FFXIVClientStructs에 `UI3DModule.Update`의 C# 함수 정의가 없어 기존 패턴·delegate·오프셋 검증을 유지합니다. 게임 함수 자체가 없다는 뜻은 아닙니다. 훅 설치에 성공하면 호출될 때마다 OFF 정책에 따라 원본 갱신을 생략하고 월드 UI 상태를 초기화합니다. 이 경로는 3D world 차단과 독립적입니다.

## Custom repository URL

```text
https://raw.githubusercontent.com/bloooowfish/MyPluginMaster/refs/heads/main/repo.json
```

## 참고

Manual DXGI Trim은 driver에 trim을 요청할 뿐이며 즉각적인 VRAM 감소를 보장하지 않습니다.

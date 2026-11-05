# Where Is My Head

게임 렌더링 일부를 정책 기반으로 차단해 그래픽카드 자원 사용을 줄이는 PoC Dalamud Plugin.

[Where-Is-My-Head](https://github.com/bloooowfish/Where-Is-My-Head)의 Dalamud Plugin 버전입니다.

## 기능

- Game 2D UI / World-space UI / 3D world ON/OFF 정책 전환
- Dalamud UI를 유지한 상태의 내부 렌더 hook 제어
- VRAM current / budget 표시

## 화면과 진단

- 기본 화면에는 렌더링 토글 3개, VRAM 사용량/예산, Manual DXGI Trim을 표시합니다. DTR·로그인 자동 적용·자동 창 열기는 Settings에 있습니다.
- Diagnostics는 저장한 요청 설정과 런타임 정책을 구분하고 훅 설치/호출 관측 상태·호출 횟수·차단 분기 실행 횟수·최근 호출 시각·최근 오류를 표시합니다. 불일치 시 Apply saved settings로 재적용할 수 있습니다.
- 횟수는 플러그인 세션 누적이며 지역 이동과 로그아웃에도 유지합니다. 3D 안정성 관찰은 별도로 120회 호출을 기준으로 재시작합니다. 카운터는 훅 실행을 나타내며 최종 화면 픽셀이나 GPU 부하 감소를 증명하지 않습니다.
- 오류는 복구 후에도 Previous error로 남습니다. 함수 주소와 마지막 주소 해석 결과는 Developer details에서 확인합니다.
- Summary/Verbose는 Activity log 하나로 통합했습니다. 최근 100개 또는 최대 1,000개 기록을 표시·복사·삭제할 수 있습니다. 설정·훅 상태/오류·로그인·지역 이동·GPU 조회 상태 전환·Trim 요청을 기록하며 매 정상 렌더 호출은 기록하지 않습니다.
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

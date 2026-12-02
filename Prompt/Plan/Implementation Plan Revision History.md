# ENVIT Control — Implementation Plan Revision History

최신 순으로 적는다. 이전 판은 `Prompt/Plan/previous/`에 있다.

| 차수 | 날짜 | 바뀐 § | 내용 | 이전 판 |
|---|---|---|---|---|
| 10차 | 2026-12-02 | 머리말, §3(D33), §7.2, §11 | Phase 3 QA의 개발자 결정 반영: Trigger Output Table의 머리글을 `CH`로, Button을 Apply(고친 값 적용) / Read(Device의 현재 값 읽기, 새로 추가) / Revert(고친 값 되돌리기)로 한다(D33). Phase 3에 변경 Version `v00.02.06`을 더했다 | `previous/Implementation Plan_261202_9.md` |
| 9차 | 2026-12-02 | 머리말, §3(D32, D33), §5.3, §6.1, §7.2, §11 | Phase 3 QA의 개발자 결정 반영: Trigger Output의 Delay와 Pulse를 1 ms까지로 제한(D32), 영역을 Output마다 한 줄인 Table 형식으로 하고 Retrigger 설정과 Trigger State(Counter)는 Admin Mode에서만 보인다(D33, §6.1). Counter는 Admin Mode에서만 읽는다(§5.3). Phase 3에 변경 Version `v00.02.05`를 더했다 | `previous/Implementation Plan_261202_8.md` |
| 8차 | 2026-12-02 | 머리말, §3(D10, D29, D30, D31), §5.3, §6.1, §7.2, §10.1, §11 | Phase 3 범위 검토의 결정 반영: Internal Trigger 주파수를 두 Mode에서 설정(D10 바뀜), Trigger Output의 Source를 두 Mode에서 선택(D30, P-4에서 옮김), Apply Button으로 한 번에 적용(D31). Counter는 켜진 Output만 읽는다(§5.3). Phase 3의 Version 구성(§11). Phase 2 Merge(`v00.02.00`)를 상태에 적고 D29의 근거를 개발자 결정으로 고쳤다 | `previous/Implementation Plan_261202_7.md` |
| 7차 | 2026-12-02 | 머리말, §3(D29), §7.2, §11 | Log의 Scroll 위치(D29): Program이 사용자가 둔 위치를 옮기지 않고, 마지막 줄이 보일 때만 새 줄을 따라간다. Phase 2에 수정 Version `v00.01.05`를 더했다 | `previous/Implementation Plan_261202_6.md` |
| 6차 | 2026-12-02 | 머리말, §3(D11), §4.1, §5.3, §6.3, §7.2, §11 | 새 DLL `0.10.2.0`(Commit `b5ebb6c`)과 Firmware `v00.09.15`를 기준으로 올렸다: 대응 Application을 `v00.09.15` 이상으로(§4.1, §6.3), 상태 읽기에 `0x9B`를 넣고(§5.3), PSU 이상 표시를 Error와 Warning의 두 단계로 정했다(D11, §7.2) | `previous/Implementation Plan_261202_5.md` |
| 5차 | 2026-12-02 | 머리말, §3, §4.1, §5.3, §10.1, §11 | Phase 2 범위 검토의 결정 반영: On / Off 표시(D25), 밝기 입력(D26), 전체 조작(D27), Data Save(D28), Main Window의 Polling 주기 0.5 s(§5.3, P-3 일부). Firmware `v00.09.15`의 변경과 새 DLL이 필요한 점(§4.1), Phase 2의 Version 구성(§11). Phase 1 Merge(`v00.01.00`)를 상태에 적었다 | `previous/Implementation Plan_261202_4.md` |
| 4차 | 2026-12-02 | 머리말, §4.3, §7.1 | Phase 1 장비 검사의 실측 반영: UDP Mode이거나 Port가 다른 Device에 TCP로 연결하면 시간 초과가 아니라 거부로 끝난다(§7.1의 구분을 표로 고침, DLL 문서 수정 후보). Serial은 응답이 조각으로 들어와 Protocol Log에서 한 줄로 잇는다(§4.3) | `previous/Implementation Plan_261202_3.md` |
| 3차 | 2026-12-02 | 머리말, §2, §3, §5.3, §6.1, §6.2, §7.1, §7.2, §10.1, §11 | Phase 1 범위 검토의 결정 반영: 언어 전환의 범위(D17), 연결 끊김 처리(D22, P-7에서 옮김), 지원하지 않는 영역의 표시(D23), 연결 설정 저장(D24). 끊김 감지 방법(§5.3), Key를 Session과 함께 지우는 것(§6.2), Phase 1의 Version 구성과 장비 검사 시점(§11), P-10(User Mode의 언어 전환) 추가. UI 초안 파일 이름을 적었다 | `previous/Implementation Plan_261202_2.md` |
| 2차 | 2026-12-02 | 머리말, §2, §3, §7.2, §7.4, §9, §10.1, §11 | 개발자 결정 반영: Tool Name(D18), 원격 저장소와 `DLL\` 범위(D19), LED On / Off와 PSU 출력의 관계(D20), 배포(D21). P-1, P-2, P-5를 §3으로 옮기고 P-8을 배포 형식으로 줄였다. UI 초안 위치(`Prompt/UI_Draft/`), Phase 0의 Version(`v00.00.01`)과 `feature` Branch 이름을 정했다 | `previous/Implementation Plan_261202.md` |
| 1차 | 2026-12-01 | 전체 | 최초 작성. 기준: Firmware `PSU_MAIN_APP v00.09.14` / `PSU_MAIN_BL v00.03.06`, DLL `0.10.1.0`(Commit `a59f86d`), 개발자 UI 초안 4장과 2026-12-01 결정(D1 ~ D17, R1 ~ R7) | — |

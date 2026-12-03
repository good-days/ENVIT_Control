# ENVIT Control — Implementation Plan

작성일 2026-12-01 · 최종 개정 2026-12-03 (14차) · 대상 `ENVIT_Control` (Windows GUI, .NET 10 WPF) · Tool Name `ENVIT_Control`

개정 이력: [Implementation Plan Revision History](Implementation%20Plan%20Revision%20History.md)

상태: Phase 1을 `develop`에 Merge했다(`v00.01.00`, 2026-12-02). Phase 2를 `develop`에 Merge했다(`v00.02.00`, 2026-12-02). Phase 3을 `develop`에 Merge했다(`v00.03.00`, 2026-12-02). Phase 4를 연속 진행(`CLAUDE.md` §5.6)으로 마지막 Version(`v00.03.04`)까지 구현하고 장비 검사를 했다(2026-12-02). 개발자 QA에서 나온 변경을 `v00.03.05`(D37, D38)와 `v00.03.06`(D39)으로 반영한다. 개발자가 Phase 4의 수동 검사를 마쳤다(2026-12-03). `develop` Merge 전이다. 미결 항목과 확인이 필요한 항목은 §10.1에서 번호로 관리한다.

## 1. 목적과 범위

- PSU Main Controller(`PSU_Main_Controller` Firmware가 동작하는 Device)와 통신해 제어하는 Host Program을 만든다. 이전 구조 Device에 `SFM5_Control`이 하던 역할을 신규 Device에 대해 한다.
- 통신은 `ENVIT_Protocol_DLL`의 C# DLL로 한다. Protocol(Frame, Payload)을 이 Program에서 직접 구현하지 않는다.
- 한 Program에서 User Mode와 Admin Mode를 모두 지원한다(§6).

| 구분 | 이 Plan의 범위 | 범위 밖 |
|---|---|---|
| Device | `PSU_MAIN_APP v00.09.14` 이상의 Application, `PSU_MAIN_BL`의 Recovery Mode(Update만) | 이전 구조 Device(STROBE, CH8LED). Frame이 호환되지 않는다 |
| Link | RS-232(Serial), Ethernet UDP, Ethernet TCP | USB, 그 밖의 Link |
| 기능 | LED 제어, Trigger, Network 설정, PSU 설정과 조회, Calibration, Firmware Update, Factory 정보 조회 | Factory Data 기록(Provisioning), 미Provisioning Board의 Firmware Download. `ENVIT_Manufacture`가 맡는다 |
| OS | Windows (x64) | Linux, macOS |

## 2. 기준 자료

| 구분 | 자료 | 비고 |
|---|---|---|
| Device Firmware | `C:\workspace\PSU_Main_Controller` | Plan `Prompt\Plan\Implementation Plan.md`(§6 Bootloader와 Recovery, §7 Host Protocol, §11 Phase). Version별 변경은 `Prompt\Summary\` |
| Protocol DLL(사용) | `DLL\CS\Full\ENVIT_Protocol_Full_CS_Admin.dll`, API 설명 `ENVIT_Protocol_Full_CS_Admin.xml` | 이 Plan의 API 이름은 이 `.xml`이 기준이다 |
| Protocol DLL(원본) | `C:\workspace\GUI\ENVIT_Protocol_DLL` | Plan §4.1(DLL Version별 대응 Firmware), §4.4(Link), §4.6(대기 시간), Phase 9(Ethernet 동작 E1 ~ E11) |
| 이전 Host Program | `C:\workspace\GUI\SFM5_Control` | 기능과 화면 구성만 참고한다. Protocol 계층과 Code-behind 구조는 가져오지 않는다(§5.4) |
| 제조용 Host Program | `C:\workspace\GUI\ENVIT_Manufacture` | Solution 구조, DLL 참조 방식, 작업 규칙(`CLAUDE.md`)의 본보기 |
| PSU 기능 참고 | `C:\workspace\GUI\NEVO_Control\NEVO_Data_Logger` | Configuration의 PSU Tab(§7.4) |
| UI 초안 | `Prompt/UI_Draft/UI_Design_rev1_261202.pptx`(Slide 4장: Connection Window, User Mode, Admin Mode, Configuration Window) | 개발자 제공(2026-12-01 그림, 2026-12-02 파일) |
| Icon | `resource\icon.png` | Connection Window에 표시, Admin Mode 진입 조작 대상(§6.2) |

Protocol 값의 기준은 Firmware 저장소의 코드와 DLL이다. Firmware나 DLL이 바뀌면 §4.1을 함께 고친다.

## 3. 확정 사항

| # | 항목 | 결정 | 근거 |
|---|---|---|---|
| D1 | 대상 Device | 신규 Device(PSU Main Controller). 이전 구조 Device는 지원하지 않는다 | 개발자 확인(2026-12-01). DLL은 신규 Protocol 전용이다 |
| D2 | 작업 방식 | `ENVIT_Manufacture`의 방식(Plan / Instruction / Test Case / Summary, gitflow, `vMM.mm.pp`)을 따른다. 규칙은 Phase 0에서 Root의 `CLAUDE.md`로 옮긴다 | 개발자 결정(2026-12-01) |
| D3 | Framework | .NET 10 WPF(`net10.0-windows`), MVVM(`CommunityToolkit.Mvvm`), Test는 xUnit | 현재 Project 설정, `ENVIT_Manufacture`와 같다 |
| D4 | 참조 DLL | `ENVIT_Protocol_Full_CS_Admin.dll` 하나만 참조한다. 참조하는 Project는 `ENVIT_Control.Transport` 하나다(§5.1) | `DLL\CS`에 Admin DLL만 있다. Firmware Update와 PSU 정보 조회가 관리자 영역이다 |
| D5 | Mode | 한 Program에서 User Mode와 Admin Mode를 지원한다. Connect는 User Mode, Icon 조작 뒤 Key 입력은 Admin Mode다(§6) | 개발자 결정(2026-12-01, UI 초안) |
| D6 | Key 취급 | Key는 입력받아 Program을 끌 때까지 메모리에만 둔다. 실행 파일, 설정 파일, Log, 화면에 남기지 않는다 | 개발자 결정(2026-12-01). `ENVIT_Manufacture` Main Board Plan M5(14차)와 같은 방식 |
| D7 | Serial 속도 | 115200 bps 고정. 속도 선택 UI를 두지 않는다 | 개발자 결정(2026-12-01). `EnvitSerialTransport(portName)`에 속도 인자가 없다 |
| D8 | 연결 판정 | 미Provisioning Device는 두 Mode 모두 연결을 거부한다. Bootloader 상태는 User Mode에서 거부하고 Admin Mode에서 Update Tab만 허용한다(§6.3) | 개발자 결정(2026-12-01) |
| D9 | 동적 화면 | 연결할 때 읽은 Channel 수와 지원 Mode로 Layout을 만들고 영역의 활성 / 비활성을 정한다(§7.2) | 개발자 결정(2026-12-01, UI 초안). `Sys.GetDevInfo()` |
| D10 | Internal Trigger | 주파수는 두 Mode 모두에서 보이고 설정한다. Trigger Header에 둔다 | 개발자 결정(2026-12-02, Phase 3 범위 검토). 2026-12-01의 "Admin Mode에서만 보인다"를 바꿨다: User Mode에서 Trigger Output을 켤 수 있는데 주파수를 볼 수 없게 되기 때문이다 |
| D11 | User Mode의 PSU | Main Window의 LED Channel에 PSU 이상 여부를 표시만 한다. PSU 조작은 Admin Mode의 PSU Tab에서만 한다. 표시는 두 단계다: 출력을 낼 수 없으면 Error(빨강), 동작하지만 살펴야 하면 Warning(주황). 판정은 §7.2 | 개발자 결정(2026-12-01). 두 단계는 Firmware `v00.09.15`의 보고 방식(끊김과 쓰기 오류, Status 경고)을 따른 것(2026-12-02) |
| D12 | Configuration | User Mode는 Network Tab만, Admin Mode는 모든 Tab을 보인다(§7.3) | 개발자 결정(2026-12-01, UI 초안) |
| D13 | PSU Tab | 전압 / 전류 설정, 출력 On / Off, 상태와 정보 조회, Fault 해제, VERIFY 재실행. 측정 기록과 Graph는 넣지 않는다(§7.4) | 개발자 결정(2026-12-01) |
| D14 | Factory Tab | 조회만 한다 | 개발자 결정(2026-12-01). 기록은 `ENVIT_Manufacture`의 일이다 |
| D15 | System Tab | Fan, 출력 복원 설정, 기본값 복원, 비상 정지를 Admin Mode의 System Tab에 둔다 | 개발자 결정(2026-12-01). UI 초안에 없는 기능의 위치 |
| D16 | Admin Mode 진입 조작 | Connection Window의 Icon을 3초 길게 누른다 | 개발자 결정(2026-12-01) |
| D17 | 다국어 | 화면 문자열은 `.resx`에만 둔다(영어 기본, 한국어 `ko`). Program은 항상 English로 시작한다. 한국어 전환은 Admin Mode의 Main Window에만 두고, 연결을 끝내면 English로 돌아간다. 언어는 저장하지 않는다. User Mode에 넣을지는 뒤에 정한다(P-10) | D2. 언어 전환의 범위는 개발자 결정(2026-12-02) |
| D18 | Tool Name | 이름은 ENVIT Control이다. 화면에는 `ENVIT Control`로 적고, 공백을 쓸 수 없는 Commit 제목과 Tag에는 `ENVIT_Control`로 적는다(`[ENVIT_Control vMM.mm.pp]`, `ENVIT_Control_vMM.mm.pp`) | 개발자 결정(2026-12-02). git Tag 이름에는 공백을 쓸 수 없다 |
| D19 | 저장소 | 원격은 `https://github.com/good-days/ENVIT_Control.git`이다. `DLL\`은 참조하는 `CS\Full`의 `.dll`, `.pdb`, `.xml`만 저장소에 넣는다 | 개발자 결정(2026-12-02). `DLL\`의 범위는 `ENVIT_Manufacture`의 `.gitignore`와 같다 |
| D20 | LED On / Off와 PSU 출력 | LED의 Continuous On / Off는 PSU 출력 On / Off와 같은 동작이다. Main Window는 `Led.SetContOnOff`를 쓰고, PSU Tab의 On / Off와 같은 상태를 보인다(§7.2, §7.4) | 개발자 결정(2026-12-02). Firmware의 `0xCD`가 `0x98`의 처리 함수를 그대로 부르고 Continuous Mode 진입만 더한다(`C:\workspace\PSU_Main_Controller\Application\Core\Src\Protocol\proto_app_led_handler.c:125-148`) |
| D21 | 배포 | User Mode와 Admin Mode를 담은 Program 하나를 그대로 배포한다. Mode별로 실행 파일을 나누지 않는다. Admin Mode의 보호는 Key 입력(D6)에 둔다 | 개발자 결정(2026-12-02) |
| D22 | 연결 끊김 | 연결 중에 통신이 예고 없이 끊기면 알리고 Main Window를 닫아 Connection Window로 돌아간다. 자동으로 다시 연결하지 않는다. Admin Mode는 Key를 다시 입력받는다(§5.3, §6.2) | 개발자 결정(2026-12-02) |
| D23 | 지원하지 않는 영역 | Main Window의 영역은 UI 초안의 자리와 Column 비율을 그대로 두고, Device가 지원하지 않는 영역은 흐리게 하고 지원하지 않음을 적는다. 숨기지 않는다(§7.2) | 개발자 결정(2026-12-02) |
| D25 | On / Off 표시 | Channel의 On / Off Button은 On 요청(`OnReq`)을, 옆의 표시등은 실제 출력(`OnAct`)을 보인다. 밝기 0에서 On 요청이 있고 출력이 없는 것은 정상이다(§7.2) | 개발자 결정(2026-12-02, Phase 2 범위 검토). Firmware `v00.09.15`의 밝기 0 처리 |
| D26 | 밝기 입력 | Slider와 숫자 칸(0 ~ `BrtMax`). Slider는 끄는 동안 계속 보내되, 앞 요청이 끝나기 전에 생긴 값은 마지막 것만 보낸다. 숫자 칸은 Enter나 칸을 나갈 때 보낸다 | 개발자 결정(2026-12-02) |
| D27 | 전체 조작 | Continuous 영역의 Channel 줄 위에 All 줄을 둔다: 전체 밝기(`Led.SetContBrightAll`, 모두 되거나 모두 안 됨), 전체 On, 전체 Off(Channel마다 차례로) | 개발자 결정(2026-12-02). UI 초안에 없는 기능 |
| D28 | Data Save | 확인 창에서 저장되는 내용을 알린 뒤 저장한다. 진행 표시를 보이고 결과를 Message Log에 적는다 | 개발자 결정(2026-12-02) |
| D29 | Log의 Scroll | Program은 사용자가 둔 Log의 Scroll 위치를 옮기지 않는다. 줄이 계속 들어와도, 가장 오래된 줄이 지워져도 보던 줄이 그 자리에 있다. 마지막 줄이 보이게 둔 동안에만 새 줄을 따라간다. Message Log와 Protocol Log에 같이 적용한다 | 개발자 요청(2026-12-02, Phase 2 QA). 마지막 줄에서 따라가는 것도 개발자 결정이다(2026-12-02, [Instruction v00.01.05](../Instruction/Phase_v00.01/v00.01.05_Fix_log_scroll_position.md) §3) |
| D30 | Trigger Output의 Source | 두 Mode 모두에서 고른다. 항목은 Internal과 Device가 가진 Trigger Input이다(`v00.09.15`는 Internal뿐) | 개발자 결정(2026-12-02, Phase 3 범위 검토, P-4) |
| D31 | Trigger Output 설정의 적용 | Output마다 Apply Button을 두고, 누를 때 고친 값을 한 번에 보낸다(`TrigOut.SetAll`). 값을 고치는 것만으로는 보내지 않고, 아직 보내지 않은 값은 표시한다. Internal Trigger 주파수도 Apply로 보낸다 | 개발자 결정(2026-12-02, Phase 3 범위 검토). Device는 설정을 받을 때마다 진행 중인 Burst를 중단한다(`.xml` `T:...EnvitTrigOutCommands`) |
| D32 | Trigger Output의 Delay와 Pulse | 화면에서 설정할 수 있는 값을 각각 1 ms(1000.0 µs)까지로 제한한다. Device는 6553.5 µs까지 받지만 Program은 그 위의 값을 보내지 않는다. Device가 이미 더 큰 값을 갖고 있으면 그대로 보이고, 고칠 때는 1 ms 이하여야 한다 | 개발자 결정(2026-12-02, Phase 3 QA) |
| D33 | Trigger Output 영역의 구성 | Output마다 한 줄인 Table 형식으로 둔다: CH, On / Off, Source, Delay, Pulse, Burst와 Button 셋. Apply는 고친 값을 Device에 보내고, Read는 Device의 현재 값을 다시 읽어 보이며, Revert는 보내지 않고 고친 값을 되돌린다. Retrigger 설정과 Trigger State(Counter, 동작 표시등, Clear)는 Admin Mode에서만 보인다(§6.1) | 개발자 결정(2026-12-02, Phase 3 QA). 이전 구조 Host Program의 Trigger Out 화면과 같은 형식 |
| D34 | Configuration Window의 방식 | Main Window와 함께 조작한다(Dialog가 아니다). Main Window 위에 떠 있고 Main Window가 닫히면 함께 닫힌다. 하나만 연다 | 개발자 결정(2026-12-02, Phase 4 범위 검토). PSU Tab의 측정값을 보며 Main Window에서 조작하는 경우 |
| D35 | 아직 구현하지 않은 Tab | Mode가 보여야 하는 Tab(D12)은 이름을 보이고, 구현 전에는 누를 수 없게 둔다. Phase가 진행되며 켠다 | 개발자 결정(2026-12-02, Phase 4 범위 검토). D23과 같은 방식 |
| D36 | Network Tab의 Button | Apply(고친 값을 적용, 저장 안 함), Save(적용하고 Device에 저장), Read(Device에서 다시 읽기), Revert(고친 값 되돌리기), Close. Trigger Output Table(D33)과 같은 방식이다 | 개발자 결정(2026-12-02, Phase 4 범위 검토) |
| D37 | Network Tab의 주소 입력 | IP address, Subnet mask, Gateway는 Connection Window의 IP와 같은 방식으로 `.`을 기준으로 4칸에 나눠 입력한다(§7.1). 칸은 Tab Key로 옮기고 `.` Key로는 옮기지 않는다 | 개발자 결정(2026-12-02, Phase 4 QA). 두 창의 입력 방식을 맞춘다 |
| D38 | Network Tab의 상태 문구 | "지금 쓰는 설정"(`In use now: …`)과 Ethernet Cable 상태의 문구는 Admin Mode에서만 보인다(§6.1). 적용 전 설정의 안내는 두 Mode에 보인다 | 개발자 결정(2026-12-02, Phase 4 QA) |
| D39 | Text 입력 칸의 끌어다 놓기 | Program의 모든 Text 입력 칸에서 선택한 Text를 Mouse로 끌어 다른 칸이나 다른 Program으로 옮기는 동작(WPF의 기본 동작)을 끈다. 다른 곳에서 끌어온 Text도 받지 않는다. 칸에서 끌면 누른 자리부터 선택된다. Key와 Menu의 복사, 붙여넣기는 그대로다(§7) | 개발자 결정(2026-12-03, Phase 4 QA). 칸에 들어가면 전체 선택이 되어, 값을 선택하려고 끌면 값이 옆 칸으로 옮겨졌다 |
| D24 | 연결 설정 저장 | 마지막으로 연결한 설정(Link 종류, Serial Port 이름, UDP / TCP, IP, Port)을 `%LOCALAPPDATA%\ENVIT_Control\settings.json`에 저장해 다음 실행 때 채운다. Key와 Mode는 저장하지 않는다(§7.1) | 개발자 결정(2026-12-02). Device 검색이 없어 주소를 직접 입력한다(R5) |

## 4. Device와 DLL 요약

### 4.1 대응 Version

| 대상 | Version | 비고 |
|---|---|---|
| Application | `PSU_MAIN_APP v00.09.15` 이상 | `0x9B` 출력 상태가 이 Version에서 52 B(`warn` Mask 추가)가 됐고 DLL `0.10.2`는 52 B만 읽는다. `v00.09.14`(48 B)와 그 전 Version은 연결을 거부한다(§6.3). `0xF3` Device 정보 조회는 `v00.09.14`에 들어왔다. 2026-12-02 현재 `feature/APP_v00.09.15`(Commit `b1c962c`), `develop` Merge(`v00.10.00`) 전이다 |
| Bootloader | `PSU_MAIN_BL v00.03.06` | Recovery Mode의 대상 |
| DLL | `0.10.2.0`, `ENVIT_Protocol_DLL` Commit `b5ebb6c`(`feature/DLL_v00.10.02`, Tag 없음) | SHA-256 `e5cf5608f03039bce8a2424dff7123ece8d58f94d5d5f2619c37e8f68aad8cbb`. `EnvitPsOutputState.Warn`이 더해졌다 |

- Firmware `v00.09.15`의 변경(2026-12-02): `0x9B` 응답이 48 B에서 52 B로 늘고(`warn` Mask 추가), PSU Status로 Channel을 끄지 않고 Warning으로 보고하며, 밝기 0인 Channel은 On 요청을 유지한 채 출력만 끈다(`C:\workspace\PSU_Main_Controller\Prompt\Instruction\Application\Phase_v00.09\v00.09.15_Report_PSU_status_warnings_and_switch_off_dark_channels.md`). DLL은 응답 길이가 정확히 맞아야 하므로(`C:\workspace\GUI\ENVIT_Protocol_DLL\ENVIT_Protocol_CS\EnvitDevice.cs:132-145`) Firmware와 DLL의 Version을 함께 맞춘다.
- DLL 파일을 바꾸면 이 표와 `ENVIT_Control.Transport`의 기록값(File 이름, 원본 Commit 또는 Tag, SHA-256, 기대 Version)을 함께 고친다. 본보기: `C:\workspace\GUI\ENVIT_Manufacture\ENVIT_Manufacture.MainBoard.Transport\ProtocolLibrary.cs`.
- DLL `0.10.1`은 Frame에 `[ADDR]`가 없는 형식만 쓴다. `PSU_MAIN_APP v00.09.12`보다 낮은 Firmware와는 통신하지 못한다(`ENVIT_Protocol_DLL` Plan §4.1).
- Firmware의 Trigger Input(Phase 7), Motor(Phase 8), Strobe(Phase 10)는 아직 없다. DLL에도 그 Command가 없다. 추가되면 §11의 Phase 7 이후에서 반영한다.

### 4.2 DLL 사용 방식

| 항목 | 내용 | 근거 |
|---|---|---|
| 객체 | Transport를 열고(`EnvitSerialTransport`, `EnvitUdpTransport`, `EnvitTcpTransport`) `EnvitDevice(transport)`를 만든다. 만들 때는 아무것도 보내지 않는다 | `.xml` `T:ENVIT_Protocol.EnvitDevice` |
| 호출 | 모든 Command는 동기 함수다. 요청 하나를 보내고 응답을 기다린다. 여러 Thread에서 불러도 차례로 처리한다. DLL은 다시 보내지 않는다 | 같은 곳 |
| 오류 | `EnvitNakException`(Device가 거부), `EnvitTimeoutException`, `EnvitTransportException`, `EnvitResponseException` | 같은 곳 |
| Log | `EnvitDevice.Trace` Event가 송신, 수신, 버린 Byte를 알린다. Unlock 요청의 Key Byte는 DLL이 가려서 준다 | `.xml` `M:...EnvitAdminCommands.Unlock` |
| 재연결 | DLL은 다시 연결하지 않는다. 끊긴 뒤에는 Transport와 `EnvitDevice`를 새로 만든다 | `ENVIT_Protocol_DLL` Plan N6 |
| Device 검색 | 없다. IP와 Port를 입력받는다 | 같은 Plan N11 |

### 4.3 Link 동작

| Link | 동작 | 근거 |
|---|---|---|
| Serial | 115200 bps, 8-N-1. Port를 닫아도 관리자 Unlock이 유지된다(Lock, 실패한 Unlock, Reset 전까지). 응답 하나가 여러 번의 읽기로 나뉘어 들어오고 DLL의 Trace도 그 조각마다 온다. Protocol Log는 이어진 수신 조각을 한 줄로 보인다 | `.xml` `T:...EnvitAdminCommands`. 조각은 실측(2026-12-02, `COM10`) |
| UDP | 마지막에 보낸 쪽으로 응답한다. 두 Program이 한 Device를 함께 쓸 수 없다. 보낸 쪽이 바뀌면 관리자 영역이 잠긴다 | `ENVIT_Protocol_DLL` Plan E1, E2 |
| TCP | Device가 Server이고 연결은 하나만 받는다. 연결 중 두 번째 연결은 거부된다. 응답 없이 사라진 상대는 약 8 s 뒤에 끊는다. 새 연결은 관리자 영역이 잠긴 상태다 | 같은 Plan E3 |
| Ethernet 기본값 | IP `192.168.0.100`, Port `1000`, UDP. Recovery Mode는 이 값 고정이다 | 같은 Plan §4.4, E10 |
| Reset 뒤 | Device가 시작할 때까지 응답이 없다. PC와 직접 연결한 Ethernet은 PC의 Adapter가 약 2 s 동안 내려간다 | `.xml` `T:...EnvitUdpTransport` |
| Network 적용 | `Eth.Save`, `Eth.Apply`는 설정이 지금과 같으면(`EnvitEthStatus.Pending` false) 연결을 유지하고, 다르면 응답 뒤 최대 3.5 s 안에 새 설정으로 바뀐다. Serial은 영향이 없다 | `.xml` `M:...EnvitEthCommands.Apply` |

### 4.4 대기 시간

| 경우 | DLL Timeout | 화면 처리 |
|---|---|---|
| 일반 Command | 1 s | — |
| 저장(`Sys.SaveUserData`, `Eth.Save`, `Sys.RestoreUserDefaults`) | 5 s (Device는 최대 약 4 s) | 진행 표시, 그 동안 조작을 막는다 |
| Update Start / Finish | 30 s / 10 s | 진행 표시(§7.6) |
| TCP 연결 | 기본 3 s | 연결 중 표시 |

근거: `ENVIT_Protocol_DLL` Plan §4.6, N4.

## 5. 구조

### 5.1 Solution 구성

| Project | 종류 | 내용 | 참조 |
|---|---|---|---|
| `ENVIT_Control` | WPF 실행 파일 | View, ViewModel, 문자열 Resource | `.Core`, `.Transport` |
| `ENVIT_Control.Core` | Class Library | Device 계약(Interface), Model, 연결 Session과 Mode 판정, Polling. WPF와 DLL을 참조하지 않는다 | 없음 |
| `ENVIT_Control.Transport` | Class Library | DLL을 감싸 `.Core`의 계약을 구현한다. DLL 형을 `.Core`의 형으로, DLL Exception을 `.Core`의 Exception으로 바꾼다. DLL 기록값을 갖는다(§4.1) | `.Core`, DLL |
| `ENVIT_Control.Core.Tests` | xUnit | 가상 Device로 Session, 연결 판정, Polling을 검사한다 | `.Core` |
| `ENVIT_Control.Transport.Tests` | xUnit | 변환과 DLL 기록값(Version, SHA-256)을 검사한다 | `.Transport` |
| `ENVIT_Control.Tests` | xUnit | ViewModel을 검사한다 | `ENVIT_Control` |

공통 설정(Version, Nullable, `TreatWarningsAsErrors`)은 Root의 `Directory.Build.props`에 둔다.

### 5.2 원칙

1. DLL을 참조하는 Project는 `ENVIT_Control.Transport` 하나다. ViewModel과 `.Core`는 DLL 형을 쓰지 않는다.
2. DLL 호출은 UI Thread에서 하지 않는다. 통신 전용 Worker가 요청을 차례로 처리하고 결과를 UI Thread로 넘긴다.
3. 사용자의 조작 요청은 Polling 요청보다 먼저 처리한다. 연결이 끊기면 Polling을 멈춘다(요청마다 1 s를 기다리지 않게 한다).
4. 화면의 값은 Device가 응답한 값으로 표시한다. 설정 Command의 응답은 적용된 값이다(Firmware `v00.09.08`부터).
5. Device의 Channel 수, 지원 Mode, 밝기 최대값을 코드에 고정하지 않고 `Sys.GetDevInfo()`의 값을 쓴다.
6. Mode에 따른 기능 노출은 한 곳(Session의 Mode와 Device 상태)에서 판정하고 View는 그 결과만 쓴다.
7. Key는 D6대로 다룬다. Protocol Log에는 DLL이 가린 Byte만 남긴다.

### 5.3 Polling

| 대상 | Command | 쓰는 곳 |
|---|---|---|
| PSU 상태 | `Ps.GetState`, `Ps.GetOutputState` | Main Window의 Channel 이상 표시(두 Mode), PSU Tab |
| PSU 측정 | `Ps.GetMeasureAll` | PSU Tab이 열려 있을 때 |
| 동작 Mode | `Sys.GetOperMode` | LED Control Header |
| Trigger Output Counter | `TrigOut.GetCounters` | Trigger Output 영역의 Trigger State(Admin Mode만, D33). 켜진 Output만 Main Window의 주기(0.5 s)에 함께 읽는다. 읽기는 Output 하나씩이다. User Mode에서는 읽지 않는다 |
| Fan | `Sys.GetFanRpm` | System Tab이 열려 있을 때 |

Main Window의 주기는 0.5 s다(2026-12-02 결정): `Ps.GetOutputState`(`0x9B`: On / Off, 쓰기 진행, 오류, 경고), `Ps.GetState`(`0x97`), `Sys.GetOperMode`(`0xF4`)를 한 번에 읽는다. 밝기는 Device가 스스로 바꾸지 않으므로 연결할 때와 설정한 뒤에만 읽는다. PSU Tab과 System Tab의 주기는 미결이다(P-3). User Mode의 Polling은 사용자 영역 Command만 쓴다.

연결 끊김 감지(D22): UDP는 연결이 끊긴 것을 요청의 Timeout으로만 알 수 있다. 그래서 Polling 요청이(Phase 1은 1 s마다 `Sys.GetOperMode`, Phase 2부터는 0.5 s마다의 상태 읽기) 3번 연속 Timeout이나 Link 오류로 끝나면 끊긴 것으로 본다. Device가 거부(NAK)한 것은 끊김으로 세지 않는다. 상태 읽기 한 번은 요청 여러 개다. 응답 없는 요청이 나오면 그 회의 나머지 요청은 보내지 않고 무응답 1번으로 센다(끊긴 Link에서 주기마다 Timeout을 한 번만 기다린다).

### 5.4 선행 Host Program에서 가져오는 것

| 대상 | 가져오는 것 | 가져오지 않는 것 |
|---|---|---|
| `SFM5_Control` | 화면 구성(Connection, Control, Configuration), Configuration의 Network Tab 배치 | `Protocol\`(Frame 생성과 해석, Transport, DFU Service), Code-behind 구조, Device Address 검색, DAC 화면, Brightness Resolution |
| `ENVIT_Manufacture` | Solution 구조, DLL 참조와 기록 방식, Exception 변환(`ProtocolMainBoardDevice.Call`), Key 입력 방식, 작업 규칙 | Provisioning 기능 |
| `NEVO_Data_Logger` | Channel별 설정 표와 상태 표의 구성 | 측정 기록(CSV, xlsx), Graph, NVM Store, Reboot, Channel별 INH |

## 6. Mode와 연결 판정

### 6.1 Mode별 기능

| 기능 | User Mode | Admin Mode |
|---|---|---|
| Continuous 밝기, On / Off | 가능 | 가능 |
| LED Channel의 PSU 이상 표시 | 표시만 | 표시만 |
| Trigger Output 설정(On / Off, Source, Delay, Pulse, Burst) | 가능 | 가능 |
| Trigger Output의 Retrigger 설정 | 숨김 | 가능 |
| Trigger Output의 상태(Counter, 동작 표시등, Clear) | 숨김 | 가능 |
| Internal Trigger 주파수와 설정 | 가능 | 가능 |
| Data Save | 가능 | 가능 |
| Configuration: Network | 가능 | 가능 |
| Network Tab의 상태 문구(지금 쓰는 설정, Ethernet Cable) | 숨김 | 표시(D38) |
| Configuration: Calibration, Update, Factory, PSU, System | 숨김 | 가능 |
| Message Log | 가능 | 가능 |
| Protocol Log | 숨김 | 가능 |
| 한국어 전환 | 숨김(English) | 가능(D17) |

Mode를 바꾸려면 연결을 끊고 Connection Window에서 다시 연결한다.

### 6.2 Admin Mode 진입

1. Connection Window에서 Link를 고른 뒤 Icon을 3초 길게 누른다.
2. Key 입력 창에서 Key를 입력한다(4 ~ 32 Byte). 입력 형식은 Phase 1 Instruction에서 정한다(본보기: `ENVIT_Manufacture`의 `MasterKeyText`).
3. 연결하고 `Admin.Unlock(key)`를 보낸다. Device가 받아들이면 Admin Mode다.
4. Device가 거부하면(NAK `Invalid`) 알리고 연결을 끊는다. Device는 틀린 Key를 횟수 제한 없이 받으므로 Program도 횟수로 막지 않는다.

- Application은 Master Key와 Device별 Admin Key를 모두 받는다. Bootloader는 Master Key만 받는다(Firmware Plan §6).
- Ethernet은 재연결하면 Device가 잠긴다. Program이 스스로 다시 연결하는 경우(Network 적용 §7.3, Update 뒤 Reset §7.6)에는 메모리의 Key로 다시 Unlock한다.
- Key는 연결(Session)과 함께 둔다. 연결을 끝내거나 끊기면(D22) 지우고, 다음 Admin Mode 진입 때 다시 입력받는다. D6의 범위 안에서 더 일찍 지우는 것이다.
- Admin Mode를 끝낼 때 `Admin.Lock()`을 보낸다. Serial은 Port를 닫아도 Unlock이 유지되기 때문이다(§4.3).

### 6.3 연결 순서와 판정

User Mode:

1. `Sys.GetVersion()`. 응답이 없으면 연결 실패다.
2. `Admin.IsUnlocked()`를 읽고, 열려 있으면 `Admin.Lock()`을 보낸다. 앞선 Admin 연결이 남긴 Unlock을 닫는다.
3. `Sys.GetDevInfo()`로 판정한다(아래 표).
4. `Sys.GetOperMode()`와 각 기능의 조회로 화면을 채운다.

Admin Mode:

1. `Sys.GetVersion()`.
2. `Admin.Unlock(key)`.
3. `AdminSys.GetFwName()`. `PSU_MAIN_BL`이면 Bootloader 상태다.
4. Application이면 User Mode의 3 ~ 4와 같다.

| Device 상태 | 판별 | User Mode | Admin Mode |
|---|---|---|---|
| 정상 | `GetDevInfo`의 LED Channel 수가 1 이상 | 연결 | 연결 |
| 미Provisioning | `GetDevInfo`의 LED Channel 수가 0 | 거부. 지원하지 않는 Model임을 알리고 제조사 문의를 안내 | 거부. 같은 안내 |
| Bootloader | Unlock 뒤 `GetFwName`이 `PSU_MAIN_BL` | 거부. 제조사 문의를 안내 | 연결. Update Tab만 보인다 |
| `v00.09.15` 미만 Application | `GetDevInfo`가 NAK `UnknownCommand`이거나(`v00.09.13` 이하), `GetVersion`의 Version이 `v00.09.15`보다 낮다(`v00.09.14`) | 거부. 제조사 문의를 안내 | 거부. Firmware Version이 낮음을 알린다 |

- User Mode에서는 Bootloader와 낮은 Version Application에 같은 안내를 쓴다. Bootloader와 `v00.09.13` 이하는 `GetDevInfo`에 같은 NAK로 답해 구분할 수 없고, 모두 거부 대상이다.
- Bootloader는 Provisioning 유무를 알려 주지 않는다. 받는 Command가 Version, Reset, Admin, Build Type, FW Name, Update 6개이고 Factory Data를 읽지 않는다(`C:\workspace\PSU_Main_Controller\Bootloader\Core\Src\Protocol\bl_cmd_table.c:41-48`). Provisioning 판정은 Update 뒤 Application이 실행됐을 때 한다(§7.6).
- 거부할 때는 Admin Mode였으면 `Admin.Lock()`을 보낸 뒤 연결을 끊는다.

## 7. 화면 구성

모든 창의 Text 입력 칸은 Text를 끌어다 놓는 동작이 없다(D39). Program이 시작할 때 한 곳에서 끈다.

### 7.1 Connection Window

| 항목 | 내용 |
|---|---|
| Serial | Port 선택과 목록 새로 고침(`EnvitSerialTransport.GetPortNames()`). 속도 선택 없음(D7) |
| Ethernet | UDP / TCP 선택, IP 4칸, Port. 기본값 `192.168.0.100`, `1000` |
| 시작값 | 마지막으로 연결한 설정을 채운다(D24). 설정 파일이 없거나 읽지 못하면 기본값이다 |
| Connect | User Mode로 연결(§6.3) |
| Icon | `resource\icon.png`. 3초 길게 누르면 Key 입력 뒤 Admin Mode로 연결(§6.2) |
| 상태 표시줄 | 대기, 연결 중, 실패 원인, 거부 안내 |

TCP 연결 실패는 원인을 구분해 알린다.

| 실패 | 경우 | 근거 |
|---|---|---|
| 거부 | Device가 UDP Mode이다, Port가 다르다, 또는 다른 Program이 연결 중이다 | 앞의 둘은 실측(2026-12-02, `PSU_MAIN_APP v00.09.14`): 약 2 s 뒤 `ConnectionRefused`. 셋째도 실측(2026-12-02, `v00.09.15`, TCP Mode에서 연결 중 두 번째 연결): `ConnectionRefused`이고 첫 연결은 유지된다(Test Case `v00.03.04` 15) |
| 시간 초과 | 주소에 Device가 없다 | DLL `.xml` `M:...EnvitTcpTransport.#ctor` |
| 도달 불가 | 주소로 가는 Network가 없다 | 같은 곳 |

DLL `.xml`은 UDP Mode와 다른 Port를 시간 초과의 경우로 적고 있으나 실제 Device는 거부로 답한다. DLL 문서의 수정 후보로 `ENVIT_Protocol_DLL`에 알린다(Instruction `v00.00.06` §10).

### 7.2 Main Window

| 영역 | 내용 | Command | `PSU_MAIN_APP v00.09.14`에서 |
|---|---|---|---|
| Top bar | Model 명과 App Version, Data Save, Configuration, 연결 상태 | `GetDevInfo`, `GetVersion`, `Sys.SaveUserData` | 동작 |
| Trigger Input | Trigger Input 수만큼 생성 | Firmware Phase 7 | 비활성(0개) |
| Trigger Output | 2 Channel, Output마다 한 줄인 Table(D33): On / Off, Source, Delay, Pulse, Burst와 Apply / Read / Revert(D30 ~ D33). Admin Mode에는 Retrigger와 Trigger State(Counter와 Clear)가 더 있다 | `TrigOut.*` | 동작 |
| Internal Trigger | 주파수(1 ~ 100000 Hz)와 실제 주파수, Apply. Trigger Header에 둔다(두 Mode, D10) | `IntTrig.GetFreq`, `SetFreq` | 동작 |
| LED Control Header | 현재 동작 Mode | `Sys.GetOperMode` | Continuous |
| Continuous | LED Channel 수만큼: 밝기(0 ~ `BrtMax`), On / Off, PSU 이상 표시 | `Led.*ContBright`, `Led.*ContOnOff` | 동작 |
| Strobe | 지원 Mode일 때 활성 | Firmware Phase 10 | 비활성 |
| Sequential | 지원 Mode일 때 활성 | Firmware Phase 10 | 비활성 |
| Log | Message Log, Protocol Log(Admin Mode만). 접고 펼 수 있다. Scroll 위치는 D29 | `EnvitDevice.Trace` | 동작 |

- Column 비율은 UI 초안을 따른다: Trigger Input 1 : Trigger Output 1, Continuous 2 : Strobe 4 : Sequential 4.
- 영역의 활성 여부는 `GetDevInfo`의 Trigger Input 수, Trigger Output 수, Motor 수, Mode Mask로 정한다. 지원하지 않는 영역은 자리를 두고 흐리게 보인다(D23).
- Admin Mode의 Top bar에는 언어 전환(EN / KO)이 더 있다(D17).
- Data Save는 User Data 전체를 저장한다: Network 설정, PSU 목표값, 밝기, Calibration, 출력 복원 설정, Trigger 설정, 현재 Mode와 켜진 출력(`.xml` `M:...EnvitSysCommands.SaveUserData`).
- PSU 이상 표시(D11): Channel 이름 옆에 표시를 두고 Tool Tip과 Message Log에 원인을 적는다. 판정은 `ChannelHealth.Of` 한 곳에서 한다. Error: Device 이상 상태(`Abnormal`이 `None`이 아님, 모든 Channel), `Usable`이 아닌 Channel, `Lost`인 Channel, `Ps.GetOutputState`의 `Error`가 선 Channel. Warning: VERIFY 진행 중(모든 Channel), `Warn`이 선 Channel. 여러 가지가 겹치면 이 순서의 앞의 것을 보인다. Device 전체의 상태는 Message Log에 한 줄로, Channel의 상태는 바뀔 때 한 줄씩 적는다. `Ps.GetState`의 `Fault` Mask는 쓰지 않는다(정전류 동작 같은 정상 운용의 Bit도 들어 있다). 밝기 0에서 출력이 꺼진 것(D25)과 쓰기 진행 중(`Pending`)은 이상으로 보지 않는다.
- Continuous On / Off(D20): `Led.SetContOnOff`는 `Ps.SetOnOff`와 같은 출력을 켜고 끄며, 보낼 때 Device가 Continuous Mode로 들어간다. 전류 한계를 설정하지 않은 Channel처럼 PSU 출력을 켤 수 없는 상태면 Device가 거부한다. 거부되면 표시를 Device의 값으로 되돌리고 원인을 Message Log에 적는다.
- Trigger Output(D30 ~ D33): Source는 Internal 또는 Trigger Input 1 ~ 32이고 Device가 가진 Trigger Input만 항목으로 보인다(`v00.09.15`는 0개라 Internal뿐). On / Off는 누를 때 바로 보내고(`TrigOut.SetOnOff`), 나머지 값은 Apply로 한 번에 보낸다. Delay와 Pulse는 µs로 보인다(Device 단위 0.1 µs). 설정할 수 있는 값은 Delay 0.0 ~ 1000.0 µs, Pulse 0.1 ~ 1000.0 µs다(D32. Device의 범위는 6553.5 µs까지), Burst는 1 ~ 65535다. User Mode에서는 Retrigger를 보이지 않고 Apply가 Device의 Retrigger 값을 그대로 다시 보낸다. Device는 설정을 받을 때마다 진행 중인 Burst를 중단하므로 고친 값이 없으면 보내지 않는다. Counter는 Admin Mode에서만 읽고 보이며, 켜진 Output만 주기적으로 읽는다(§5.3, D33).

### 7.3 Configuration Window

| Tab | Mode | 내용 | Command |
|---|---|---|---|
| Network | User, Admin | IP, Subnet Mask, Gateway(각각 4칸, D37), MAC(읽기 전용), Port, Mode(UDP / TCP). Apply, Save, Read, Revert, Close(D36). Admin Mode에는 지금 쓰는 설정과 Ethernet Cable 상태의 문구가 더 있다(D38) | `Eth.*` |
| Calibration | Admin | Channel별 Continuous Calibration Point 조회와 설정 | `Sys.GetContCal`, `SetContCal` |
| Update | Admin | Firmware Image 선택, 검사, 전송, 진행 표시(§7.6) | `AdminDfu.*`, `EnvitAdminFirmwareImage` |
| Factory | Admin | Board 정보, Channel 구성, Mode Mask, Fan Mask, Factory Data 상태, Build Type, FW Name, Admin Key 유무. 조회만(D14) | `AdminSys.Get*`, `HasAdminKey` |
| PSU | Admin | §7.4 | `Ps.*`, `AdminPs.*` |
| System | Admin | §7.5 | `Sys.*`, `Ps.EmergencyStop` |

- Configuration Window는 Main Window와 함께 조작한다(D34). Mode가 보여야 하는 Tab은 모두 이름을 보이고 구현 전의 Tab은 누를 수 없다(D35). Bootloader 상태에서는 Update Tab이 생길 때까지 Configuration Button이 꺼져 있다.
- Network Tab의 값은 고치는 것만으로는 보내지 않고 고친 칸을 표시한다. Apply와 Save가 고친 값을 `Eth.SetAll`로 보낸 뒤 `Eth.Apply` 또는 `Eth.Save`를 보낸다(D36). 보내기 전에 Device와 같은 규칙으로 값을 검사한다. Ethernet으로 연결 중이고 새 주소가 PC의 Adapter에서 닿지 않으면 적용 전에 경고한다.

Network Tab의 적용 절차:

1. Apply 또는 Save 전에 `Eth.GetStatus()`의 `Pending`을 읽는다.
2. `Pending`이 false면 Command만 보내고 연결을 유지한다.
3. `Pending`이 true이고 Ethernet으로 연결 중이면, 연결이 끊긴다는 것을 알리고 확인을 받는다.
4. Command를 보낸 뒤 새 설정에 맞는 Transport를 새로 열고 `Sys.GetVersion()`이 응답할 때까지 다시 시도한다. Admin Mode면 다시 Unlock한다.

- Apply는 RAM의 설정을 저장하지 않고 적용한다. Reset하면 저장된 설정으로 돌아간다.
- Save는 Network만이 아니라 User Data 전체를 저장한다. 다른 영역에서 RAM에만 바꾼 값도 함께 저장된다는 것을 Tab에 적는다.
- Calibration은 Protocol에서 사용자 영역이지만 화면에서는 Admin Mode에만 보인다(D12).

### 7.4 PSU Tab

| 구성 | 내용 | Command |
|---|---|---|
| Device 상태 | VERIFY 상태와 결과, Inhibit 원인, GINH, 이상 원인, SMPS 상태 | `Ps.GetState` |
| Channel 표 | LED Channel 수만큼: Model, S/N, Revision, 모듈 한계(기본 / 최대 전압, 최대 전류), 전압 목표, 전류 한계, On / Off, 측정값(전압, 전류, 전력, 온도), 상태 | `AdminPs.GetVerifyChannel`, `Ps.GetModuleInfo`, `Ps.GetOutput`, `Ps.SetOutput`, `Ps.SetOnOff`, `Ps.GetMeasureAll`, `Ps.GetOutputState` |
| SMPS 행 | 정보와 측정값. 설정은 없다 | `Ps.GetModuleInfo(ChannelSmps)`, `Ps.GetMeasureAll` |
| Fault 해제 | Channel별, 전체 | `Ps.ClearFaults` |
| VERIFY 재실행 | 확인 창 뒤 실행. 끝날 때까지 상태를 읽는다 | `AdminPs.RunVerify`, `AdminPs.GetVerifySummary` |

- 전압과 전류의 단위는 1/100 V, 1/100 A다. 입력 범위는 `Ps.GetModuleInfo`의 한계로 막는다.
- 전류 한계를 설정하지 않은 Channel은 켤 수 없다(`.xml` `M:...EnvitPsCommands.SetOnOff`).
- 이 Tab의 On / Off와 Main Window의 Continuous On / Off는 같은 출력이다(D20). 이 Tab은 `Ps.SetOnOff`를 쓰므로 동작 Mode를 바꾸지 않는다. 한쪽에서 바꾼 상태는 Polling(§5.3)으로 다른 쪽에 반영한다.
- VERIFY 재실행은 모든 출력을 Inhibit하고 출력 목표값과 On 요청, 비상 정지를 지운다. 확인 창에 이 내용을 적는다.
- `NEVO_Data_Logger`의 기능 중 넣지 않는 것: All Off, NVM Store(Data Save가 대신한다), Reboot, Channel별 INH(이 Device는 전체 공통 GINH만 있고 Host가 조작하지 못한다), 측정 기록, Graph. Factory 기대값 적용(`AdminPs.ApplyExpected`)도 넣지 않는다(D14).

### 7.5 System Tab

| 항목 | 내용 | Command |
|---|---|---|
| Fan | 설치된 Fan, 속도 설정(0 ~ 100 %), RPM, 상태. 속도는 저장되지 않는다 | `Sys.GetFanCh`, `GetFanSpeed`, `SetFanSpeed`, `GetFanRpm` |
| 출력 복원 | 시작할 때 저장된 출력을 켤지의 설정과 마지막 복원 결과 | `Sys.GetOutRestore`, `SetOutRestore` |
| 기본값 복원 | 확인 창 뒤 실행. 모든 출력을 끄고 User Data 전체를 기본값으로 되돌려 저장한다. Network 설정도 기본값이 된다 | `Sys.RestoreUserDefaults` |
| 비상 정지 | 확인 창 뒤 실행. 모든 출력을 즉시 Inhibit한다. VERIFY 재실행이나 Reset 전까지 출력을 켤 수 없다 | `Ps.EmergencyStop` |

Trigger 진단과 System Delay(`AdminTrig.*`)를 넣을지는 미결이다(P-6).

### 7.6 Update

Application 상태의 절차:

1. Image 파일을 고르고 `EnvitAdminFirmwareImage.Parse`로 검사한다.
2. 시작 전에 알린다: 모든 LED 출력이 꺼지고, Reset 전까지 출력을 켤 수 없다.
3. `AdminDfu.Update(image, progress, token)`를 Worker에서 실행하고 진행을 표시한다.
4. 끝나면 `Sys.Reset()`을 보내고 `Sys.GetVersion()`이 응답할 때까지 기다린다. Ethernet은 Transport를 새로 연다.
5. 다시 Unlock하고 Version과 FW Name으로 적용 여부를 확인한다. 전송이 끝난 것은 기록만 된 것이고, 적용은 Bootloader가 다음 Reset 때 한다(`.xml` `T:...EnvitAdminDfuCommands`).

Bootloader 상태의 절차:

1. Admin Mode로 연결한다. Unlock이 실패하면 Recovery 상태의 Device는 Master Key만 받는다는 것을 함께 알린다. Recovery Mode의 Ethernet은 UDP `192.168.0.100:1000` 고정이다.
2. Update Tab만 보인다. 위 1, 3, 4와 같이 진행한다.
3. 다시 연결해 Unlock한 뒤 `GetFwName`으로 Application이 실행됐는지 확인한다.
4. `GetDevInfo`로 판정한다(§6.3). 미Provisioning이면 Update 결과를 알린 뒤 연결을 끊는다.

Update는 Factory Data와 User Data 영역을 바꾸지 않는다(Firmware Plan §6).

## 8. Test

| 구분 | 내용 |
|---|---|
| 자동 검사 | `dotnet build`(경고 0, 오류 0), `dotnet test`. 가상 Device(`.Core`의 Device 계약 구현)로 연결 판정, Mode별 노출, Polling, 재연결 절차를 검사한다 |
| 장비 검사 | Main Board와 Serial, UDP, TCP로 통신한다. 저장과 Update처럼 Device 상태를 바꾸는 검사는 Instruction에서 정한 것만 한다 |
| 수동 검사 | 화면 조작과 표시, Cable 분리, 전원 차단 |

검사 항목과 판정 기록은 Version별 Test Case에 둔다(D2).

## 9. 저장소 구조

```
ENVIT_Control/
├─ CLAUDE.md                      작업 규칙
├─ .gitignore, .gitattributes
├─ Directory.Build.props          공통 설정과 Version
├─ ENVIT_Control.slnx
├─ DLL/                           Protocol DLL (CS/Full만 저장소에 넣는다, D19)
├─ resource/                      Icon
├─ Tools/                         md2html.py (문서 읽기용 사본)
├─ Publish/                       Version별 배포 산출물 (저장소에 넣지 않는다)
├─ ENVIT_Control/                 WPF 실행 파일
├─ ENVIT_Control.Core/
├─ ENVIT_Control.Transport/
├─ ENVIT_Control.Core.Tests/
├─ ENVIT_Control.Transport.Tests/
├─ ENVIT_Control.Tests/
└─ Prompt/
   ├─ Plan/                       이 문서, 개정 이력, previous/
   ├─ UI_Draft/                   개발자 UI 초안
   ├─ Instruction/Phase_vMM.mm/
   ├─ TC/Phase_vMM.mm/
   └─ Summary/Phase_vMM.mm/
```

저장소 초기화와 Branch 구성은 Phase 0에서 한다(D19, `Prompt/Instruction/Phase_v00.00/v00.00.01_Set_up_repository_and_solution_structure.md`).

## 10. 검토 항목

### 10.1 남은 항목

P-1(Tool Name), P-2(저장소), P-5(LED On / Off와 PSU 출력), P-7(연결 끊김 뒤 처리), P-4(User Mode의 Trigger Output Source)는 2026-12-02에 정해져 §3의 D18, D19, D20, D22, D30으로 옮겼다. 번호는 다시 쓰지 않는다.

| # | 항목 | 내용 | 정하는 때 |
|---|---|---|---|
| P-3 | Polling 주기 | Main Window는 0.5 s로 정했다(§5.3). 남은 것: PSU Tab의 측정값과 System Tab의 Fan 주기 | Phase 5(PSU Tab), Phase 6(System Tab) |
| P-6 | Trigger 진단 | `AdminTrig.GetDiag`, `Get/SetSysDelay`를 System Tab에 넣을지 | Phase 6 |
| P-8 | 배포 형식 | Program 하나를 배포하는 것은 정해졌다(D21). 남은 것: 단일 실행 파일(Single-file)로 묶을지, .NET Runtime을 함께 넣을지, 설치 Program을 둘지 | 첫 배포 전 |
| P-9 | Firmware와 DLL의 확정 Version | Firmware `v00.10.00` Merge와 Protocol 문서, DLL 배포 Package가 나오면 §4.1을 고친다 | 나올 때 |
| P-10 | User Mode의 언어 전환 | 한국어 전환을 User Mode에도 둘지, 둔다면 고른 언어를 저장할지(D17) | Admin Mode에서 써 본 뒤 |

### 10.2 확정된 항목

| # | 항목 | 결정 |
|---|---|---|
| R1 | Ethernet Transport | DLL의 `EnvitUdpTransport`, `EnvitTcpTransport`를 쓴다. 직접 구현하지 않는다(DLL `v00.09.01`) |
| R2 | Channel 수 조회 | `Sys.GetDevInfo()`(`0xF3`, 사용자 영역)로 읽는다(Firmware `v00.09.14`) |
| R3 | Recovery | 별도 API가 없다. Bootloader가 같은 `AdminDfu` Command를 받는다. 별도 Recovery Window를 두지 않고 Update Tab으로 처리한다(§7.6) |
| R4 | Brightness Resolution | 없다. 밝기는 0 ~ 1023 고정이고 최대값은 `GetDevInfo`의 `BrtMax`로 읽는다(Firmware `v00.09.12`) |
| R5 | Device Address 검색 | 없다. Frame에 `[ADDR]`가 없고 Device 검색 Command도 없다 |
| R6 | Bootloader의 Provisioning 확인 | 할 수 없다. Update 뒤 Application에서 판정한다(§6.3) |
| R7 | 미Provisioning Board의 Firmware Download | 이 Program에 넣지 않는다. `ENVIT_Manufacture`에 추가한다(개발자 결정 2026-12-01) |

## 11. 개발 단계

Version은 `v00.00.01`에서 시작한다. Phase 하나가 `develop` Merge 하나이고 Merge 때 minor를 올린다(D2). Phase 0은 따로 Merge하지 않고 Phase 1 흐름의 첫 Version(`v00.00.01`)으로 둔다. Phase 1이 끝날 때의 Merge가 `v00.01.00`이다(`ENVIT_Manufacture`, `PSU_Main_Controller`와 같은 방식). `feature` Branch 이름은 `feature/CTRL_vMM.mm.pp`다.

| Phase | 내용 | 완료 기준 |
|---|---|---|
| 0 | git 초기화, `CLAUDE.md`, Solution 구성(§5.1), `Directory.Build.props`, DLL 참조와 기록값, Test Project. Version `v00.00.01` | Build와 Test가 통과하고 DLL Version과 SHA-256 검사가 있다 |
| 1 | Connection Window(Serial / UDP / TCP, Key 입력, 연결 판정), Main Window 틀(동적 Layout, Top bar, Log), 가상 Device | 정상, 미Provisioning, Bootloader, 낮은 Version Device의 판정이 §6.3과 같다. 두 Mode의 노출이 §6.1과 같다 |
| 2 | LED Control의 Continuous, PSU 이상 표시, Data Save | Channel 수에 맞는 UI로 밝기와 On / Off가 동작한다 |
| 3 | Trigger Output, Internal Trigger | 2 Channel 설정과 Counter, Admin Mode의 주파수 설정이 동작한다 |
| 4 | Configuration 틀과 Network Tab | 설정 변경 뒤 새 주소로 다시 연결된다. UDP와 TCP 전환이 된다 |
| 5 | PSU Tab | §7.4의 설정, 조회, Fault 해제, VERIFY 재실행이 동작한다 |
| 6 | Calibration, Update, Factory, System Tab | Application과 Bootloader 상태에서 Update가 되고 §7.6의 판정이 동작한다 |
| 7 이후 | Firmware Phase 7 ~ 10에 맞춰 Trigger Input, Sequential, Motor, Strobe | Firmware와 DLL이 나온 뒤 범위를 정한다 |

### Phase 1의 구성 (범위 검토 2026-12-02, 연속 진행)

| Version | 내용 | 검사 |
|---|---|---|
| `v00.00.02` | `.Core`: Device 계약, Model, Link 설정, Key 글자 검사, 연결 순서와 판정(§6.3), 가상 Device | 자동 |
| `v00.00.03` | `.Transport`: DLL Wrapper(Exception 변환, Trace), Serial / UDP / TCP 열기, TCP 실패 원인 구분 | 자동 |
| `v00.00.04` | `.Core`: Session과 통신 Worker(조작 우선, 끊김 감지), Message Log와 Protocol Log, 연결 설정 파일 | 자동 |
| `v00.00.05` | 다국어와 화면 Style, Connection Window, Key 입력 창, Icon 3초, 거부 안내 | 자동, 수동 |
| `v00.00.06` | Main Window 틀: Top bar, 동적 Layout, Log, 연결 끊기, Admin Mode의 언어 전환 | 자동, 수동, 장비 |

- 장비 검사는 마지막 Version(`v00.00.06`)에서 한 번에 한다(`CLAUDE.md` §5.6 규칙 C). 시작 전에 개발자에게 알리고 장비 준비를 확인받는다. Phase 1은 Device에 저장하는 Command를 보내지 않는다.
- 범위 검토의 결정: D17(언어), D22(연결 끊김), D23(지원하지 않는 영역), D24(연결 설정 저장).
- 파일 형식: `settings.json`(D24)이 이 Phase에서 처음 생긴다.
- Device와 DLL 동작에서 오는 한계(규칙 A): User Mode에서 Bootloader와 낮은 Version Application을 구분하지 못한다(§6.3). UDP의 끊김은 Timeout으로만 안다(§5.3). Device 검색이 없다(R5).

### Phase 2의 구성 (범위 검토 2026-12-02, 연속 진행)

| Version | 내용 | 필요한 것 |
|---|---|---|
| `v00.01.01` | Device 계약 추가(밝기, On / Off, PSU 상태, 저장), 가상 Device 확장, 상태 Polling | DLL `0.10.1` |
| `v00.01.02` | Continuous 영역: Channel별 밝기와 On / Off, All 줄, 거부 처리 | DLL `0.10.1` |
| `v00.01.03` | Data Save | DLL `0.10.1` |
| `v00.01.04` | PSU 이상 표시, DLL 교체, Phase 2의 장비 검사 | 새 DLL, Firmware `v00.09.15` |
| `v00.01.05` | 수정: Log의 Scroll 위치(D29). `v00.01.04` Commit 뒤 개발자 QA에서 나온 것 | — |

- `v00.01.03`까지 진행하고 멈춘다. `v00.01.04`는 새 DLL이 `DLL\`에 들어온 뒤 시작한다(개발자 결정 2026-12-02).
- 범위 검토의 결정: D25(On / Off 표시), D26(밝기 입력), D27(전체 조작), D28(Data Save), Main Window의 Polling 주기(§5.3).
- PSU 이상 표시의 정의(D11)는 `v00.01.04`에서 정했다(§7.2): Error와 Warning의 두 단계. Firmware가 Warning과 Error에 어떤 조치를 할지는 Firmware에서 미결이다(Firmware Plan R28). 조치가 정해지면 표시의 단계를 다시 본다.
- 장비 검사는 마지막 Version에서 한 번에 한다. 출력을 실제로 켜는 검사와 Flash에 쓰는 Data Save 검사가 있으므로 시작 전에 알리고 허락받은 항목만 한다.
- Device와 DLL 동작에서 오는 한계(규칙 A): 설정 Command는 Module에 쓰기 전에 ACK된다. 쓰기의 결과는 `0x9B`로만 알 수 있어 `v00.01.04` 전에는 On 요청과 실제 출력의 차이로만 보인다. `Led.SetContBrightAll`은 쓸 수 있는 Channel이 하나도 없으면 거부된다. 전체 On / Off는 Continuous Mode로 들어가는 `Led.SetContOnOff`를 Channel마다 보낸다(전체용 Command `0x99`는 Mode를 바꾸지 않는다).

### Phase 3의 구성 (범위 검토 2026-12-02, 연속 진행)

| Version | 내용 | 필요한 것 |
|---|---|---|
| `v00.02.01` | Device 계약 추가(Trigger Output 설정, Counter, Internal Trigger 주파수), 가상 Device 확장, 연결 때 읽기 | DLL `0.10.2` |
| `v00.02.02` | Trigger Output 영역: On / Off, Source, Retrigger, Delay, Pulse, Burst, Apply | — |
| `v00.02.03` | Counter 표시와 Clear, 주기 읽기 | — |
| `v00.02.04` | Internal Trigger 주파수(두 Mode), Phase 3의 장비 검사 | Firmware `v00.09.15` |
| `v00.02.05` | 변경: Trigger Output 영역을 Table 형식으로, Delay / Pulse 1 ms 제한, Retrigger와 Trigger State는 Admin Mode만(D32, D33). `v00.02.04` Commit 뒤 개발자 QA에서 나온 것 | — |
| `v00.02.06` | 변경: 머리글 `CH`, Button을 Apply / Read / Revert로(Read 추가, D33). `v00.02.05` Commit 뒤 개발자 QA에서 나온 것 | — |

- 범위 검토의 결정: D10(Internal Trigger를 두 Mode에서 설정, 바뀜), D30(Source, P-4), D31(Apply). QA에서 더한 결정: D32(Delay / Pulse 1 ms 제한), D33(Table 형식, Retrigger와 Trigger State는 Admin Mode만).
- 파일 형식: 새로 생기거나 바뀌는 것이 없다.
- 장비 검사는 마지막 Version에서 한 번에 한다. Trigger Output을 켜면 TROUT1 / TROUT2 단자에 실제 Pulse가 나가므로, 그 검사 전에 멈추고 알린 뒤 허락받은 항목만 한다. 주파수는 낮은 값으로만 한다(100 kHz 근처의 부하는 Firmware에서 실측 전이다, Firmware Plan R26).
- Device와 DLL 동작에서 오는 한계(규칙 A): 설정 Command는 값이 같아도 Trigger Output을 다시 설정하고 진행 중인 Burst를 중단한다(`.xml` `T:...EnvitTrigOutCommands`). Trigger Input Source는 `Unsupported`로 거부된다. 읽기는 Output 하나씩이다(DLL / Firmware 변경 후보: 읽기에도 `Both`). Internal Trigger 주파수는 Output 2개가 함께 쓰고 실제 주파수가 설정값과 다를 수 있다. Retrigger가 Restart이고 Burst가 Trigger 주기보다 길면 Burst가 끝나지 않는다(화면에 안내를 보인다). 설정은 RAM에 있고 Data Save를 해야 남는다.

### Phase 4의 구성 (범위 검토 2026-12-02, 연속 진행)

| Version | 내용 | 필요한 것 |
|---|---|---|
| `v00.03.01` | Device 계약 추가(Network 설정 읽기 / 쓰기, 상태, Apply, Save), 값 검사 규칙, 가상 Device 확장 | DLL `0.10.2` |
| `v00.03.02` | 다시 연결: 적용 뒤 새 Link를 열고 응답을 기다린다. Admin Mode의 다시 Unlock, 연결 설정 파일 갱신 | — |
| `v00.03.03` | Configuration Window 틀(Mode별 Tab)과 Network Tab 화면 | — |
| `v00.03.04` | Apply / Save의 확인과 진행 표시, 다시 연결 실패 처리, Phase 4의 장비 검사 | Firmware `v00.09.15` |
| `v00.03.05` | 변경: Network Tab의 주소 3개를 4칸 입력으로, 상태 문구는 Admin Mode만(D37, D38). `v00.03.04` Commit 뒤 개발자 QA에서 나온 것 | — |
| `v00.03.06` | 변경: 모든 Text 입력 칸의 끌어다 놓기를 끈다(D39). 개발자의 수동 검사(2026-12-03)에서 나온 것 | — |

- 범위 검토의 결정: D34(Configuration Window를 Main Window와 함께 조작), D35(구현 전의 Tab은 비활성), D36(Network Tab의 Button). QA에서 더한 결정: D37(주소 4칸 입력), D38(상태 문구는 Admin Mode만), D39(Text 입력 칸의 끌어다 놓기를 끈다).
- 파일 형식: `settings.json`의 형식은 바뀌지 않는다. 새 설정으로 다시 연결되면 값만 갱신한다(D24).
- 장비 검사는 마지막 Version에서 한 번에 한다. Network 설정을 바꾸는 검사(TCP 전환, IP 변경)는 RAM의 설정을 바꿨다가 되돌리며, 시작 전에 알리고 허락받은 항목만 한다. Save(Flash 기록)는 허락받은 경우에만 한다. Phase 1의 보류(TCP 연결, 두 번째 연결 거부)를 여기서 한다. 결과와 실측한 시간은 Test Case `Prompt/TC/Phase_v00.03/v00.03.04_Add_network_apply_and_save.md` §2, §3에 있다.
- Device와 DLL 동작에서 오는 한계(규칙 A): 바뀐 설정을 적용하면 응답 뒤 Ethernet Link가 끊기고 최대 3.5 s 안에 새 설정이 된다. UDP는 끊김을 알리지 않는다(Program이 다시 연결한다, §7.3). 다시 연결하면 관리자 영역이 잠겨 메모리의 Key로 다시 Unlock한다(§6.2). Device는 Gateway와 Subnet의 관계, PC에서 닿는지를 검사하지 않는다(잘못 넣으면 Serial로 고쳐야 한다). Apply는 RAM에만 적용하고 Save는 User Data 전체를 저장한다. TCP는 연결을 하나만 받는다. MAC은 읽기 전용으로 둔다(`Eth.SetMac`은 쓰지 않는다).

### 의존 관계

| Phase | 선행 | 장비 검사에 필요한 것 |
|---|---|---|
| 0 | 없음 | 없음 |
| 1 | 0 | Main Board(Provisioning된 것과 안 된 것), Serial Cable, Ethernet, Key |
| 2 ~ 3 | 1 | Provisioning된 Main Board와 Channel Board |
| 4 | 1 | Ethernet |
| 5 | 2 | PSU Module이 장착된 Chassis, Key |
| 6 | 4 | Key, Firmware Image |
| 7 이후 | 6 | Firmware Phase 7 이후의 Firmware와 DLL |

# ENVIT_Control 작업 규칙

이 저장소에서 작업할 때 항상 지킨다. 개발 계획은 `Prompt/Plan/Implementation Plan.md`가 기준이다. 아래에서 "Plan"은 이 문서를 가리킨다.

이 규칙은 `ENVIT_Manufacture`의 `CLAUDE.md`를 Program 하나, Module 구분 없는 저장소에 맞게 옮긴 것이다(Plan D2). 맞지 않는 점이 생기면 개발자 결정으로 고친다.

## 1. Version

- Major, minor, patch 세 자리로 나누고 `MM:mm:pp` 형식(각 두 자리)으로 지정한다. 예: `01:03:02`
- Git Tag와 Commit 제목에는 `:`을 쓸 수 없거나 불편하므로 `vMM.mm.pp`로 적는다. 예: `01:03:02` → `v01.03.02`
- Program은 하나이고 Version도 하나다. Tool Name은 `ENVIT_Control`이다(Plan D18). 화면에 보이는 이름은 `ENVIT Control`이다.

| 항목 | 형식 |
|---|---|
| Commit 제목 | `[ENVIT_Control vMM.mm.pp] 요약` |
| Tag | `ENVIT_Control_vMM.mm.pp` |

- Tag는 Annotated Tag로 만든다(`git tag -a <Tag> <Commit> -m "<메시지>"`). 메시지는 `ENVIT_Control vMM.mm.pp (<단계>)` 한 줄이다. 단계는 `develop` Merge면 `Phase <번호>`(예: `ENVIT_Control v00.01.00 (Phase 1)`), `main` 배포면 `Release`, hotfix면 `Hotfix`로 적는다. Lightweight Tag(`-a` 없음)는 만들지 않는다.
- Version은 Root의 `Directory.Build.props`의 `<Version>`에 `Major.Minor.Patch`(앞의 0 없이, 예: `0.1.2`)로 정의한다. 모든 Project가 이 값을 쓰고, 화면에는 `vMM.mm.pp`로 표시한다.

## 2. Branch (gitflow)

| Branch | 용도 |
|---|---|
| `main` | 배포 단계 |
| `develop` | 기능 구현 완료 |
| `feature/*` | 기능 구현 개발. 이름은 `feature/CTRL_vMM.mm.pp`(예: `feature/CTRL_v00.00.01`) |
| `release/*` | 배포 전 QA 진행 단계 |
| `hotfix/*` | 배포 단계에서 Bug 발생 시 Issue 처리. `main`에서 생성 |

## 3. 작업 시 준수 사항

1. **Push는 하지 않는다.** `git add`와 Commit Message 작성(Commit)까지만 진행할 수 있다. 최종 Push는 반드시 개발자가 확인 후 수동으로 한다. Push 명령을 실행하지 말고, 필요하면 개발자에게 안내만 한다.
2. 기능 구현은 `feature` Branch에서 한다. `main`, `develop`, `release`에 직접 Commit하지 않는다(예외: 저장소 초기화 `[Init]` Commit 1회). `feature` Branch에서 Commit할 때마다 patch를 1 올린다. Version 하나는 Commit 하나로 남긴다(§5.2).
3. 큰 틀에서 같은 계열의 기능 구현이 끝나면 개발자 자체 QA 후 `develop`으로 Merge한다. Merge할 때 minor를 1 올리고 patch는 `00`으로 되돌린다.
4. 배포 전에는 그때까지의 `develop`을 `release` Branch로 Merge한다. Version은 올리지 않는다. 이 단계의 QA는 개발 주체가 아닌 제삼자가 한다.
5. `release`에서 QA를 통과하면 `main`으로 Merge한다. 이때 Major를 1 올리고 minor와 patch는 `00`으로 되돌린다.
6. `main` 단계에서 Bug가 나오면 아래 순서로 처리한다.
   1. Issue를 Report한다(Bug 내용, 발생 Version, 재현 방법).
   2. 배포된 `main`(해당 Tag)에서 `hotfix/*` Branch를 만든다. `develop`에서 만들지 않는다.
   3. 해당 Bug만 수정한다. 다른 기능 변경을 섞지 않는다.
   4. 개발 주체가 아닌 제삼자에게 해당 Bug 범위의 QA를 받는다.
   5. 통과하면 `main`으로 Merge하고 **patch를 1 올려** Tag를 붙인다(예: `ENVIT_Control_v01.00.00` → `ENVIT_Control_v01.00.01`). Major와 minor는 올리지 않는다.
   6. 같은 수정을 `develop`에도 Merge한다. 진행 중인 `release` Branch가 있으면 그쪽에도 반영한다.
   7. `hotfix` Branch를 정리하고 Issue를 닫는다.

`main`의 patch(배포 후 수정 횟수)와 `feature` Branch의 patch(개발 중 Commit 횟수)는 서로 다른 흐름이다. hotfix를 `develop`에 Merge할 때 `develop` 쪽 Version은 바꾸지 않는다.

Merge, Version 올림, Branch 생성·삭제는 개발자가 요청했을 때만 한다. Commit할 때는 위 규칙에 따른 다음 Version을 Commit 제목과 `Directory.Build.props`에 함께 반영한다.

언어 규칙:

- Commit Message(제목과 본문)는 영문으로 작성한다. 예: `[ENVIT_Control v00.00.01] Set up repository and solution structure`
- Commit Message에 `Co-Authored-By` 같은 공동 작성자 Trailer를 넣지 않는다. Pull Request 본문의 생성 도구 표기도 넣지 않는다.
- 저장소 안에 새로 만드는 파일과 Directory의 이름은 영문으로 짓는다. 문서 본문의 언어는 §5.4를 따른다.
- 사용자에게 보이는 UI 문자열은 Code에 직접 쓰지 않고 `.resx`에만 둔다. 기본 언어는 English(`Strings.resx`), 한국어는 `Strings.ko.resx`다(Plan D17). Product 이름(`ENVIT Control`)과 Version은 번역하지 않는다.
- 이름 Prefix: Solution, Project, Namespace에는 `ENVIT_Control`을 쓴다(Plan §5.1).

Key 취급(Plan D6):

- Master Key와 Admin Key는 저장소, 실행 파일, 설정 파일, Log, 문서, Test Code 어디에도 적지 않는다. Test에는 가상 Device의 임의 값만 쓴다.
- 장비 검사에 Key가 필요하면 개발자가 Program에 직접 입력한다.

## 4. 개발 단계와의 대응

- Plan §11의 각 Phase가 "같은 계열의 기능" 한 묶음이다.
- Phase 0은 따로 Merge하지 않고 Phase 1 흐름의 첫 Version(`v00.00.01`)이다. 새 Phase는 `develop`의 마지막 Version(`vMM.mm.00`)에서 Branch를 만들어 `vMM.mm.01`부터 시작한다. Phase는 한 번에 하나만 진행한다.
- `feature` Branch는 Instruction 하나(대상 Version 하나)마다 만든다. Branch 이름의 Version은 Instruction의 대상 Version이다. Commit 전에 Test Case에서 실패하면 Local에서 고쳐 같은 Commit에 담는다(§5.2). Commit 후 보류 항목 수행에서 실패하면 수정은 다음 patch의 Commit으로 남긴다.
- 다음 Version의 Branch는 직전 Version이 Test Case를 통과(Summary 작성)하고 Commit된 뒤 직전 Version Branch의 끝에서 만든다.
- Phase의 마지막 Version이 통과하면 그 Branch를 `develop`으로 Merge하면서 minor가 1 오른다.
- Phase 완료 시 `develop` Merge:
  1. `develop`에서 `--no-ff` Merge Commit에 minor 올림을 함께 담는다. 제목 `[ENVIT_Control vMM.mm.00] Merge Phase <번호> into develop`, Tag `ENVIT_Control_vMM.mm.00`.
  2. 그 Version의 Release Build 결과(`dotnet publish`)와 Test Case 문서, Build 기록을 Project Root의 `Publish/<Tag>/`에 보관한다(§5.5).

## 5. 문서 작성

### 5.1 문서의 역할

| 문서 | 역할 | 작성 시점 |
|---|---|---|
| Plan | Project 전체의 개발 방향 | 시작 전에 작성한다. 이후 구현 중 받은 자료나 확인 결과로 **Version과 무관하게 기준이 바뀌면** 그때 고친다 |
| Instruction | 현재 기준으로 다음에 구현할 기능의 작업 지시서: 구현 목표, 설정값, 절차, 완료 기준, 미결 항목 | 해당 Version 구현 착수 전 |
| Test Case | Instruction으로 작업한 Version이 정상 동작하는지 확인할 검사 항목 List와 결과 | 해당 Version 구현 후 |
| Summary | Test Case를 통과한 Version의 기능 요약 | Test Case 통과 후, 다음 Version 작업으로 넘어가기 전. 통과하지 못한 Version에는 쓰지 않는다 |

Plan과 Instruction을 나누는 기준은 "다음 Version에서도 그대로 적용되는가?"이다. 그렇다면 Plan, 이 Version의 구현에만 해당하면 Instruction이다.

### 5.2 진행 순서

Version마다 아래 순서로 문서를 만든다. 작업이 이 순서의 어디에 있는지 보고 필요한 문서를 만든다.

1. Instruction 작성
2. 구현 (Local, Commit하지 않는다)
3. Test Case 작성과 검사, 결과 기록
4. 통과하면 Summary를 작성한다
5. 통과하지 못하면 Local에서 고친 뒤 Test Case를 다시 수행한다. 수정 내용은 원래 Instruction의 기록 항목에 적고 새 Instruction은 만들지 않는다. 통과할 때까지 3~5를 되풀이한다
6. 1~5가 끝나면 그 Version의 구현과 Instruction, Test Case, Summary를 **하나의 Commit**으로 남긴 뒤 다음 Version의 Instruction으로 넘어간다

각 단계가 끝나면 결과(만든 파일, 검사 결과, 남은 문제)를 개발자에게 보고하고 멈춘다. 개발자가 확인하고 지시한 뒤에 다음 단계로 넘어간다. Commit(6)과 다음 Version의 Branch 생성도 각각 개발자의 확인을 받은 뒤에 한다. 한 번의 승인은 그 단계에만 해당한다. Phase 시작 때 개발자가 연속 진행을 고르면 이 보고와 멈춤 대신 §5.6을 따른다.

Test Case(3)의 검사 항목은 아래처럼 처리한다.

| 구분 | 예 | 처리 |
|---|---|---|
| 자동 검사 | `dotnet build`(경고 0, 오류 0), `dotnet test`, 가상 Device Test, Assembly / 출력 파일 확인, 소스 검색 | 직접 수행하고 결과와 판정(통과 / 실패)을 기록한다. 기준을 만족하지 않으면 "실패"로 적고 5번 절차를 따른다 |
| 장비 검사 | Main Board와 Serial, UDP, TCP로 통신하는 Test | 장비가 이 PC에 연결되어 있으면 직접 수행하고 결과를 기록한다. 연결되어 있지 않으면 절차와 기준을 작성하고 판정은 "보류"로 둔다. 저장(Data Save, Network Save, 기본값 복원), Firmware Update, VERIFY 재실행, 비상 정지처럼 Device 상태를 바꾸는 검사는 Instruction이나 범위 검토에서 정한 것만 한다. Key가 필요한 검사는 개발자가 Key를 입력해야 하므로 "보류"로 둔다(§3) |
| 수동 검사 | 화면 조작과 표시 확인, 계측기 실측, 전원 차단, Cable 분리처럼 사람이 해야 하는 항목 | 절차, 기준, 필요한 장비를 작성하고 판정은 "보류"로 둔다 |

보류 항목이 있어도 수행할 수 있는 항목을 통과하면 Summary를 쓰고 넘어가며, Summary에 보류 항목을 적는다. 보류 항목은 장비 준비 후 낮은 Version부터 차례로 수행한다.

### 5.3 경로와 파일 이름

| 문서 | 경로 |
|---|---|
| Plan | `Prompt/Plan/Implementation Plan.md` (최신본만), 이전 판은 `Prompt/Plan/previous/` |
| Plan 개정 이력 | `Prompt/Plan/Implementation Plan Revision History.md` |
| Instruction | `Prompt/Instruction/Phase_vMM.mm/vMM.mm.pp_<Title>.md` |
| Test Case | `Prompt/TC/Phase_vMM.mm/vMM.mm.pp_<Title>.md` |
| Summary | `Prompt/Summary/Phase_vMM.mm/vMM.mm.pp_<Title>.md` |
| UI 초안 | `Prompt/UI_Draft/` |

- 문서 Version의 Major·minor로 `Phase_vMM.mm` Directory를 나눈다(예: `v00.01.02` → `Phase_v00.01`). 한 `develop` Merge 단위의 문서가 한 Directory에 모인다.
- 파일 이름은 대상 Version으로 시작하고, 제목은 영어 단어를 `_`로 이어 쓴다(예: `v00.00.01_Set_up_repository_and_solution_structure.md`). 같은 Version의 Instruction, Test Case, Summary는 같은 제목을 쓴다.

### 5.4 작성 규칙

1. 같은 내용은 한 곳에만 쓴다. Instruction은 원칙을 Plan의 §번호로 참조하고, Plan은 Version별 세부 값을 Instruction 경로로 참조한다. Test Case는 Instruction의 완료 기준을 검사 항목으로 옮긴다.
2. Plan을 고칠 때는 먼저 고치기 전 문서를 `Prompt/Plan/previous/`로 옮기며 파일 이름 끝에 옮기는 날짜를 `_YYMMDD` 형식으로 붙인다(예: `Implementation Plan_261202.md`). 같은 이름이 이미 있으면 `_YYMMDD_<번호>`로 번호를 2부터 붙인다(예: `Implementation Plan_261202_2.md`). 그 뒤 Plan을 고치고, 머리말의 최종 개정 날짜와 차수를 바꾸고, `Implementation Plan Revision History.md` 표 맨 위에 한 행을 더한다(차수, 날짜, 바뀐 §, 내용, 이전 판 파일). Plan 본문에는 결정과 원칙만 짧게 적고, 세부 값과 검토 과정은 Instruction에 두고 링크한다.
3. 결정에는 근거를 함께 적는다. 근거가 Manual, Datasheet, 다른 Project이면 파일 경로(코드는 `파일:줄`)를 적는다.
4. 확인한 것과 추정한 것을 구분한다. 확인하지 않은 값은 "확인 필요"로, 정해지지 않은 것은 "미결"로 적고 Plan §10의 번호로 관리한다.
5. 본문은 한국어로 쓰고 기술 용어는 영어 원형(Class, Interface, Thread, Register, Buffer 등)으로 쓴다. 날짜는 `YYYY-MM-DD`로 쓴다.
6. 설정값, 비교, 검사 항목은 표로, 절차는 번호 목록으로 쓴다.
7. 문서 머리말에 작성일, Tool Name, 대상 Version, 기준 Plan §를 적는다.
8. `.md`가 원본이다. 같은 이름의 `.html`은 읽기용 사본이며 직접 고치지 않는다. `.md`를 고친 뒤 `python Tools/md2html.py "<경로>.md"`로 다시 만든다. `.html`은 저장소에 넣지 않는다. 변환 Script는 인용문(`>`)을 지원하지 않으므로 문서에 인용문을 쓰지 않는다.

### 5.5 저장소에 넣지 않는 것

Build 결과물(`bin/`, `obj/`, `TestResults/` 등)과 Project에 영향을 주지 않는 임시 파일(IDE 개인 설정, 문서 `.html` 사본, Log)은 저장소에 넣지 않는다. 대상은 Root의 `.gitignore`로 관리한다. Version별 배포 산출물 보관(§4)은 Project Root의 `Publish/`에 두고 `.gitignore`(`/Publish/`)로 저장소에서 뺀다. `DLL/`은 Program이 참조하는 `DLL/CS/Full`의 `.dll`, `.pdb`, `.xml`만 넣는다(Plan D19).

### 5.6 Phase 연속 진행

Phase 시작 때 개발자가 고르면 §5.2의 단계마다 보고하고 멈추는 대신 아래로 진행한다. 고르지 않으면 §5.2대로 한다. `ENVIT_Manufacture`의 같은 규칙을 옮긴 것이다.

1. 범위 검토: Phase를 시작할 때 그 Phase의 Version 구성, 파일 형식에 관한 결정, 규칙 A의 항목을 보고하고 개발자의 결정을 받는다. 결정은 Plan §11의 그 Phase에 적는다.
2. Version마다 Branch 생성 → Instruction → 구현 → 자동 검사(가상 Device Test 포함) → 장비 검사 → Test Case → Summary → Commit을 이어서 하고, 문제가 없으면 다음 Version으로 넘어간다. 범위 검토에서 정하지 않은 작은 결정은 Instruction의 1차 제안대로 하고 Instruction의 기록 항목에 적는다(규칙 B는 예외).
3. 멈추고 보고하는 경우: Instruction 범위 안에서 고칠 수 없는 실패, Device 동작이 Firmware Code·문서나 DLL 문서, Instruction과 다름, Plan 원칙의 변경이나 범위 검토에 없는 결정이 필요함, 장비가 없거나 상태가 예상과 다름, 저장이나 Update의 실패, 규칙 B의 파일 형식 변경, 규칙 G의 Firmware / DLL 변경.
4. Push와 `develop` Merge는 하지 않는다. Phase의 마지막 Version을 Commit한 뒤 보고하고 멈춘다.

| 규칙 | 내용 |
|---|---|
| A. 범위 검토 | "Device(Firmware)나 DLL의 동작 때문에 생기는 한계 / Firmware·DLL 변경 후보"를 따로 적어 개발자의 결정을 받는다. Firmware Code와 맞더라도 사용자가 쓰기에 불리한 동작이면 적는다 |
| B. 파일 형식 보호 | 1차 제안대로 하는 결정이라도 `develop`에 Merge된 파일 형식(설정 파일 등)을 없애거나 바꿔야 하면 멈춘다. 더하는 것과 같은 Phase의 앞 Version에서 만든 형식을 바꾸는 것은 멈추지 않고 Instruction의 기록 항목에 적는다 |
| C. 일괄 장비 검사 | Device 상태를 바꾸는 장비 검사(저장, Update 등)와 앞 Version에서 한 장비 검사(회귀)는 범위 검토에서 정한 마지막 Version에서 한다. 다른 Version은 새 항목만 하고, 자동 검사는 Version마다 전체를 한다. Device 상태를 바꾸는 검사는 바꾸지 않는 장비 검사가 통과한 뒤에만 한다 |
| D. 회귀 수정 위치 | 마지막 Version에서 찾은 회귀가 앞서 Commit한 Version에서 생긴 것이면 그 마지막 Version의 Commit에서 고친다. 원인 Version과 수정 내용은 Instruction의 기록 항목에 적는다. Commit 뒤 보류 항목의 실패는 §4대로 다음 patch로 고친다 |
| E. Build 확인 | Test 결과는 마지막 수정 뒤 Build가 성공했을 때만 인정한다(Build와 Test를 이어 실행하고, Build가 실패하면 Test하지 않는다). Test Case의 판정은 마지막 Source 수정 뒤 전체 Rebuild의 결과로 한다. 수정 Script는 찾지 못한 Pattern이 하나라도 있으면 실패로 끝나고 그 뒤의 Test는 하지 않는다 |
| F. Phase 종료 보고 | 마지막 Version의 Summary에 "Phase 종료 보고" 절을 둔다: ① 1차 제안대로 한 결정 전체(Version, 항목, 결정, 파일 형식 여부) ② 사용자가 뜻밖이라 여길 수 있는 동작 ③ Merge 전 QA를 위한 검토 안내(주요 파일, 늘어난 줄 수) |
| G. Firmware / DLL 기준 | 장비 검사 환경(Test Case §1)에 Device의 Firmware Version과 DLL Version을 적는다. Firmware나 DLL이 Plan §4.1의 기준과 다르거나 같은 Version 번호로 동작을 바꾸면 멈추고, Plan의 기준을 고친 뒤에만 장비 검사를 한다 |

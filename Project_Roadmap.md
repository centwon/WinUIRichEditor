# Project Roadmap — WinUIRichEditor

WinUI 3 + Win2D 리치텍스트 에디터. `AvaloniaRichEditor`의 WinUI 포트로 출발했고, 지금은 **대등한 수렴 peer**다.

| 문서 | 내용 |
|---|---|
| 이 파일 | 현재 상태 · 다음 우선순위 · 알려진 한계 · 검증 레시피 · 고정된 결정 |
| [`CHANGELOG.md`](CHANGELOG.md) | 릴리스별 변경(사용자 관점) |
| [`docs/roadmap-archive.md`](docs/roadmap-archive.md) | 날짜별 개발 이력 전체 — Phase 0~6 포팅, 전수 리뷰 1~7차, 1.0 대조, 1.0 이후 감사 라운드 |
| [`docs/DOCUMENT_FORMAT.md`](docs/DOCUMENT_FORMAT.md) | `.flow`/JSON 문서 형식 명세 |
| [`CLAUDE.md`](CLAUDE.md) | 기술 기반 · 포팅 사전 · 비자명한 핵심 규칙 |

---

## ✅ 현재 상태 (2026-12-05 · **`1.4.0` 게시** — NuGet 최신 `1.4.0`)

| | |
|---|---|
| 릴리스 | 1.0.0(07-31, **API 동결**) → 1.1.0(08-07) → 1.1.1(09-06, AOT 결함 수정) → 1.2.0(09-20 게시) → 1.3.0(10-18 게시 — 09-30 리포 전용 정리분에 이후 변경을 합침) → **1.4.0(12-05 게시, #94)** → 1.4.1(12-05 게시 준비, `release/1.4.1` — #96·#97 결함 수정만, 상류 1.4.1과 같은 판) |
| 빌드 | 라이브러리 0 warn / 0 err (테스트 프로젝트에 xUnit1031 1건 — 블로킹 대기, 기존) |
| 테스트 | **1219**(main `8206b6e`, 2026-12-05), 1057(1.3.0 게시 시, 1.2.0 게시 시 815, 1.0 시점 106). OS 클립보드 테스트는 경합으로 간헐적 빨강 — 단독 재실행으로 확인 |
| AOT | self-contained 게시 성공(2026-09-29): 네이티브 exe **15.2MB**, 게시 **74.7MB**(pdb 제외), CoreCLR·관리 dll 없음 |
| 공개 표면 | **670**줄 — `PublicAPI.Shipped.txt`로 추적, 1.3.0은 추가 + **개명 하나**(`TextForeground`→`DefaultForeground`, SemVer 예외로 CHANGELOG에 기록), Unshipped 비어 있음 |

### 표 리사이즈 중 키 (2026-12-18, 미릴리스, 브랜치 `claude/pointer-gesture`) — 상류에서 먼저 재현, 같은 수정
- 표를 선택한 채 열 경계를 잡고 Delete: 표는 지워지는데 제스처가 남아 다음 이동이 지워진 표에 폭을 씀(150→190, 중첩 90→130), 미뤄 둔
  Undo 체크포인트가 지운 뒤에 빈 단계로 들어가 Undo 한 번으로 표가 안 돌아옴.
- 수정: `EndResizeOnKey` — 수식 키만이 아닌 키는 그림·열·행 리사이즈를 `Finish*`로(놓기와 같게 `StatusChanged` 포함) 끝낸다. 위치는
  `HandleObjectSelectionKey` 첫 줄: `OnEditorKeyDown`은 `KeyRoutedEventArgs`를 만들 수 없어 테스트가 못 닿고, 공통 키 진입점이 따로 없다.
  AltGr 검사 뒤 모든 키가 맨 먼저 거치는 단계다. 수식 키(Ctrl·Shift·Alt·Win)만은 끝내지 않는다(끄는 중 Ctrl을 눌러도 끌기는 그대로).
- 회귀 2건(최상위·중첩), 호출을 빼면 2건 빨강. 관련 클래스 120건 초록.
- 틈 해결(같은 날, 별도 커밋): 키로 끝난 리사이즈의 놓기가 일반 놓기 경로를 타, 포맷 페인터가 켜져 있고 텍스트 선택이 있으면(끄는
  중 Shift+→) 그 선택에 서식을 칠했다. 상류는 키로 끝나면 제스처가 None이라 놓기에서 아무것도 안 한다(페인터는 끌어 선택 끝에서만).
  `_resizeEndedByKey`(키가 끝낼 때 켜고, 누를 때마다 끔)를 보고 그 놓기는 페인터를 건너뛴다. 회귀 1건
  (`ControlPointerSequenceTests.AReleaseAfterAKeyEndedAResize_DoesNotApplyThePainter`), 조건 빼면 빨강. 같은 11개 클래스 121건 초록.

### 상류 2026-12-18 감사 백포트 (2026-12-18, 미릴리스 — 공개 API 변경 없음, 브랜치 `claude/backport-audit-1218`)

상류가 네 축(Undo/Redo 대칭·글자 단위·호스트 재진입·읽기 전용/기능 플래그)을 감사해 고친 5건을 여기서 재현 테스트로 먼저 쟀다.
- **여기에도 있던 것 3건 → 수정**: ① 무변경 글자 서식 명령의 빈 Undo 단계(선택·캐럿 단어·셀 블록 — `TextRange.WouldChange`),
  ② 같은 제목 수준 다시 고르기의 빈 Undo 단계, ③ 줄바꿈 제어 문자 미정규화(`NormalizeLineBreaks` — `InsertTextCore`·
  `InsertPlainTextBlock`·`InsertPlainNoUndo`·`ReplaceAll`·바꾸기). `Round36BackportTests` 22건, 수정 전 18건 빨강.
- **여기엔 없던 것 2건**: `Document` 대입 뒤 캐럿·선택이 옛 문서에 남는 문제(`OnDocumentAssigned`가 이미 옮긴다 — 테스트로 확인),
  블록 캐럿 표의 Tab/Shift+Tab 빈 단계(그 키 경로가 포트에 없다).
- **들여오지 않은 것**: 상류의 명령 × 선택 상태 행렬 테스트(`CommandMatrixTests`)는 Avalonia 헤드리스 창에 묶여 있어 옮기지 않았다.
  여기서 같은 행렬을 돌리면 포트만의 빈 단계가 더 나올 수 있다.
- **HTML 탭 왕복**(같은 날, 사용자 결정으로 두 레포 같이): 탭을 `<span style="white-space:pre">&#9;</span>`로 쓰고 리더가
  `white-space:pre` span의 글을 그대로 읽는다. 탭 옆 공백은 `&nbsp;`. 상류와 같은 바이트(상류 PR #126). `HtmlTabRoundTripTests` 20건
  (기록기 수정을 빼면 13건 빨강), `DocumentFuzzTests` 알파벳에 탭 추가(3,000시드 초록).
- **남긴 것 2차**(같은 날, 브랜치 `claude/audit-leftovers-1218`, 상류와 같이): ① 지울 것이 없는 선택 위의 Delete/Backspace·
  `DeleteSelection()`·Ctrl+Backspace/Delete가 빈 Undo 단계를 남기던 것(`SelectionDeleteIsNoOp`·`TextRange.DeletesNothing`),
  ② 로더(JSON·`.flow`·HTML·RTF)와 TSV 붙여넣기의 줄바꿈 제어 문자(`RunNormalizer.Compact`가 런마다 정규화). `AuditLeftoversTests` 22건,
  수정 전 20건 빨강.
- **남긴 것 3차**(같은 날, 브랜치 `claude/audit-leftovers-2`, 상류와 같이): 서로게이트 쌍을 가르는 찾기·바꾸기 매칭(`IndexOfWhole`),
  자동화 피어 `SetValue`의 줄바꿈 문자. `AuditLeftovers2Tests` 14건, 수정 전 12건 빨강.
- 상류가 남긴 것은 여기서도 그대로다: 그래핌 클러스터 안에서 멈추는 ←/→·Backspace.

### 포인터 제스처를 한 값으로 (2026-12-17, 미릴리스 — 공개 API·동작 변경 없음, 브랜치 `claude/pointer-gesture`) — 상류와 같은 타입
- 끌어 선택·그림/글자처럼 그림/열/행 리사이즈·개체 끌기·글자 끌기가 bool+대상 필드(`_isSelecting`, `_resizingImage`/`_resizingInline`,
  `_resizingColumn`/`_resizingColTable`, `_resizingRow`/`_resizingRowTable`, `_dragUndoPending`, `_dragObject`/`_dragObjectActive`,
  `_dragTextArmed`/`_dragTextActive`)로 다섯 파일에 흩어져 있던 것을 internal `PointerGesture`(종류+대상, 대상 없이 못 켬, 새 제스처가
  앞 것을 끝냄, `Reset()` 하나, `UndoPending`·`DragActive` 포함)로 묶었다. 상류 AvaloniaRichEditor와 같은 이름·같은 단위 테스트
  (`PointerGestureTests` 4건). 표 그리기 대기·포맷 페인터·IME·다음 글자 서식·열린 메뉴·개체 선택·자동 스크롤은 따로 둔다.
  읽기 전용 전환은 전처럼 끌어 선택을 이어 간다. 리사이즈 끝은 여전히 `Finish*`가 `StatusChanged`를 올린다.
- 테스트가 반사로 읽던 옛 필드 이름(약 30곳)은 `_gesture` 직접 접근으로 바꿨다 — 이름이 바뀌면 이제 컴파일러가 잡는다.
  두 리사이즈를 동시에 켜던 테스트 하나(`SwitchingToReadOnly_CancelsArmedResizesAndThePainter`)는
  그림·열 리사이즈를 차례로 켜 보도록 바꿨다(한 번에 하나라 동시 상태는 이제 만들 수 없다).
- 반증: 배타성(새 제스처가 앞 것을 안 끝냄)·`Reset`(Undo 대기 안 비움)·읽기 전용 전환(끌어 선택도 끝냄)·모두 취소(리사이즈 안 끝냄)를
  하나씩 망가뜨리면 각각 빨강(1·3은 새 테스트만, 2·4는 기존 테스트도). 로컬은 화면 잠김으로 클립보드·호스트 테스트가 멈춰 클래스별로
  돌렸다: 1250건 중 실패 18건은 main과 같은 클래스(클립보드·`ControlHostSurface`·`SelectionEditRules`, 순서에 따라 흔들림), 나머지 같음.

### 끌어 선택이 문서 교체를 넘어 남음 (2026-12-17, 미릴리스, 브랜치 `claude/pointer-gesture`)
- 상류 상호작용 상태 정리(포인터 제스처 한 값으로)를 대조하다 찾았다. 포트의 `ResetInteractionState`는 끌어 선택(`_isSelecting`)과
  자동 스크롤을 끝내지 않아, 끄는 중 문서가 바뀌면 다음 이동이 새 문서를 선택하고 타이머가 계속 굴렸다. 상류는 문서 교체 때 끝낸다.
- 수정: 문서 교체 때 `_isSelecting = false` + `StopAutoScroll()`(읽기 전용 전환은 그대로 — `CancelAllInteractiveModes`에 넣지 않음).
  회귀 1건, 두 줄을 하나씩 빼면 각각 빨강. 로컬은 화면 잠김으로 전체 스위트가 멈춰(클립보드·UI 대기 시간 초과, 변경 없는 기준도 같음)
  관련 클래스 8개 95건으로 확인.

### HTML 소프트 줄바꿈 뒤 공백 왕복 (2026-12-17, 미릴리스) — 상류 퍼즈 시드 14192·19657, 상류 #121과 같은 수정
- `PreserveDroppableSpaces`가 줄바꿈 앞 공백만 `&nbsp;`로 썼다. `"\n "`은 `<br/> `로 나가 사라졌고, 분리된 `" "` run은 1회차에
  살았다가 리더가 `"\n "`으로 합쳐 2회차에 사라졌다. 포트 퍼즈는 이 모양에 안 닿아 시드 20000에서도 초록이었다(상류 퍼즈가 잡음).
- 수정: 줄바꿈 바로 뒤 공백도 `&nbsp;`. 회귀 2건(한 run·분리 run), 수정 빼면 2건 빨강. 로컬 전체 스위트·시드 20000 퍼즈는 화면 잠김(OS 클립보드 접근 거부로
  WinUI 호스트 테스트가 멈춤, 변경 없는 main도 같음)으로 못 돌려 CI로 확인.

### HTML 목록 번호 모양 왕복 (2026-12-17, 미릴리스) — 퍼즈 시드 13779(시드 20000), 상류 공통
- 상류 #115~#119 백포트(#100) 검증 중 시드 20000 퍼즈에서 나왔고 `main` `aa01f98`에도 있었다. HTML `ListNesting.Sync`가 같은 수준·같은
  종류면 열린 `<ol>`을 재사용해 뒤 항목의 번호 모양(`Default` 뒤에 `LowerAlpha`)이 앞 항목 것으로 돌아왔다. 사이 빈 문단이 1회차를
  가리고 2회차에 드러나는 꼴이라 1회 왕복으로는 안 보였다.
- 수정: 열린 목록마다 쓴 `list-style-type`을 기억하고 다르면 닫고 연다(마커가 아니라 CSS 값 비교 — `Disc`/`Default`처럼 같게 쓰는 건 한 목록).
  회귀 2건(본문·셀), 수정 빼면 2건 빨강. 전체 1221 통과, 퍼즈 시드 20000 통과. 상류 `HtmlDocumentFormatter.Writer.cs`에도 같은 코드 — 같은 수정 centwon/AvaloniaRichEditor#120.

### 상류 #115~#119 대조 (2026-12-17, 미릴리스, 브랜치 `claude/upstream-115-119-backport`)
- 상류가 1.4.1 뒤 병합한 5개 PR(#114 호스트 API, 두 차례 감사의 보안·세부·현지화, #118 `UseProxy = false`)을 항목별로 대조.
  공개 API는 추가만(상류와 같은 이름): `Run.Tag`, `SelectAll()`, `DeleteSelection()`, `SetRunTag(string?)`, `HyperlinkClicked`(+EventArgs).
  형식은 상류와 같은 바이트: Tag는 어디에도 안 씀(`data-are-tag`만 읽음), 구분선 `Indent` 씀, 인라인 사이 공백이 바깥 서식·태그 상속.
- 새 테스트 `Upstream115To119FormatTests`·`ControlUpstream115To119Tests`·Alt/Shift 링크 클릭. 반증 22건 중 20건 빨강 —
  공허 2건: HTML 겹친 병합(포트 파서는 원래 일관), RTF 행 상한(250,000행 넘어야 발동, 테스트 없음).
- 전체 스위트에서 잡힌 것: RTF `\itap` 깊이 상한이 포트에 없었다. 목적지 게이팅 전엔 `{\nonesttables\par}`의 `\par`가 우연히 체인을
  끊어 `H2b_RtfTablesNestedDeep_AreBounded`가 초록이었다 → 상류처럼 `MaxNesting = 32`. 원격 그림 SSRF 차단이 루프백 테스트 서버도
  막아, 테스트 서버가 등록한 포트만 루프백을 허용하는 내부 시험 통로(`LoopbackPortsForTests`, 기본 비어 있음)를 둠.
- **AOT 동등성 스윕(2026-12-17)**: `control`·`toolbar` 두 페이지 모두 JIT/AOT의 되읽은 문서(1272바이트, 주입 입력 포함)와 페이지 프로브
  출력이 **바이트 동일**, 네 번 모두 fault 보고 0(예전 AOT 전용이던 `LineMetricsOf` 폴백도 이번엔 안 뜸). AOT 네이티브 exe 15.7MB.
- **넓힌 시드 퍼즈(2026-12-17, `RICHEDITOR_FUZZ_SEEDS=20000`, 43분)**: `DocumentFuzzTests`+`PrePublishAuditTests` 15개 중 14개 통과.
  실패 1건 = **seed 13779 HTML 왕복 비멱등**(순서 목록 문단 `h5,lOrdered/1/Default,in40` → 2회차 `LowerAlpha`). **수정 전 main `aa01f98`에서도
  똑같이 실패**하는 기존 결함이라 이 PR의 회귀 아님 — #101에서 고침(위 "HTML 목록 번호 모양 왕복").
- GUI 확인 목록은 PR #100 본문.

### 목록 켠 뒤 삽입이 문서 밖으로 (2026-12-05, 미릴리스, **#97 병합** `8206b6e`) — 상류 centwon/AvaloniaRichEditor#111(병합)과 같게
- 상류 구조 불변식 퍼즈 6시드(473·484·578·1193·1438·1735)의 원인이 포트에도 같은 경로로 있었다: 인라인 표·그림이 선택된 채(끌어 놓은
  직후·클릭) 목록을 켜면 `SetListType`이 호스트 문단을 `SplitByNewlines` 사본으로 바꾸는데 `_selectedInlineTable`/`_selectedInline`은 버려진
  호스트를 가리킨 채 — 버려진 호스트의 `Inlines`에도 객체가 남아 `MoveCaretToInsertionPoint`를 통과, 다음 삽입이 문서 밖 문단으로 사라짐.
- 수정: 분할 뒤 선택의 호스트를 객체의 새 `Parent`로(상류와 같은 4줄). `ControlDragObjectTests` 2건(표·그림), 수정 전 2건 빨강. 전체 1219 통과, CI 초록.

### 이슈 #92 — 빈 문단 캐럿 위치·IME 서식 소실 (2026-12-05, 미릴리스, **#96 병합** `d82c191`)
- 재현: H1 빈 문단 캐럿이 글자 친 뒤보다 19.7px 아래(제보 ~20px), 본문 2.5px, 소프트 줄바꿈 뒤 빈 줄 26pt 27px. 원인 ① 빈 줄에서
  `GetCaretPosition().Y`(줄 위쪽 아님)에 기준선을 더함 → `LineAt`이 줄 메트릭으로 줄 위쪽을 줌 ② 빈 줄 크기가 제목 수준만 봄 →
  `EmptyLinePt` = `RunFontSizeAt`(타이핑 규칙). ③ `TextRange.DeleteInParagraph`가 문단을 비우면 호출자가 서식 없는 run으로 채움 →
  IME 조합(갱신마다 지우고 다시 넣음)이 굵게·크기를 잃음. 지운 첫 run을 빈 채로 남김.
- 상류: ③은 같은 결함이었다 → centwon/AvaloniaRichEditor#110으로 고침(병합). ①은 Win2D 고유.
- 테스트 13건 추가(수정 빼면 13건 빨강), 전체 **1,217** 통과, 퍼즈 2000시드 통과. 실기 확인 완료(2026-12-05, 사용자).

### 1.4.0 게시 준비 — 외부 감사 대조 (2026-12-05, 브랜치 `fix/1.4-audit`)

- 두 레포를 함께 본 외부 감사(안티그래비티)의 주장을 재현으로 가림. 이 레포에서 재현: 셀→표 뒤 선택에 TSV를 붙이면 셀의 고르지 않은
  글자 소실, 글자+그림 셀 병합에서 다음 셀 글자가 그림 앞으로(첫 수정은 `EnhancementTests.MergeCells_PreservesNonParagraphBlocks`가
  막음 → "블록이 딸려온 뒤의 셀은 그 뒤 문단"으로), `DocumentChanged` 처리기에서 `IsDocumentEmpty`가 옛 값. 그 밖: `CsWinRT1032` 경고
  (라이브러리 경고 0), `publish.yml`에 테스트 게이트. 상류만의 결함(읽기 전용 깜박임, 셀 안 빈 목록 기호, `AllowRichPaste`·
  `ToggleQuote`·서식 복사 가드)은 이 레포가 이미 맞았다. 빈 목록 항목 기호는 `CanvasRenderTarget`에 `DrawDocument`로 그려 재 보니
  이 레포도 틀렸다 — 최상위·셀 모두 24pt 항목에서 24px 위(`ListMarkerEmptyItemRenderTests` 4건, 수정 빼면 4건 빨강). 상류처럼 글자
  하나 넣은 복제로 기준선을 잼. 열거형 숫자 값 차이(`RichEditorShortcutId`·`RichEditorIcon`)는 이미 게시라 1.x에선 그대로.
- `Release14AuditTests` 3건, 수정 빼면 3건 빨강. 테스트 **1,204**. 버전 1.4.0·PublicAPI 이관(+5)·CHANGELOG [1.4.0]·README 상태 갱신.
  → #94로 병합, `v1.4.0` 태그·nuget.org·GitHub Release 게시 완료(2026-12-05).

### 상류 #104·#105 대조 — 목록 번호 (2026-12-02, 미릴리스, 브랜치 `fix/list-numbering-104`)
- 상류는 카운터 하나로 세던 것을 수준별로 고쳤다(상류 PR #106). 포트는 이미 수준별이었고, #105(기호 기준선)도 이미 맞음.
- 상류와 달랐던 2건을 맞춤: ① 같은 수준의 글머리표가 앞뒤 번호를 이어 줌(`1.` · `•` · `2.`) → 그 수준을 새로 셈(`1.`),
  HTML에선 두 목록이라 왕복하면 어차피 1부터였다. 하위 글머리표는 여전히 바깥 번호를 끊지 않음. ② RTF가 셀 안 번호 항목을 전부 `1.`로 씀.
  렌더(`OrderedStartFor`)와 RTF(`NextOrdered`)가 같은 규칙, 수준 상한 16(상류도 16으로 맞춤).
- `ListNumberingTests` 4건, 반증: 수정 빼면 2건 빨강(나머지 2건은 원래 맞던 동작의 고정). 테스트 1184 그린.

### 상류 #92 대조 (2026-11-18, 미릴리스) — 포트 PR #84·#85·#86·#89, 테스트 1180(main, 11-23)
상류 centwon/AvaloniaRichEditor#92(표·직렬화 정합성)를 들여왔다. #84가 코드만 옮겼고(새 테스트 0), 재현 테스트는 #85
(`EditingAndTableImprovementsTests` 8개, #84 이전 소스로 되돌려 8개 모두 빨강). #86: 셀 안 TSV가 열을 덧붙이던 것을 상류처럼
버리게(`TsvCellFillTests`, 반증 완료). #89: #84에 빠진 #92 항목을 실측하니 저장 JSON이 다른 곳이 둘 — 고른 인라인 그림 삭제 뒤
런 병합, 셀 블록 추출의 `RowHeights` 0(`Upstream92ParityTests`, 수정 전 3/4 빨강). 나머지 항목은 포트에 이미 있었다.
- **교훈**: 상류 PR을 옮길 때 테스트까지 같이 옮길 것 — #84는 테스트 없이 들어가 #86·#89의 차이를 놓쳤다.
- 같은 날 #88: #83(es 표)의 `VAlignCenter` 수정 커밋이 병합 뒤 브랜치에 푸시돼 main에 빠졌던 것을 다시 올림.
- **남은 것**: 실기 확인 — 표 셀 안 TSV 붙여넣기, 셀 안 여러 문단 복사. 게시(1.4.0, 링크 API로 공개 표면 추가) 전 AOT 동등성 스윕.

### 상류 미측정 항목 대조 (2026-11-08, 미릴리스)
상류 로드맵에 "포트에 있는지 미측정"으로 남았던 셋을 쟀다. 라운드35(크기·깊이)는 이미 PR #62로 대조 끝(20건 중 14건 백포트) —
상류 기록만 늦었다. 1d 호스트 직접 편집(`NotifyDocumentChanged`·`InsertText` undo)도 이미 들어와 있다(`HostModelMutationTests`).
레이아웃 캐시 높이 오라클(상류 PR #58)의 두 결함: **문단 서명 상쇄는 포트에도 있었다**(28쌍 중 2쌍) → `Avalanche` 섞기로 수정.
목록 토글 측정 누락은 없다(`AfterFormat`이 매번 `RelayoutToViewport`). `LayoutCacheBackportTests`, 반증 2/2(토글 쪽은
재배치 호출을 빼면 빨강). 첫 측정이 공허했다 — 연속 보기 폭 1,264px에선 글머리표 여백이 줄 수를 안 바꿔 줌 4로 좁혀 잼.

### 호스트용 링크 API (2026-11-08, 미릴리스, 브랜치 `feat/hyperlink-host-api`)
상류 PR #87(외부 기여, 메인테이너 수정 후 머지)과 같은 이름: `HasSelection`(기존 private을 공개), `GetHyperlinkAt(Point)`,
`TrySetHyperlinkAt(Point, string?)`. `SetHyperlink(string?)`는 포트에 이미 있었다. 상류와 다른 점: 포트는 캔버스가 컨트롤 안
스크롤뷰어에 있어 에디터 좌표 → `TransformToVisual(_canvas)` → `ViewToDoc` 두 단계. 첫 반증이 공허했다(캔버스 여백 10px라 링크
줄 안쪽을 찍으면 변환 없이도 맞음) → 줄 아래 가장자리를 찍게 고친 뒤 5건 빨강. 로컬: 테스트 1105 그린. Unshipped 3줄.

### 정책 + 파일별 전수조사 반영 (2026-11-01, 미릴리스)
정책(사용자 결정, `fix/policy-2026-11-01`): 링크 = 그냥 클릭으로 열림(상류 방식), 그림·표 옆 Backspace/Delete = 선택 먼저.
전수조사(`fix/audit4-2026-11-01`, 정책 브랜치 위): 그림 인라인/블록 표지(HTML·RTF; 비PNG/JPEG의 PNG 재인코딩은 원본 바이트 보존 계약과 충돌해 철회), CSS `#RGBA`/`#RRGGBBAA`,
h4–h6, JSON 열거값/점 없는 버전, 빈 undo 3종, 그림 끔이면 붙여넣기 fetch 안 함, 드롭 파일 한도, 위치 정렬 성능, 정규식 한 번 컴파일.
`Audit4Tests`·`Audit4ControlTests`. ⚠ SDK 없이 수정 — 미실행.

### 업스트림 3차 리뷰 반영 (2026-11-01, 미릴리스)
두 레포 대조 리뷰에서 포트에도 있던 4건: HTML 그림 크기를 `border-width`·`line-height`·`max-width`에서 읽음, `font-size`의
`em`/`rem`/`%`를 px로, 다른 `-color` 속성을 글자색으로, 용지 변경 뒤 상태 표시줄 쪽 수. 상류에만 있던 것: RTF 붙여넣기의
WMF/EMF 그림 대체(포트의 `HasAnyImage`를 상류로), 연속 보기 쪽 수 계산(포트는 이미 `IsPaged`로 막음). ⚠ SDK 없이 수정 — 미실행.

### 업스트림 2차 리뷰 반영 (2026-11-01, 미릴리스)
상류가 다른 도구의 전수조사를 대조해 고친 13건 중 포트에 있던 5건(무변경 대체 텍스트·링크 OK의 undo, 대화상자·그림 교체
대기 뒤 재확인, 바꾸기 `\r\n`, RTF `\uc` 건너뛰기의 줄바꿈)을 같은 방식으로. 나머지는 포트가 이미 맞음(`AfterEdit`·`CutAsync`).
⚠ SDK 없이 수정 — 빌드·테스트 미실행.

### 업스트림 코드 리뷰 반영 (2026-11-01, 미릴리스)
AvaloniaRichEditor `src` 전체 리뷰(같은 날, 브랜치 `fix/review-2026-11-01`)의 결함 중 포트에도 있던 8건을 같은 방식으로 고침 —
HTML 속성 엔티티 미해독(`Attr`), 이모지 서로게이트 내보내기(`TextEscape`)·`&#128512;` 읽기(`Decode`), RTF 머리글/바닥글의
`\{ \} \\ \~ \'hh`·`\_`, 붙여넣기 await 뒤 재확인, 원격 그림 256 MB 상한. 상세는 CHANGELOG `[Unreleased]`.
SDK 없는 환경에서 작성 → 로컬 확인(2026-11-01): 빌드 0 error · 테스트 **1071** 그린.
업스트림에 없던 포트 쪽 기능: RTF 형광펜·HYPERLINK 필드 읽기/쓰기(업스트림으로 백포트, 업스트림 PR #79).
업스트림 로컬 확인에서 그 필드 읽기의 결함 2건이 나와 포트에도 같은 수정 — `\fldrslt`가 건너뛰는 목적지의 글자를 본문으로
흘림, 링크 주소의 `\uN`·`\\`를 버림(한글·역슬래시 주소 손실). 포트 main부터 있던 결함. 반증 3/3. `ReplaceAll` O(일치×문단)은 양쪽 보류.

### 1.3.0 게시 체크리스트 (2026-10-17, 사용자 결정: 1.x로 내고 개명은 SemVer 예외로 기록, 09-30 정리분에 합쳐 1.3.0)
- [x] `PublicAPI.Unshipped.txt` → `Shipped.txt` 이관(제거 3·추가 10 → 670줄), Unshipped 비움
- [x] CHANGELOG `[1.3.0] - 2026-10-17` 한 절로 합침 — 맨 앞에 SemVer 예외와 "올릴 때 확인할 것"(개명·ViewMode·InsertText·경량 JSON 포함)
- [x] `PackageReleaseNotes`·README 상태·CLAUDE.md 현재 버전
- [x] AOT 동등성 스윕(10-17, PR #68 브랜치) · 사용자 실기 확인(ViewMode)
- [x] NuGet 소비자 스모크(10-18): 로컬 pack(`-c Release -p:Platform=x64`, CI와 같음) → 별도 unpackaged 앱(메타패키지 **2.2.0** = 지원 하한)이
      `PackageReference`로 빌드·실행 — `RichEditorView`(쪽 보기)·맨 에디터(연속)·HTML 적재·`NotifyDocumentChanged`·`DefaultForeground`·
      HTML/JSON 출력·4초 생존, 종료 코드 0. ⚠ 스캐폴드 함정: `XamlControlsResources`를 `OnLaunched`에서 코드로 넣으면 실패하고
      첫 프레임에 죽는다(라이브러리 무관) — 데모처럼 App.xaml에 둘 것. 패키지 폴더를 프로젝트 안에 두면 그 XAML이 페이지로 잡힌다.
- [x] 릴리스 PR #69 머지 → 게시 전 감사 PR #70 머지(`e46034f`) → **`v1.3.0` 태그 푸시**(2026-10-18, 사용자 요청) → publish 워크플로 success
      (`.nupkg`·`.snupkg` push, Trusted Publishing) → nuget.org 인덱스 반영(약 1시간 뒤) →
      [GitHub Release](https://github.com/centwon/WinUIRichEditor/releases/tag/v1.3.0) 작성.

### 1.3.0 정리 체크리스트 (09-30, 리포 전용 — 위 게시 체크리스트로 대체)
- [x] `<Version>` 1.3.0 + `PackageReleaseNotes` 재작성(나중에 게시할 때 그대로 쓸 수 있게)
- [x] `PublicAPI.Unshipped.txt` → `Shipped.txt` 이관(89줄), Unshipped 비움
- [x] CHANGELOG `[1.3.0]` 절(맨 앞 "올릴 때 확인할 것" 7건) · README 상태/수치 — **NuGet 최신은 1.2.0**이라고 명시
- [x] AOT 게시 + **동등성 스윕**(2026-09-29, 아래 "PR #59 감사" 절) — 두 페이지 바이트 동일
- [ ] ~~NuGet 소비자 스모크 · `v1.3.0` 태그 · GitHub Release~~ — **게시하지 않기로 함**(2026-09-29 사용자 결정).
      ⚠ **`v*` 태그를 푸시하면 publish 워크플로가 NuGet에 올린다** — 1.3.0을 나중에 게시하게 되면 그때 소비자 스모크부터.

**1.2.0에 들어간 것**(상세는 CHANGELOG):
- **검증 축을 세웠다** — 줌 · 편집 명령 · 기능 플래그 · 문서 API · 하이퍼링크 · 캐럿 서식 보고 · 호스트
  이벤트 · 공개 멤버 잔여 · 표 크기 끌기 · AOT 줄 메트릭 · 테스트 참조 0 파일. **결함 40여 건**을 이 축들이 잡았다.
- **기능**: 벡터 인쇄·PDF(`SavePdf`), 표·그림 끌어 옮기기(Ctrl=복사), 그림 가로·세로 손잡이, 한 셀 선택(F5)과
  Shift+방향키 셀 블록, 찾기 UI(Ctrl+F/H·F3), XAML 바인딩 가능한 툴바·뷰 속성 7개.
- **동작 결정**(사용자 승인, 아래 "결정 사항"): Word 방식 문자 토글 · 제목 서식을 글자 속성으로 · 줄 간격 HWP 기준(기본 160%) ·
  손상 입력은 거부하고 열린 문서를 지킨다.
- **메모리·성능**: 그림을 그려지는 크기로 디코드, 지운 그림 즉시 해제, 되돌리기 예산에 그림 포함,
  그림 복사 일시 할당 352MB → 160MB.

**상류와의 관계**: 공유 설계(포매터·문서 모델·편집 규칙)를 건드릴 때는 상류를 **먼저 대조**할 것 — 대개
그쪽이 같은 문제를 이미 겪었다. 공개 표면 대조는 눈대중 말고 상류 `PublicAPI.Shipped.txt`와 **기계적으로**
(눈대중 한 번이 플래그 9개 중 8개를 놓쳤다). 이번 주기에도 백포트가 양방향으로 오갔다(상류 PR #26~#44).

### 1.2.0 릴리스 체크리스트
- [x] `<Version>` 1.2.0 + `PackageReleaseNotes` 재작성
- [x] `PublicAPI.Unshipped.txt` → `Shipped.txt` 이관(7개), Unshipped 비움
- [x] CHANGELOG `[1.2.0]` 절 · README 상태/수치 갱신 · 문서 정리
- [x] AOT self-contained 게시(위 표) — **빌드·크기까지만**
- [x] **동등성 스윕**(`tools/fault-sweep.ps1`, JIT vs AOT) — 2026-09-20 실측, `control`·`toolbar` 두 페이지
      모두 되읽은 문서가 **바이트 동일**(713자), AOT 전용 fault는 `LineMetricsOf`(비blittable 배열, 폴백 정상
      발동) **하나뿐**. 1.1.0이 깨진 채 나간 지점이므로 릴리스마다 생략 금지 — 스크립트가 데모에 입력을
      주입하고 클립보드를 덮으므로 사람이 있는 데스크톱에서 돌릴 것
- [x] **NuGet 소비자 스모크 15/15**(2026-09-20) — 로컬 feed + `nuget.config` + `PackageReference`(ProjectReference
      아님)로 unpackaged WinUI 앱을 세워 빌드 0/0·실행. 확인: 패키지에서 온 1.2.0 어셈블리 · 복원된 패키지의 XML 문서 ·
      JSON/HTML/RTF/`.flow` 왕복 · `HeadingFormat` 표식 · **`{}` JSON과 `document.json` 없는 zip이 예외를 던지고
      열린 문서를 지킨다** · 제목이 런에 굵게·크기를 쓴다 · 새 DP 7개가 `SetValue`로 CLR 속성에 닿는다 ·
      `FindNext`/`FindAgain`/`LastFindQuery` · `SavePdf`.
      ⚠ "PDF가 써졌다"만으로는 벡터인지 비트맵 폴백인지 모른다 — 산출물을 열어 `Producer: Microsoft: Print To PDF`,
      **글꼴 서브셋 2 + ToUnicode 2, 이미지 XObject 0**으로 벡터 경로임을 확인했다.
- [x] `v1.2.0` 태그 푸시(2026-09-20) → PR #47 머지(CI 초록) · publish 워크플로 success(`.nupkg`·`.snupkg`
      push 완료, Trusted Publishing) · [GitHub Release](https://github.com/centwon/WinUIRichEditor/releases/tag/v1.2.0) 작성.
      nuget.org 검색·복원 인덱싱은 push 뒤 수 분에서 길게는 한 시간까지 걸린다 — 안 보인다고 재게시하지 말 것

## 다음 우선순위 (1.3)

1. ~~**포인터 순서를 재현하는 상호작용 테스트**~~ → **2026-09-20 1~3단계 완료**(아래 절). 남은 것은
   프레임워크의 라우팅·히트테스트·포커스뿐이고, 그건 여전히 `fault-sweep` + 실기의 몫이다.
2. **실기에만 있는 검증 항목**: AltGr 자판(처리기 배선은 `KeyRoutedEventArgs`를 만들 수 없어 자동 검증 밖),
   IME 조합, 포커스·캐럿 깜빡임.
3. ~~**상류 백포트 잔여**~~ → **상류 PR #53까지 대조 끝**(2026-09-24). 라운드34(#53), 페이지 여백(#50·#52),
   표 행·열 공개 API(#48), 단축키 표 공개(#49) — CHANGELOG `[Unreleased]`. (`Gesture(id)`는 Avalonia 전용이라 뺐다.
   enum 순서는 포트 것 유지.)
4. ~~**다음 게시(1.3.0) 전에 남은 검증**~~ → 미게시 변경분 감사(09-24), #59 감사와 AOT 동등성 스윕 재실행(09-29)
   모두 끝났다. 1.3.0은 리포에서만 정리했다(NuGet 게시 안 함).
5. 아래 "알려진 한계"의 미수정 항목.
6. ~~**`TextForeground` → `DefaultForeground` 개명(2026-10-12, 호환 깨짐)**~~ → **2026-10-17 결정: 1.x(1.3.0)로 내고 SemVer 예외로 기록.** — 상류 PR #65가 포크(olivierjc) 기여를 받으며
   `DefaultFontFamily`/`DefaultFontSize`와 같은 줄의 이름으로 정했고, 사용자 결정으로 포트를 별칭 없이 맞췄다. 1.2.0(NuGet)에 이미
   나간 이름이라 ⚠ **API 동결(1.0) 이후 첫 제거**. 별칭은 두지 않기로 했다(사용자 결정 10-12). 게시할 때 정할 것은 하나 —
   2.0.0으로 올릴지, 1.x로 내고 CHANGELOG에 SemVer 예외로 적을지.

### 게시 전 감사 (2026-10-18) — 09-29 이후 변경분, 결함 1(데이터 손실, 상류 공통)
사용자 결정으로 src 전체 정독 대신 **09-29 감사 이후 변경분**(커밋 10개, 소스 24파일 +707/−163)만 감사했다. 정독보다 **비교 오라클**을
두 개 새로 세워 돌렸다(`PrePublishAuditTests`).
- **모델 전체 비교**: 리플렉션으로 공개 속성 전부를 비교 — 경량 JSON·.flow 2회 왕복 400시드 보존. 경계값에서 결정된 정규화 셋
  (구분선 `Indent` 미기록·문단 NaN 위 여백→0·글자 크기 ≤0→10)을 확인했다. 구분선 왼쪽 여백 메뉴는 화면에도 반영되지 않는 빈 항목이다(백로그).
- **선택 퍼즈 — 복사가 담는 글자 = 삭제가 지우는 글자**: 첫 실행에 16범위 중 8 불일치. **인라인 표 경계를 넘는 선택**이 뿌리였다.
  표 바로 뒤에서 Shift+← 한 번 → Delete가 표의 다른 셀을 전부 지움(데이터 손실). 위치 순서를 `PositionOrder` 하나로 바꾸고
  삭제·서식·텍스트·하이라이트·복사가 같은 구간(`TextRange.Covered`)을 쓰게 했다. 상세는 CHANGELOG. 상류도 같아 옮김(상류 PR #74).
- 수정 뒤: 편집 퍼즈 문서 **20,000시드 × 4범위 불일치 0**(14분), 상류의 깊은 표 생성기(인라인 표 3단) **20,000시드 0**(34분),
  편집열·명령·모델 비교 퍼즈 20,000시드 통과, 전체 **1056** 초록, 반증 7/7. 상류도 20,000시드 0, 전체 1368 + render 60, 3-OS CI 초록.
- ⚠ 넷째 함정: 같은 날 테스트 프로세스를 여러 번 강제 종료한 뒤 **OS 클립보드가 한동안 막혔다**(`Clipboard.SetText`도 실패) — 클립보드
  테스트가 UI 스레드를 붙잡아 뒤 테스트가 줄줄이 1분 시간 초과. main에서도 같아서 환경 문제로 판정, 잠시 뒤 풀림.
- ⚠ **함정 셋**(다음 퍼즈에도 해당): ① `UiThread.Run`의 본문 예산은 60초 — 넓힌 실행은 시드마다 본문을 따로 넣을 것(한 본문에 넣으면
  테스트는 시간 초과로 끝나도 UI 스레드는 계속 돈다). ② 화면에 붙이지 않은 편집기를 수만 개 만들면 XAML 쪽이 수거되지 않아 3.5 GB까지
  불어나고 기어간다 — 편집기 하나를 재사용하고 문서만 바꿀 것. ③ 하나를 재사용해도 문서를 수천 번 대입하면 1,000시드당 12초 → 45초로
  늘었다가 멈춘다(메모리는 평평) — 원인 미계측, 호스트가 겪을 패턴은 아니다.
- 화면 하이라이트: **사용자 실기 확인 완료**(2026-10-18, 표 뒤 Shift+← 1·2회, Delete, 표 앞 Shift+→, 표 전체 덮기).
- **AOT 동등성 스윕**(2026-10-18, 최종 코드): 첫 실행에서 되읽은 문서가 711 → 709자 — 범위 안 빈 문단이 복사에서 빠지는 회귀를 잡아
  고쳤다(CHANGELOG). 재실행: `control`·`toolbar` 모두 711자, JIT = AOT 바이트 동일, **10-17 스윕과도 바이트 동일**, AOT 전용 fault는
  기존 `LineMetricsOf` 하나. 테스트 1057 초록. ⚠ 교훈: 글자 수를 비교하는 퍼즈는 줄 구조(빈 문단)를 못 본다 — 스윕의 되읽기 비교가 잡았다.

### 상류 1.3.0 백포트 (2026-10-17) — 상류 PR #67·#70, 테스트 +31, 반증 완료
상류가 1.3.0을 게시(PR #72)하며 넣은 변경을 대조했다. 상세는 CHANGELOG `[Unreleased]`.
- **#70 마지막 감사**: 7건 중 5건이 여기도 있었다(크기 합의 무한대, BMP `int.MinValue`, 줄→자기 인라인 표 셀 선택 삭제,
  `.flow` document.json 무제한, 중첩 표 ←/→). 20,000셀 표 멈춤은 없음(1 s), TSV 상한은 해당 없음.
- **포트 고유 크래시 발견**: 캔버스 높이 2²⁴ DIP(16,777,216) 초과 → 첫 프레임에 stowed exception으로 프로세스 종료.
  `MaxCanvasExtent` = 1,600만 DIP로 묶음. 측정 방법: 그림 하나의 `Height`/문단 `MarginTop`을 값별 **프로세스 하나씩** 돌린다
  (크래시가 테스트 호스트를 통째로 죽이므로 theory로 묶으면 어느 값인지 모른다).
- **#67**: `NotifyDocumentChanged()` 추가, 공개 `InsertText`는 호출마다 undo 단계(키 입력은 내부 `TypeText`로 전처럼 묶임).
  기존 `ControlUndoTests` 둘은 `InsertText`를 타이핑 대용으로 쓰고 있어 `TypeText`로 바꿨다.
- 반증: 남긴 수정 11개를 하나씩 되돌리면 각각 빨강. 글자 크기·인라인 그림 크기 상한은 되돌려도 초록이라 넣지 않았다.
  전체 1041 초록, 문서·명령 퍼즈 20,000시드 통과.
  ⚠ 반증 스크립트가 `dotnet test` 출력을 파이썬에서 읽을 때 한글 로캘이면 cp949라 판정이 깨진다 —
  `DOTNET_CLI_UI_LANGUAGE=en`으로 돌릴 것.
- **#68 `ViewMode`**(사용자 결정 2026-10-17: 들임) — 맨 컨트롤은 늘 연속, 쪽은 `ViewMode = Page`, `RichEditorView`는 쪽으로 연다.
  툴바 용지 칸은 쪽 보기에서만. ⚠ 발견: 쪽 보기를 전제한 기존 테스트가 **쪽을 아예 안 그려도 모두 초록**이었다(왕복·맞춤 배율·
  여백 상자는 두 모드에서 같다) — `ViewModeTests.PageView_PutsTheDocumentOnAPage_ContinuousDoesNot`이 처음으로 쪽 배치를 본다.
- **AOT 동등성 스윕**(브랜치 `fix/upstream-1.3.0-audit-backport`, ViewMode 포함, 2026-10-17): `control`·`toolbar` 모두 되읽은 문서(711자)와
  여백/글꼴 프로브가 JIT와 바이트 동일, AOT 전용 fault는 기존 `LineMetricsOf` 하나뿐(1.2.0·10-03 스윕과 같음).
- **사용자 실기 확인 완료**(2026-10-17): 데모 View 페이지 = 쪽(용지·방향·여백 칸, 연속으로 바꾸면 흐름 배치), Toolbar/Control 페이지 = 연속에 용지 칸 없음.

### 데이터 손실 수정 (2026-10-15) — 테스트 1007 → 1010(+클래스 셋), 반증 완료
사용자 결정으로 게시할 1.3 판에 넣는다: 범위 밖 숫자(`1e400`) 읽기 거부, 인라인 표를 담은 제목·문단의 HTML 서식 손실, 앱 사이 그림
붙여넣기(사설 형식을 UTF-16 스트림으로도 읽기), 한 셀·인라인 표 셀 안 여러 문단 복사의 문단 서식(`FlattenSelection`). 상세는 CHANGELOG.
- 반증: 각 수정을 되돌리면 `DataLossFixesTests`·`DataLossFixesClipboardTests`·`DataLossFixesEditorTests`가 빨강. 퍼즈 20,000시드 통과.
- 같이 살핀 것: 셀 없는 표 — JSON·RTF·HTML 어느 경로로도 생기지 않고(행 없는 표는 이미 읽지 않음), 호스트가 코드로 만든 문서에서도
  이동·측정이 예외 없이 지나가 크래시가 아니므로 넣지 않음.
- **남은 것**: AOT 동등성 스윕(GUI를 앞으로 가져와 입력을 보냄 — 게시 전에).

### 반 픽셀 오르내림 수정 (2026-10-03) — 테스트 1001, 반증 완료
화면 패스를 픽셀 단위로(`UseExactPixelOrigin`·`SessionToControlDips`). 상세는 CHANGELOG. 반증: 렌더 진입부를 옛 두 줄로 되돌리면
`TheScreenDrawPass_DrawsInPixelUnits` 빨강. 측정(150 %, PrintWindow 50 ms × 40, 같은 바이너리 대조군): View 1400·1800 px 옛 10,538 → 0,
View 1300·컨트롤·툴바 1300/1400/1800 — 깜빡임 주기 변화 0(컨트롤 1300에서 시작 직후 한 프레임 54~73 px가 옛/새 모두 간헐적 — 별개).
사용자 실기 확인 완료(View 넓은 창). AOT 동등성 스윕(main `17bb715`, 2026-10-03): `control`·`toolbar` 모두 되읽은 문서(711자)·여백/글꼴 프로브가 JIT와 바이트 동일,
AOT 전용 fault는 기존 `LineMetricsOf` 하나뿐(1.2.0과 같음).

### 경량 JSON 작성기 (2026-10-01) — 상류 PR #62와 같은 변경, 테스트 +14, 반증 8/8
기본값 생략·한글 비이스케이프·들여쓰기 없음·메이저 버전 거부·모르는 `Type` 보고. 스키마는 `"1.0"` 그대로. 상세는 CHANGELOG.
- 호환 근거: 상류가 구 트리로 직접 확인(18문서 바이트 동일). 여기선 상류가 쓴 구·신 kitchen-sink를 같게 읽는지 테스트로 본다.
- **형식 일치화**: 대조해 보니 의미가 갈린 곳은 제목 서식 하나(상류가 렌더러 강제, `HeadingFormat`을 몰라 저장 때 버림) —
  상류가 이 포트의 모델을 들였다(상류 PR #63). 바이트 차이(상류의 로드 시 run 미합침·색 이름 표기·`Alt`/`VAlign` 순서)는 상류가,
  행 없는 표 규칙은 여기가 맞췄다. 두 레포의 같은 정본 `Fixtures/format-1.0-interchange.json`을 "읽고 다시 쓰면 바이트 동일"로 묶었다.
- 함정: 이 기계에선 시스템 클립보드가 고장(`Set-Clipboard`도 실패, main에서도 같은 8/16 실패)이라 클립보드 의존 테스트는 CI로 본다.

### 상류 라운드35 백포트 (2026-10-01) — 결함 14(상류 20건 중), 테스트 953 → 980, 반증 완료
상류 PR #59·#61(입력의 **크기·깊이**)을 여기서 먼저 쟀다. 대부분 공유 포매터라 같은 결함이 있었다. 상세는 CHANGELOG `[Unreleased]`.
- 있던 것: HTML 깊이 스택 오버플로(`0xC00000FD`) · 인라인 표 셀로 끝나는 선택 삭제가 줄 전체를 지움 · `Document` 대입 뒤
  undo가 옛 파일로 · MIME 속성 주입 · 표 증폭 3종 · `.flow` 미참조 항목 · HTML 넓은 행 예외 · `ListLevel` · script/style ·
  JPEG 채움 바이트 · 병합 앵커 · RTF 글꼴명 `;`.
- 없던 것(가드 테스트만): `InsertTable` 음수 · 한 문단 붙여넣기 · 행 없는 인라인 표 · RTF 깊은 중첩 · RTF 병합 속도 · 그림 폭탄 메모리
  (WIC 스트리밍 축소, 40000² 최대 69 MB — 대신 CPU 8.6 s). 상류의 1억 픽셀 상한은 **들여오지 않았다**(여기선 메모리 위험이 없다).
- 반증: 수정마다 되돌려 빨강. 깊이 둘(`CapDepth`, id 색인)은 테스트 호스트가 `0xC00000FD`로 죽는 것으로 확인.
  읽기 층 두 개(MIME·`ListLevel`)는 작성기가 한 겹 더 막아 처음엔 초록 → 모델 값 단정을 추가해 각자 빨개지게 했다.
- 함정: 깊은 입력 반증은 `dotnet test`가 호스트 사망 뒤 멈출 수 있다 — `Start-Job` + 타임아웃 + 바이트 복원으로 돌릴 것.

### 미게시 변경분 감사 (2026-09-24) — 결함 3(상류 공통), 테스트 910 → 930, 반증 완료
1.2.0 이후 들어온 변경(PR #52~#55, 소스 약 1,250줄)을 **자기 변경분부터** 감사했다. 셋 다 상류에도 있어 같은 수정을
상류에 옮겼다(상세는 CHANGELOG).
- **표 행·열 공개 API가 떨어져 나간 개체를 선택된 채 남겼다** → Delete가 떨어진 행을 고치고 캐럿이 문서 밖으로.
  포인터·키·메뉴는 편집 전에 선택을 풀지만 **공개 API는 거치지 않는다** — 새 공개 명령을 넣을 때마다 볼 자리.
  수정은 `AfterEdit`/`AfterStructuralEdit`의 `DropDetachedObjectSelection`(문서에서 **아래로** 걷는다. 지운 행의 셀도
  표를 부모로 기억해 부모 사슬은 "안"이라고 한다). 반증 두 방향: 끄면 3건 빨강, 늘 지우면 "남은 개체 유지" 빨강.
- **RTF 여백 왕복이 mm를 틀었다**(15 → 14.993, 픽커 5단계 전부 불일치). ⚠ 기존 테스트가 "1 twip 이내"를 계약으로
  잡아 두어 못 봤다 — **허용 오차가 결함을 계약으로 굳힌 사례.** 0.1 mm 단위이고 같은 twip으로 되돌아가는 값만 스냅.
- **스크립트 링크 차단이 HTML 입력에만** 있었다(RTF `HYPERLINK` 필드·JSON/.flow는 통과, HTML 출력으로 재방출).
  라운드34 결정("읽을 때 버린다")을 모든 입력 경로 + HTML 출력(호스트 `SetHyperlink` 대비)으로 넓혔다.
- 문제없음 확인: 클립보드 재시도(#55) — 잘라내기는 복사 내용을 동기로 잡고, 그림 복사도 바이트를 즉시 캡처한다.
- 퍼즈 **20,000시드** 통과(포매터 변경 후 레시피대로. 여백 백포트 때는 2,000시드였다).

**후속(같은 날)**:
- **퍼즈가 페이지 설정·여백·블록 위 여백(`AutoTopMargin`)을 만들고 본다** — 연산 2개(`page setup`, `object top
  margin`) + `Shape`에 `PAGE{…}`·`{mt…}`. 반증: JSON이 왼쪽 여백을 잃게 하면 446건, 구분선의 자동 간격을 0으로 읽게
  하면 578건 빨강. 넓히자마자 **결함 1건**: HTML이 빈 목록 항목을 버려(표식을 안 봄) 양옆 항목이 합쳐지고 번호 모양이
  바뀌었다(시드 8178, 20,000시드에서만). 상류 공통 — 고쳐 옮겼다. 수정 뒤 20,000시드 통과.
- **여백 AOT 프로브** — 데모 `--pageprobe=<파일>`(`PageMarginProbe`): 화면 밖 에디터로 여백 DP 설정·박싱된 값 되읽기·
  거부·문서 캡처·JSON/RTF 왕복·문서→DP 적재·툴바를 거쳐 한 줄씩 적는다. `fault-sweep.ps1`이 이것을 함께 켜고
  출력한다(`<log>.page.txt`). 키 입력은 여백에 닿지 않고, 툴바를 좌표로 누르면 좌표를 시험하게 된다.
  **2026-09-24 실측: JIT와 AOT 출력 바이트 동일**, AOT 전용 결함은 `LineMetricsOf` 하나(알려진 폴백).
  AOT 게시: 네이티브 exe 16.0MB(1.2.0 15.2MB), 게시 76MB(pdb 제외).

**남은 항목**(1.3.0 게시 전):
- ~~**AOT 동등성 스윕 전체**~~ → **2026-09-24 실측 완료**: `control`·`toolbar` 두 페이지 모두 JIT/AOT의 되읽은 문서가
  **바이트 동일**(711자, 타이핑한 문장 포함 — 공허한 비교 아님), 여백 프로브도 동일. AOT 전용 결함은 `LineMetricsOf`
  하나(알려진 폴백, 1.2.0과 같음).
- ~~**실기 확인**~~ → **2026-09-24 사용자 확인, 문제 없음**: 여백 픽커 5단계(레이블·쪽 여백), 쪽 보기의 표 선택
  왼쪽 선·그림 선택 테두리(바깥)·쪽 맨 위 그림 윗선, RTF 저장→열기 뒤 픽커 "보통".
- ~~**상류와 어긋난 곳**~~ → **2026-09-24 옮김**: 상류 라운드 9(2026-08-08)의 HTML 수정 4건 중 포트에 없던 2건 —
  빈 줄/빈 목록 항목의 `<br/>`(표식이 있으면 읽을 때 버림), 셀에 그림이 있으면 문단을 요소로. 나머지 2건(RTF 가로 병합
  기하 표기, RTF 용지)은 이미 있었다. `HtmlExternalRenderingTests`(8), 반증 3종, 퍼즈 20,000시드 통과.
  **실기 확인 완료**(2026-09-24, 사용자): 빈 줄을 복사해 Word·HWP에 붙이면 한 줄로 들어가고, 셀 속 그림은 캡션 아래에 온다. PR #57 머지.

### 메모리 쥐어짜기 (2026-09-27) — 테스트 +12, 반증 15/15, AOT 프로브 동일
처음으로 **읽는 동안**의 메모리를 쟀다(`MemBaseline` `MEMTEST_MODE=scroll`: 끝까지 넘김 → 맨 위 → 트리에서 뺌 → 다시
넣음, `win2d`: 맨 `CanvasVirtualControl`, `fonts`: 글꼴 목록). 수치는 CHANGELOG. 순서대로 효과가 컸다:
1. **화면에서 먼 그림 해제**(`ImageCache.TrimOffscreen`, 드로 패스 끝) — 그림은 마지막으로 그려진 **컨트롤 좌표**와
   사용 순서를 기록하고, 뷰포트 ±1화면 밖을 LRU로 32 MB(`ImageOffscreenBytes`)까지 줄인다. 보호 판정을 "이번 패스에
   그렸나"로 하면 안 된다 — 스크롤은 새로 드러난 띠만 다시 그리므로, 화면에 있는 그림도 여러 패스 동안 안 그려진다.
2. **레이아웃 캐시 LRU**(`TrimLayoutCache`, 256 + 여유 128) — 드로 패스 끝에서만 한다. 그때는 어느 걷기도 레이아웃을
   쥐고 있지 않아 쓰는 중인 것을 Dispose할 수 없다(2048 clear-all은 그 보장이 없어서 캡을 크게 둔 것).
3. **Unloaded 해제** + **디바이스 Trim**(해제 2초 뒤 디바운스). 텍스트만 스크롤 뒤의 GPU 증가분(~90 MB)은 대부분 XAML
   가상 표면 타일이라 Trim으로 안 준다(4 MB) — 스크롤 멈춤마다 Trim하지 않는 이유.
4. **글꼴 목록** — `CanvasTextFormat.GetSystemFontFamilies(string[])`. ⚠ **AOT 함정 두 개를 프로브가 잡았다**(JIT 테스트는
   통과): `CanvasFontSet.GetPropertyValues`는 비blittable 구조체 배열(`CanvasFontProperty[]`)이라 AOT에서 실패, 로캘 목록을
   컬렉션 식 `[..]`으로 넘기면 컴파일러 합성 형식이라 CCW 생성 실패. 둘 다 조용히 기본 글꼴 6개로 폴백했다.
   데모 `--pageprobe`에 `fonts` 줄(개수 + FNV 해시)을 넣어 `fault-sweep`이 JIT/AOT를 diff한다.

- 레버가 아닌 것(측정으로 확인): **고정비 ~37 MB는 전부 Win2D**(맨 CanvasVirtualControl 111.6 > 빈 에디터 108.3 MB) ·
  되돌리기(이미 요소당 155 B로 실측 보정) · 모델 객체(런 ~100 B) · 텍스트 로드의 네이티브 증가분(DirectWrite 몫, 문단 수에 준선형).
- **상류 후속 후보**: 상류 `_layoutCache`는 **측정 경로도** 같은 캐시를 써서 문서 전체(최대 10,000)를 들고 있다 — 포트가
  2026-06에 높이/레이아웃을 분리하기 전 모양. Avalonia `TextLayout`은 관리 객체라 규모는 따로 재야 한다(계측 먼저).
- **실기 확인 완료**(2026-09-28, 사용자, 문제 없음): 긴 사진 문서를 끝까지 스크롤했다 돌아올 때의 자리표시, 탭 전환 뒤
  그림 표시, 툴바 글꼴 목록 전체. PR #59.

### PR #59 감사 (2026-09-29) — 결함 1(성능), 테스트 +2, 반증 3
09-24 감사 뒤에 들어온 자기 변경분(메모리 쥐어짜기, 라이브러리 ~250줄)만 골라 감사했다. 정독형 전수조사는 하지 않았다.
- **결함: 레이아웃 LRU가 그 패스 자신의 작업 집합을 잘랐다.** 한 패스가 384개(256 + 여유 128)를 넘게 쓰면, 먼저 그린 것이
  패스 끝에는 가장 오래된 것이 되어 버려진다. 캐럿 깜빡임은 캔버스 전체를 다시 그리므로 **아무 변경 없이 0.5초마다 346개**를
  만들고 버렸다(30×20 표, `LayoutBuilds` 훅으로 계측). 첫 프로브는 "재생성 0"으로 나왔다 — 남은 256개 집합만 비교해서다.
  **남은 것 말고 만든 수를 셀 것.** 단서는 상류 대조였다: 상류 WIP(`perf/layout-cache-measure-split`)의 같은 LRU가
  `renderStart` 이후 쓴 것은 건드리지 않는다. 같은 모양으로 고쳤다(`TrimLayoutCache(passStart)`). 반증: 보호를 끄면 346.
- 문제없음 확인(추적): 레이아웃을 await 너머로 쥐는 경로 없음(`BuildTextLayout` 호출부 전부 동기, 인라인 표 walk는 핀) ·
  캔버스 무효화는 전부 전체 무효화라 보이는 그림의 위치 기록이 늘 새로 찍힘 · 인쇄/벡터 PDF는 D2D가 비트맵 참조를 따로 잡고
  해제된 그림은 "한 번도 안 그린 그림"과 같은 상태(기존 인쇄 테스트가 덮음) · `CanvasDevice.Trim`은 Win2D가 D2D 리소스 잠금을
  잡고 부른다(멀티스레드 팩토리 — 다른 스레드의 Win2D 렌더와 겹쳐도 안전).
- 새 테스트: 트리에서 빼기 → API 편집 → 다시 넣기 2회(반증 2: 표식/문단 레이아웃을 Dispose만 하고 남기면 다시 그릴 때 실패) ·
  변경 없는 패스는 레이아웃을 만들지 않는다.
- 알고 둔 것: 같은 그림(내용 해시가 같은 키)이 멀리 떨어진 두 곳에 있으면 위치 기록은 마지막으로 그린 쪽 하나다. 화면에 있는
  쪽이 해제되는 경우가 있어도 결과는 다음 그리기의 자리표시 한 번뿐이다.
- ~~**AOT 동등성 스윕 재실행**~~ → **2026-09-29 실측, 이 수정 포함**: `control`·`toolbar` 두 페이지 모두 JIT/AOT의 되읽은
  문서가 **바이트 동일**(711자, 타이핑한 문장 포함), 여백·글꼴 프로브 동일(글꼴 236개 — 폴백이면 6개). AOT 전용 fault는
  `LineMetricsOf` 하나(알려진 폴백, 1.2.0과 같음). AOT 게시: 네이티브 exe 15.2 MB, 게시 74.7 MB(pdb 제외).

### 클립보드 경합 재시도 (2026-09-24, PR #55)
클립보드 기록·관리자가 변경 직후 클립보드를 잠깐 연다(`CLIPBRD_E_CANT_OPEN`). 모든 호출부가 이 오류를 삼켜
붙여넣기 6%·복사 6%가 조용히 실패했다(개발 PC 실측). 그 오류만 **await**로 20 ms × 10회 재시도 — `Thread.Sleep`은
안 된다(잠근 쪽이 우리 UI 스레드에 형식 렌더링을 요청 중). `ControlFeatureFlagTests`의 HTML 붙여넣기 간헐 실패의
원인이었다. 결정적 테스트는 없다(같은 프로세스에서 잡은 클립보드는 실제 경합과 동작이 다르다).

### 상류 라운드34 백포트 (2026-09-23) — 테스트 832 → 862, 결함 14(보안 2 포함) + 동작 변경 3, 반증 완료
상류 결함 32건과 결정 4건을 **이 포트에서 먼저 측정**했다. 빨강이 된 것만 고쳤다(상세는 CHANGELOG).
- **보안 2건**: UNC 그림(SMB/NTLM), 스크립트 링크 — 둘 다 포트에도 있었다.
- 이미 맞던 것이 많다 — 포트는 블록 위치 맵으로 그리고(디코드 실패 그림이 자리를 지킴), 인용 막대를 한 함수로 그리며,
  인라인 그림 삭제가 캐럿을 옮긴다. 대응 코드가 없는 것: 래스터 PDF 채널 순서(포트는 Print to PDF), `IsCellOf`.
- ⚠ **헛도는 테스트 둘을 잡았다**: ① 맨 앞 삽입을 볼 때 문서 첫 빈 문단을 걸러 내 포트의 빈 머리 문단까지 가림
  ② 캐럿이 문서 안인지를 **부모 사슬**로 봄 — 떨어져 나간 노드도 옛 부모를 기억해 "문서 안"으로 나온다. 문서의 문단
  목록(`AllParagraphs`)으로 볼 것.
- 여백 메뉴 클릭을 `PickMargin`으로 분리(메뉴 항목의 Click은 코드에서 일으킬 수 없다).

### 포인터 파이프라인 (2026-09-20) — 1~3단계 완료, 테스트 815 → 832, 결함 1건(포트 전용), 반증 16종
포인터 처리기가 이벤트에서 읽는 것은 **위치·오른쪽 버튼·모디파이어·캡처** 넷뿐이다. 그것을 `PointerStep`으로
묶고 캡처를 `IPointerCapture`로 추상화해(`RichEditor.PointerPipeline.cs`) 처리기를 어댑터로 줄였다. 테스트는
`FakeCapture`로 **누르기→캡처→이동→놓기→캡처상실**을 실제 순서로 구동한다 — 해제가 캡처 상실을 **동기로**
일으키는 것까지. 포인터 경로의 `Ctrl`/`Shift` 정적 키보드 읽기도 전부 step으로 옮겨, Ctrl 복사 끌기·Ctrl+클릭
링크·Shift 선택·Ctrl+휠이 처음으로 자동 검증에 들어왔다. 공개 표면 변화 없음(전부 `internal`).
- **결함(포트 전용)**: **캡처를 잃은 텍스트 끌기가 무장된 채 남아 다음 클릭이 드롭을 수행했다.** 옛 주석은
  이것을 의도라고 적고 있었다("끝내면 텍스트가 떨어진다") — *끝내기*와 *떨어뜨리기*는 다르다. 개체 끌기와
  같은 규칙으로 `CancelTextDrag()`를 만들어 캡처 상실·문서 교체에서 부른다. 상류엔 문서 내 텍스트 끌기가
  없어 대조할 선례가 없었다.
- ⚠ **반증이 가르쳐 준 두 가지**: ① **열 끌기 놓기 순서를 뒤집어도 아무것도 안 빨개진다** — 캡처 상실이
  열 끌기는 *취소*가 아니라 *완료*하고 `FinishColumnResize`가 멱등이라 실제로 무해하다(상류와 같다).
  순서 규칙이 힘을 쓰는 곳은 **캡처 상실이 취소하는 경로**(표 그리기·개체 끌기)뿐이다. ② **가짜가 캡처
  상실을 동기로 안 쏘면 깨진 순서도 통과한다** — 보증이 가짜의 충실도에 얹혀 있으므로 호출 순서
  `capture → release → lost`를 테스트가 직접 단정한다.
- ⚠ **하네스 함정(제품 아님)**: 공유 에디터에 **같은 좌표를 밀리초 간격으로** 누르면 다중 클릭이 되어
  누르기가 끌기 무장 대신 단어 선택이 된다. 실패 메시지는 제품 결함처럼 보인다 — `Hosted`와 `NoRepeat`가
  `_lastPressTime`/`_clickCount`를 초기화한다.
- **테스트 seam 1개 추가**(`internal`): `RichEditor.LaunchOverride` — 어느 제스처가 링크를 여는지는
  브라우저를 띄우지 않고는 단정할 수 없었다. 결정(`IsLaunchableLink`)은 전부터 직접 시험돼 있었고, 이제
  거기 **닿는 경로**까지 덮는다.

## 알려진 한계 (의도적)
- **HWP는 RTF 중첩 표를 구현하지 않는다** — `\nestcell`을 버리고 중첩 셀 텍스트를 이어 붙인다. 우리 출력은
  상류와 바이트 동일하고 Word는 정확히 읽는다. 포트 결함이 아니다.
- 모든 행이 똑같이 병합된 표는 RTF에서 한 열로 접힌다(파일에 격자 단서가 없다 — 렌더는 동일).
- 중첩 표의 **열 너비**는 RTF의 무시 가능 그룹에 있어 기본값으로 들어온다.

## 재사용할 검증 레시피
이 코드베이스에서 결함을 실제로 잡아온 수단은 정독이 아니라 아래다.

- **AOT 동등성 스윕** (`tools/fault-sweep.ps1`) — **AOT는 렌더돼도 동등하지 않을 수 있다**(1.1.0이 그래서
  깨졌다). 같은 편집 순서를 JIT와 AOT 게시본에 돌려 ① 라이브러리가 보고한 fault 집합 ② `Ctrl+A`/`Ctrl+C`로
  되읽은 문서 텍스트를 비교한다. 채널은 데모의 `--faultlog=<경로>`.
  ```
  dotnet publish samples/.../WinUIRichEditor.Demo.csproj -c Release -r win-x64 --self-contained true \
    -p:Platform=x64 -p:PublishAot=true -p:PublishTrimmed=true
  tools\fault-sweep.ps1 -Exe <jit exe> -Log C:\tmp\faults-jit.txt   # 대조군
  tools\fault-sweep.ps1 -Exe <publish\...exe> -Log C:\tmp\faults-aot.txt
  ```
  ⚠ **키만 주입하면 아무 데도 안 간다** — 데모 컨트롤 페이지는 클릭 전엔 캔버스에 포커스가 없어, 입력 0인
  세션이 "fault 없음"으로 정상처럼 보인다(그래서 phase 0에 마우스 클릭이 있다). 되읽은 문서가 비면 비교는
  공허하다. `tools/uia-probe/drive-demo.ps1`에는 아직 이 클릭이 없다.
- **랜덤 편집열 퍼즈** (`DocumentFuzzTests`) — 정독이 못 보는 "안 시험한 조합"을 잡는다. 포매터를 건드리면
  `RICHEDITOR_FUZZ_SEEDS=20000`으로 **시드를 넓혀** 돌릴 것(기본 400, 결함 하나는 200시드에서만 나왔다).
- **왕복은 2회** — 1회로는 "구분자가 내용이 되어 매번 쌓이는" 계열이 안 보인다(실제로 세 번 나왔다).
- **반증(falsify)** — 수정을 되돌려 새 테스트가 **빨강이 되는지** 확인. 공허한 테스트를 여러 번 잡았다
  (16:1 정수비라 결함이 가려진 앨리어싱 테스트, 현재 대상만 읽어 누수가 안 보이던 구독 테스트).
- **성능 측정**: `$env:RICHEDITOR_PERF=1` + `dotnet test ... --filter PerfProbe` → `perf-report.txt`
  (경로는 `RICHEDITOR_PERF_REPORT`). **Release로 돌릴 것**(Debug는 `WeakReference` 판정이 다르게 나온다).
  ⚠ 성능 가설은 **계측으로 먼저 확인**할 것 — 읽어서 세운 후보는 전부 빗나갔고, 임시 카운터 하나가 한 번에 찾았다.
- **UIA 알림 측정** (`tools/uia-probe`) — 데모 실행 → `dotnet run --project tools/uia-probe -- 22` →
  다른 셸에서 `drive-demo.ps1`. ⚠ "UIA에 노출되는가"만 보면 알림이 하나도 없는 빌드도 통과한다 — **이벤트 수**를 볼 것.
  내레이터로는 이 검증을 못 한다(소리뿐).
- **캐럿 깜빡임 측정** (`tools/measure-caret-blink.ps1`) — 60ms 간격 `PrintWindow` 캡처의 픽셀 변화 간격.
  켬 → 평균 ≈ `CursorBlinkRate`, 끔 → 변화 0회 **+ 캐럿은 계속 보여야 한다**. ⚠ 변화 0회는 단독으로 증거가
  아니다(포커스 없는 에디터도 0). 설정은 `control keyboard` 슬라이더로 바꿀 것 — 레지스트리를 고치면 재로그인해야 반영된다.
- **창 캡처**: `tools\capture-window.ps1 -ProcessName WinUIRichEditor.Demo -Out shot.png`. WinUI 3는
  `PW_RENDERFULLCONTENT`(플래그 2)여야 캔버스가 나온다. 데모는 `--page=control|readonly|toolbar|view`로 시작 페이지 지정.

### 함정 (실제로 밟은 것들)
- **테스트 파일을 `%TEMP%` 스크래치패드에 두지 말 것** — WinRT `StorageFile`이 거부해 피커가 `E_FAIL`로 던진다.
  대화상자가 아예 안 떠서 "파일이 안 열린다"로 보인다. 픽스처는 **`Documents`** 에.
- **데모 빌드 순서**: `dotnet build WinUIRichEditor.slnx` **먼저**, 그다음 데모 csproj(데모는 AnyCPU 출력을
  참조한다). 데모만 빌드하면 "성공"이라면서 옛 라이브러리를 들고 간다 — **DLL 타임스탬프로 확인**할 것.
  데모 exe는 `bin\x64\Debug\...`에 나온다.
- **테스트 실행은 `dotnet test <csproj>`**(빌드 포함). `--no-build`는 다른 출력 경로의 스테일 DLL을 돌린다.
- **NuGet 소비자 스모크**: 데모 csproj를 본떠 `WindowsPackageType=None` + 메타패키지 + `WinUIRichEditor`
  `PackageReference`. ① 비동기 API를 UI 스레드에서 `.GetResult()`로 블록하면 **데드락** ② `DispatcherQueueTimer`를
  지역 변수로 두면 GC됨 ③ `FocusEditor()`는 레이아웃 전 `false`(실패 아님) ④ **패키지의 XML 문서는 소비자 출력
  폴더로 복사되지 않는다** — 복원된 패키지에서 볼 것.
- **OS 클립보드 테스트는 간헐적으로 빨갛다**(다른 앱과의 경합). 단독 재실행으로 먼저 확인하고 diff를 의심할 것.

## 결정 사항 (고정)
되돌리기 전에 여기를 읽을 것. 전부 측정 또는 사용자 결정으로 고정된 것이다.

- **줌은 엔진이 인다**(상류는 뷰의 `LayoutTransformControl`) — **수렴하지 않는다.** `CanvasVirtualControl`은
  즉시모드 래스터 표면이라 위에 XAML 변환을 걸면 이미 래스터화된 출력을 확대해 200/300%에서 글자가 뭉갠다.
  크리스프하려면 스케일이 `ds.Transform`까지 내려가야 하고, 그 순간 엔진이 줌을 알아야 한다. 대가(`EffectiveZoom`
  15곳, `ViewToDoc`/`DocToView` 16곳)는 `ControlZoomTests`로 갚았다. 어느 쪽으로 통일해도 한쪽이 나빠진다.
- **문자 토글(굵게·기울임·밑줄·취소선)은 Word 방식** — 대상이 전부 그 서식이면 끄고, 아니면 모두 켠다.
  런마다 뒤집던 옛 동작으로 되돌리지 말 것. 수렴은 **상류가 이쪽으로** 오는 방향이다.
- **제목의 굵게·크기는 글자 속성** — 제목을 적용할 때마다(같은 수준 재적용 포함) 모든 글자에 쓰고, 그 사이의
  변경은 그대로 반영한다. 렌더러는 제목을 강제하지 않는다. 옛 문서(`HeadingFormat` 없는 JSON/.flow, 상류 파일)는
  편집기가 받을 때 한 번 변환하고 **직렬화기는 변환하지 않는다**. 상류는 여전히 강제한다 — 수렴 대상 아님.
- **줄 간격은 HWP 기준** — 글자 크기의 %(기본 160%), 문단 기본 아래 여백 0. 상류와 같은 변경.
- **렌더러가 강제하는 서식은 그려진 대로 보고하고, 그것에 대한 토글은 아무것도 하지 않는다** — 링크의 밑줄·파랑.
  대상이 전부 강제 서식이면 Ctrl+B/U는 변경도 언두 단계도 없다. 섞여 있으면 강제 서식은 "켜진 것"으로 친다.
- **타이핑한 글자의 서식은 캐럿 앞의 가장 가까운 글자에서, 이미지는 건너뛰고, 없으면 뒤에서**(Word 방식) —
  삽입(`TryInsertTextCore`)과 캐럿 보고(`CaretFormatRun`)가 `TypingSource` **하나**를 쓴다. 따로 두지 말 것:
  따로 있던 동안 이미지 옆 4개 위치에서 툴바와 타이핑이 달랐다.
- **링크 끝·시작에서 친 글자는 링크가 아니다**(Word 방식) — 링크는 양쪽 글자가 같은 링크일 때만 이어진다.
- **문서가 아닌 입력은 거부하고 열린 문서를 지킨다** — `LoadJson`/`LoadJsonAsync`/`LoadPackageAsync`는
  `Blocks` 없는 JSON을 `JsonException`으로, `document.json` 없는 zip을 `InvalidDataException`으로 거부한다.
  리터럴 `null`만 빈 문서다. 빈 문서로 읽으면 "저장됨"이 되어 다음 저장이 원본을 덮는다.
- **페이지 설정은 호스트 기본값에서 시작한다** — 설정 없는 문서·새 문서는 호스트가 코드로 정한 값에서 시작하고
  직전 문서의 값을 물려받지 않는다. 툴바의 용지·방향 선택은 열린 문서의 편집이다.
- **이미지·표를 끈 에디터에 들어오는 내용은 적응한다** — 붙여넣기(모든 리치 형식)와 `InsertHtml`에서 이미지는
  버리고 표는 셀 글자로 푼다. 이미 문서에 있는 내용(텍스트 드래그)과 `Load*`는 적응하지 않는다.
  `AllowImages`/`AllowTables`는 **추가**를 막는 플래그다.
- **`TargetProperty`는 `object`로 등록** — `RichEditor`로 형식을 두면 `{Binding}`이 null을 넣는다(측정).
  바인딩 엔진이 XAML 형식 메타데이터로 대입을 검사하는데, 앱은 자기 마크업이 이름을 댄 형식에만 그것을 만든다.
- **편집 중 링크는 Ctrl+클릭으로 연다**(Word 방식). 상류는 일반 클릭 — 상류 사용자 결정(2026-09-23)으로 유지되는 알려진 분기.
- **붙여넣은/읽은 HTML의 스크립트 링크는 읽을 때 버리고, 네트워크 공유 `file://` 그림은 설정과 무관하게 읽지 않는다**(상류와 같음).
- 렌더 백엔드 **Win2D** · 패키징 **Unpackaged**(MSIX 아님) · **Native AOT** 게시 가능 · 컨트롤은 **XAML 없는 코드 전용**.

## 보류 / 백로그

### 1.4 후보 (마이너 — 공개 API 추가)
- **찾기 막대를 독립 컨트롤로** (`RichEditorFindBar` 같은 이름, `Target` 속성 하나) — 2026-10-18 사용자 확인.
  지금 찾기는 세 층으로 나뉜다: 엔진·상태·단축키는 컨트롤(`FindNext`/`ReplaceAll`/`SetFindHighlight`/`FindRequested`),
  툴바는 요청 버튼 하나, **막대 UI는 `RichEditorView` 안에만**(`RichEditorView.FindBar.cs`). 그래서 뷰 없이
  `RichEditor` + `RichEditorToolbar`를 조합하는 호스트(데모 Toolbar 페이지 같은)는 Ctrl+F·툴바 버튼이 요청만 내고
  막대를 못 얻는다 — `FindRequested`를 직접 구현해야 한다.
  - 막대를 **툴바로 옮기지는 않는다**: 툴바는 `ToolbarLevel`로 밀도가 바뀌는 명령 줄이고, 막대는 열고 닫히며
    바꾸기 줄로 펼쳐지는 상태 있는 입력 UI다(Word·VS Code·브라우저도 편집 영역 위의 별도 막대).
  - 할 일: 막대를 컨트롤로 떼어 내고 뷰는 그것을 쓴다(동작 그대로, `ShowBuiltInFindBar` 유지). 맨 컨트롤 호스트용으로
    "컨트롤이 `FindRequested` 구독자 없이 Ctrl+F를 받으면 무엇을 하나"를 정할 것(지금은 아무것도 안 함 — 툴바 버튼도
    구독자가 있을 때만 보인다, `FindUiChanged`). 현지화 문자열·포커스 반환·Esc 닫기·하이라이트 해제 규칙은 지금 뷰 것을 옮긴다.
  - **상류와 같이**: 상류도 같은 구조(`RichEditorView`의 찾기 막대)라 이름·속성을 맞춰 함께 낸다. 공개 표면 대조는 기계적으로.
- **인쇄를 파일 액션에서 분리** — 2026-10-18 사용자 판단. 지금 인쇄 버튼은 `ShowFileActions`가 켜져 있고 **그리고**
  호스트가 `PrintRequested`를 구독했을 때만 보인다 — 인쇄는 쓰고 내보내기·가져오기는 원치 않는 호스트(파일은 앱이 관리)를 못 받는다.
  - **`ShowPrintAction`**(툴바 DP, `RichEditorView`가 전달)을 `ShowFileActions`와 따로 둔다.
  - **내장 인쇄**: 처리기가 없어도 `WindowHandle`이 있으면 `RichEditorPrintHelper.ShowPrintUIAsync`로 인쇄 — 내보내기·가져오기가
    HWND만으로 내장 피커를 쓰는 것과 같게. `PrintRequested`를 구독하면 호스트 처리기가 우선.
  - **Ctrl+P**를 단축키 표에(`RichEditorShortcutId`에 항목 추가 — 공개 표면 추가).
  - ⚠ 동작 변경: `ShowFileActions = false`에 `PrintRequested`를 구독해 둔 호스트는 인쇄 버튼이 새로 보인다 — CHANGELOG "올릴 때
    확인할 것"에 적을 것.
  - 상류도 같은 묶음(`ShowFileActions`/`PrintRequested`)이라 이름을 맞춘다. 상류의 인쇄는 플랫폼별이라 내장 인쇄는 포트 전용일 수 있다.
- ~~**구분선의 "여백 → 왼쪽" 메뉴가 아무 일도 안 한다**~~(게시 전 감사 2026-10-18) — 2026-12-03 확인: 지금 코드엔 구분선에
  여백 메뉴를 다는 경로가 없다(`MarginMenu`는 문단·그림·표만). 상류도 같다. 닫음.

### 실수요가 생기면
실수요가 생기면 그때 꺼낼 항목. **파리티 갭 아님**(상류에도 없다).
- **암호화 `.flow` 저장** — 지금 구현 안 함(수요 근거 없음). 만들게 되면 *제대로*: 현대 KDF(Argon2id 등,
  PBKDF2는 앵커하지 말 것), 평문 `.flow`와 공존하는 외부 봉투, 분실 시 복구 불가 경고, 편집 중 평문이
  UI/임시파일로 새지 않게. **어중간하게 넣어 "암호화됐다"는 잘못된 안심을 주는 건 금지**
  (우회로: 7-Zip AES / BitLocker·VeraCrypt로 감싸면 된다).
- **미측정 성능 후보 2건**(옛 `implementation_plan.md`에서 살아남은 것 — 그 파일은 2026-09-20에 지웠다.
  나머지 제안은 이미 반영됐거나(`FindCell`은 `Parent` 기반) 근거가 없었다):
  ~~① `EvictLayouts()`가 캐시를 전부 비운다~~ → 2026-09-27: 주석을 "안전망"으로 고치고, 평상시 경계는 드로 패스 끝의
  LRU(`TrimLayoutCache`)가 맡는다.
  ② `GetImageCount()`가 호출마다 트리를 훑는다(`AfterEdit` 경로).
  ⚠ 둘 다 **계측부터** 할 것 — 이 리포에서 읽어서 세운 성능 가설은 전부 빗나갔다.

## 메모
- 상류 경로: `C:\Users\centw\source\repos\AvaloniaRichEditor`.

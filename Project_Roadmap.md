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

## ✅ 현재 상태 (2026-12-25 · NuGet 최신 **`1.4.1`**, `1.5.0` 준비 끝 — 게시 전)

| | |
|---|---|
| 릴리스 | 1.0.0(07-31, **API 동결**) → 1.1.0(08-07) → 1.1.1(09-06, AOT 결함 수정) → 1.2.0(09-20) → 1.3.0(10-18, 개명 하나 SemVer 예외) → 1.4.0(12-05, #94) → **1.4.1(12-05, #96·#97 결함 수정만, 상류 1.4.1과 같은 판)** |
| 미릴리스 (main) | PR #100~#109 — 상류 #115~#119 대조(호스트 API·`Run.Tag`·보안), HTML 왕복 2건, 포인터 제스처 통합, 상류 12-18 감사 백포트 3차까지, 클립보드 RTF 끝 NUL, 창 비활성 시 끌기 종료. CHANGELOG `[1.5.0]` |
| 다음 버전 | **1.5.0**(마이너) — 버전·릴리스 노트·CHANGELOG·`PublicAPI` 이관(11줄) 끝, 태그 전 |
| 빌드 | 라이브러리 0 warn / 0 err (테스트 프로젝트에 xUnit1031 1건 — 블로킹 대기, 기존) |
| 테스트 | **2,083**(`claude/speed-candidates`, 2026-12-25): 전부 통과. 한 프로세스로 약 5분, 클래스를 다섯으로 나눠 함께 돌리면 약 80초. 간헐적으로 빨강이던 `HugeButFiniteSizesInAFile…`의 원인을 찾았다 — 누가 테스트 창을 **최소화**하면 창이 그리지 않는다. 이제 기다리는 쪽이 창을 포커스 없이 되살린다(`UiThread.WaitForDraw`). 첫 그리기 **전에** 최소화되면 캔버스에 장치가 없어 그림 디코드도 실패한다(`ControlImageDecodeTests`, 같은 방법으로 막음). OS 클립보드 테스트는 여전히 경합으로 간헐적 빨강. 실기 확인과 동시에 돌리지 말 것 |
| AOT | 마지막 동등성 스윕 2026-12-25(1.5.0 준비 때): `control`·`toolbar` 되읽은 문서·여백 기록 JIT/AOT 바이트 동일, fault 0. ⚠ **그 뒤 전수조사(아래 첫 절)가 들어왔으므로 게시 전에 다시 돌려야 한다.** 네이티브 게시 빌드는 그 변경까지 넣고 통과했다(새 경고 0, exe 15.9MB) |
| 공개 표면 | Shipped **686**줄, Unshipped 0줄 |

## 다음 우선순위

0. ~~**전수 검토의 남은 결함**~~ → 2026-12-22 고침(아래 절). 상류에도 옮겼다(상류 PR #133, 병합).
1. **1.5.0 게시 준비**(사용자가 정할 때) — `PublicAPI.Unshipped.txt` → `Shipped.txt` 이관, `<Version>`·`PackageReleaseNotes`,
   CHANGELOG `[Unreleased]` → `[1.5.0]`, README 상태. 게시 전 생략 금지: **AOT 동등성 스윕**(12-17 이후 #101~#109가 더 들어왔다),
   NuGet 소비자 스모크, 실기 확인(#100 본문의 GUI 확인 목록 + #103·#109의 끌기/리사이즈). ⚠ `v*` 태그 푸시 = NuGet 게시.
2. ~~**명령 × 선택 상태 행렬**~~ → 2026-12-20 이식(아래 절). 이 레포만의 결함 0. 같은 글자로 모두 바꾸기의 Undo 단계는
   2026-12-22 두 레포에서 함께 고침.
3. **실기에만 있는 검증 항목**: AltGr 자판(`KeyRoutedEventArgs`를 만들 수 없어 자동 검증 밖), IME 조합, 포커스·캐럿 깜빡임.
4. 양쪽이 남긴 것: 그래핌 클러스터 안에서 멈추는 ←/→·Backspace. 아래 "보류 / 백로그"의 마이너 후보 2건(찾기 막대 컨트롤, 인쇄 분리).

## main의 미릴리스 변경 (1.4.1 이후, 최신이 위)

### 속도·메모리 후보 넷 (2026-12-25, 브랜치 `claude/speed-candidates`)
- 전수조사에서 남긴 후보 가운데 속도와 메모리 넷이다. 잰 값은 CHANGELOG `[1.5.0]`. 공개 API 변경 없음. 테스트 `ControlCaretBlinkTests`·`ControlPictureCostTests`, 고친 곳을 하나씩 되돌려 빨강을 확인했다.
- **깜빡임은 캐럿 자리만 그린다**(`InvalidateCaret`, 자리는 `DrawCaret`이 기록하는 `_caretDrawnAt`). ⚠ 전에는 0.5초마다 전체를 다시 그려서 **다시 그리기를 잊은 명령도 가려졌다**. 이제 보이는 것을
  바꾸면 반드시 `InvalidateCanvas()`나 `RelayoutToViewport()`를 불러야 한다. `WhateverChangesTheView_AsksForARepaint`가 무작위 명령·속성·포인터로 이것을 찾는다(`RICHEDITOR_REPAINT_SEEDS`). 호스트가 모델을 직접
  고쳤으면 `NotifyDocumentChanged()`를 불러야 화면에 나온다.
- **화면 읽기 도구의 글**은 다음 편집까지 둔다(`_automationText`). `_paraIndexMap`과 같은 두 곳(`MarkTextChanged`, `RelayoutToViewport`)에서 버린다. 명령 퍼즈가 단계마다 문서와 대조한다.
- **그림의 상한**(`ImageDecoder`): 비트맵 `MaxBitmapPixels`, 원본 `MaxWholePixels`(통째로 풀어야 하는 형식)·`MaxStreamedPixels`(한 줄씩 나오는 형식). 상류의 1억 화소(`MaxDecodePixels`)는 형식을 가리지 않는다.
- **인쇄 그림**은 쪽을 그리기 시작할 때 `PrintKeepBytes`(64 MB)까지만 남긴다. 여러 쪽에 나오는 로고는 남고, 푸는 버퍼는 하나를 다시 쓴다.
- **한 화소 오차**(Win2D의 결함, 이번에 드러났다): 화소 단위 세션에서 Win2D는 칸의 자리를 DIP `float`로 들고 있다가 **버림**해서 화소로 바꾼다(`GetOffsetInCorrectUnits`). -64화소가 175%에서 -65가 된다.
  125·250%는 자리의 2.3%, 225%는 6.3%, 175%는 9%이고 100·150·200%에는 없다. `SessionOrigin`이 Direct2D의 변환을 직접 읽어 `UseExactPixelOrigin`이 바로잡는다. 컨트롤 좌표가 필요하면
  `SessionToControlDips(ds, _originShift)`로 물을 것. AOT 빌드로도 확인했다(175%로 흉내 내어 202곳 가운데 47곳을 바로잡고 어긋난 곳 0).
- **화면 대조**: 창을 `PrintWindow`로 찍어 "캐럿 자리만"과 "전체"를 견줬다. 100%에서는 화소까지 같고, 125~225%는 배율을 흉내 내어 보았다(`DpiScale` + `RenderTransform`): 깜빡임마다 달라지는 화소 0. 칸의 첫 줄에
  걸친 글자 획 몇 화소가 전체를 그릴 때와 조금 다르다(Direct2D). ⚠ 흉내 낼 때 캔버스 크기가 화소로 떨어지지 않으면 합성기가 늘려 그려 거짓 차이가 나온다. **배율이 100%가 아닌 실제 화면은 아직 보지 못했다.**
- **상류**: 깜빡일 때 전체를 다시 그리던 것과 `SavePdf`가 모든 쪽의 그림을 들고 있던 것은 상류에도 있어 함께 고쳤다(2026-12-25, 상류 브랜치 `claude/speed-candidates`: 캐럿을 제 컴포지션 비주얼로, 그림은 쪽마다 놓는다). 거기서 찾은 결함(누를 때 옛 캐럿이 남던 것)은 여기에 없다. 그림 상한은 상류에 먼저 있었고, 화면 읽기용
  텍스트 인터페이스는 Avalonia에 없다.

### 글자 배경색을 RTF에서 Word와 한글 모두에 (2026-12-25, 브랜치 `claude/speed-candidates`, 두 레포에서 함께)
- 테스트 `RtfTextBackgroundTests`(두 레포에 같은 이름). 쓰기: Word 형광펜의 16색(`IsWordHighlight`)은 `\highlightN`, 나머지는 `\chshdng0\chcbpatN`. 읽기: `TextBackground` — 형광펜이 음영 위, 음영은 `\chshdng`(1/100 %)만큼
  `\chcfpat`를 `\chcbpat`에 섞은 색. Word의 "문자 음영" 단추는 `\chshdng1500\chcfpat0\chcbpat0`이다.
- 실측(Word 16, 한글 2024, RichEdit): Word는 `\highlight`를 16색으로 바꾸고 `\chcbpat`는 그대로 그린다. 한글은 둘 다 제 색이고 스스로는 `\chcbpat`를 쓴다(둘이 함께 있으면 `\chcbpat`). RichEdit은 `\highlight`만 읽는다.
  `\cb`는 셋 다 무시한다. ⚠ `\chcbpat0`은 한글에서 **검정**이다 — 배경을 끝내려고 쓰지 말 것.
- ⚠ 한글은 그룹 밖의 글에 앞 문단의 음영을 이어 그린다. 그룹 없이 나가는 것은 글머리표뿐이라 그 앞에 `\plain`을 쓴다(`WriteListMarker`).
- 상류에서 하나를 더 찾아 고쳤다: 반투명 색이 투명도를 잃고 나가 옅은 회색이 검정이 되던 것(여기는 전에 고쳤다).
- **고치지 않은 것**: 문단(`\shading`)과 셀(`\clshdng`)의 무늬 비율은 읽지 않는다. 채운 색만 읽는다.

### 파일 하나하나 전수조사 (2026-12-25, 브랜치 `claude/full-audit-1225`)
- 소스 파일을 하나씩 읽고 상류의 같은 조사(라운드 37, 상류 76a79f4)와 대조했다. 목록과 잰 값은 CHANGELOG `[1.5.0]`의 "파일 하나하나 전수조사". **공개 API 변경 없음.**
- 새 테스트 311건: `EditingAudit20261225Tests`·`ControlAudit20261225Tests`·`FormatAudit20261225Tests`(이 레포에서 찾은 것), `Round37*Tests`(상류에서 옮긴 것).
  고치기 전 코드에서 빨강을 확인했다. "Control"이라 적은 것은 원래 맞던 동작이고, `ADeadKey_IsTyping`·`OnlyTheLeftButton_Acts`·`WhatTheLinkDialogMeans`·
  `ThePrintDialog_OpensOnTheDocumentsPaper`는 새 멤버를 부르는 것이라 옛 코드에서 돌릴 수 없었다.
- **바꾼 기존 테스트 하나**: `AnObjectTheEditLeavesInPlace_StaysSelected` — 표를 통째로 선택하고 행을 넣으면 선택이 풀린다(상류와 같게. 이어서 누른 Delete가 표를 지웠다).
- **자기 변경분 검토가 회귀 25건을 잡았다**(게시된 적 없음). 새 눈으로 diff만 읽혔고, 하나씩 빨강으로 재현한 뒤 고쳤다. 다시 볼 만한 것:
  - 걸어 둔 글자 서식(`_pendingCaretStyles`)은 조합 중 **키마다 다시 적용**된다. "한 단계 크게" 같은 상대 동작을 걸면 한 글자에 세 단계가 커진다 — 값으로 걸 것(`StepFontSize`).
  - 셀이 보이는 블록만 그리면서 화면 밖 중첩 표의 자리가 기록되지 않는다. 자리가 필요하면 `_tableOrigins`가 아니라 `TableOrigin`에 묻는다.
  - 파일이 말하는 높이는 1e300일 수 있다. "한 쪽씩 나아가는" 반복문은 끝나지 않는다(`MovePage`).
  - RTF `\intbl`은 그룹이 닫히면 끝난다(`State.InTable`). 지운 문단 표시(`{\deleted\par}`)는 표 앞에서는 문단 끝이고, 그 문단의 목록 표식은 다음 `\pard`에서 버린다.
  - HTML의 숨긴 요소는 떼지 않고 비워서 이름을 `template`으로 바꾼다(`DropHidden`). 떼면 형제 수의 제곱이 걸리고, 숨긴 것뿐인 문서가 "평문"으로 읽혔다.
- **속도**: 실행 취소는 새 문단 객체를 만들므로 잰 값이 모두 버려졌다. 이제 내용 서명과 폭으로 넘겨받는다(`_carriedHeights`·`_carriedLines`·`_carriedStats`, 다음 전체 비움에서 끝).
  표는 그리는 띠에 걸친 셀·블록만 그린다(`_drawTop`/`_drawBottom`, `OutsideDrawn`, 띠 밖으로 나가는 몫은 `DrawnPast`).
- **고치지 않기로 한 것**: 닫히지 않은 태그가 겹겹인 HTML은 HtmlAgilityPack 자체가 제곱이다(`LoadHtml`만 4,000쌍 0.8초, 8,000쌍 4.8초).
- **정한 것(사용자, 2026-12-25)** — 테스트 `Release15DecisionTests`, 고친 곳을 하나씩 망가뜨려 빨강을 확인했다:
  - 한글도 영문처럼 이어 친 만큼 한 단계로 취소한다(상류와 같게). 조합과 타자가 같은 묶음 키(`"type"`)를 쓴다.
  - Shift+Delete·Ctrl+Insert·Shift+Insert·표 안의 Ctrl+Tab.
  - 그림·표를 선택한 채 쓴 서식은 다른 곳의 글을 바꾸지 않는다(`HeldObjectHost`). 첫 글자 앞에서 끝난 문단은 문단 명령의 대상이 아니다(`TextRange.OnlyEndsBefore`).
    상류는 표 테두리를 누르면 표 앞의 캐럿(`_caretBlock`)이 되는데, 그것도 선택한 표로 친다.
  - RTF `\~`는 U+00A0로 읽고(상류와 같게), 찾기는 보통 공백과 같게 본다(`Searched`). HTML의 `&nbsp;`는 전처럼 보통 공백이다.
  - RTF에 문단 여백·인용·제목 수준·행 높이·표 들여쓰기를 쓰고 읽는다. 문단의 `MarginBottom` 기본값이 0이라 `\sa`가 없는 파일은 규격대로 0이다.
    셀의 인용 막대는 셀 안쪽 여백에 들어가야 Word가 그린다(`\brsp40`).
  - **상류도 같게 맞췄다**(2026-12-25, 여기서 정한 쪽을 기준으로. 상류 브랜치 `claude/1.5.0-same-decisions`, 같은 이름의 테스트). 옮기다 여기의 결함을 찾아 고쳤다: 각주의 마지막
    문단이 본문의 서식을 가져가던 것(`_st.Para`), 끝에 `\par`가 없는 RTF의 마지막 문단이 서식을 잃던 것(`closedRoot`), 그림을 선택한 채 고른 줄 간격·색이 적용되지 않고 툴바에 남던 것,
    `FocusDocumentEnd()`가 선택한 그림을 놓지 않던 것. 임의 문서 1,500개를 두 레포로 쓰고 서로 읽혀 보니 내용과 서식이 같다. 이 감사의 나머지 결함도 대조했다 — 다음 항목.
  - **나머지 결함의 대조**(2026-12-25, 상류의 같은 브랜치, 테스트 이름도 같다). 옮긴 코드를 다시 읽히니 **여기 RTF 표 읽기에 이번 감사가 만든 결함**이 있어 양쪽을 함께 고쳤다: 셀이 다른 셀 위에
    놓이던 것(이제 앞 셀이 끝난 곳에서 시작한다), 덮인 셀의 글(`MergeCells`가 넘겨받는다), 끝나지 않은 셀과 중첩 표의 글(`CloseNested`). 임의의 RTF 표 낱말 12만 가지를 두 레포로 읽혀 결과가 같고 잃은 글이 없다.
- **RTF가 원본을 지키는지 보는 퍼즈**(`RandomDocuments_KeepWhatRtfCarries`)를 더했다. 왕복이 안정적인지만 보던 퍼즈는 매번 똑같이 잃는 것을 못 본다. 첫 실행이 셀의
  예전 결함 셋을 찾았다: 글 줄에 든 표 뒤의 글이 다음 문단과 붙던 것, 나란한 두 표가 하나가 되던 것, 그 줄의 서식이 다음 문단으로 넘어가던 것. 상류의 라이터도 같은
  구조여서 함께 고쳤다.
- **RTF의 문단 서식은 그룹을 따른다**(`OpenGroup`·`CloseGroupFormat`): 그 안에서 문단이 끝났으면 닫힐 때 되돌린다. Word에 물어 확인했다. 문단이 끝나지 않은 그룹의 서식은
  Word는 버리지만 여기서는 전처럼 그 문단에 준다(줄 간격만 버린다 — 한글의 값이므로). Word의 목록은 항목마다 `\sa160`을 쓰고 `\contextualspace`로 지운다 — `\sa`만 읽으면 붙여 넣은 목록이 벌어진다(`CloseUp`).
- **결정 뒤의 diff도 새 눈으로 읽혔다**: 여섯 건이 나와 모두 빨강으로 재현하고 고쳤다(선택한 그림이 든 행의 높이, Ctrl+K, 툴바에 남는 고른 값, 셀의 빈 마지막 줄, 위의 둘).
- **Word 확인**: 창 없이 자동화로 열어 값·PDF 모양·다시 저장한 파일을 보았고, Word가 만든 파일(제목·본문·목록·표)도 읽혔다(2026-12-25).
- **한글 확인**(한글 2024, 같은 날): 한글이 복사한 RTF는 두 레포가 똑같이 바르게 읽고, 이쪽 RTF를 한글에 붙이면 글·목록·병합·열 너비·그림이 남는다. 중첩 표는 한글이 풀어 버린다(Word의 RTF도 그렇다).
- **RTF 줄 간격은 Word와 한글이 다른 단위로 읽는다**(두 레포에서 함께 고침, 테스트 `HangulLineSpacingTests`). `\slN\slmult1`이 Word에는 글꼴 줄 높이의 배수(여기의 % = N/200), 한글에는 글자 크기의 %(N/240)다.
  읽기: 한글의 RTF는 `\kis94`로 시작한다 → N/240, 정수 %로. 쓰기: 문단에는 Word의 값, **마지막 런의 그룹 안에** 한글의 값을 적는다. Word는 그룹이 닫히면 버리고 한글은 남긴다. 한글 2024·Word 16에서 재서 얻은 조건:
  ① 그 앞에 **그룹 밖의 글**이 있어야 한다(그래서 첫 런은 `{}` 없이 나가고, 런이 하나면 마지막 글자 앞에서 나눈다. 목록은 표식이 그 글이다) ② 그 글과 그룹 사이에 `\line`이 없어야 한다 ③ 표 뒤에는 `\pard\plain`,
  표 앞에는 `\pard`가 있어야 한다(상류에 없어서 함께 고쳤다) ④ 글 없는 그룹의 `\sl`도 `\cell` 앞에서는 문단의 것이 된다. 1.4.1 이하는 마지막 `\sl`을 쓰므로 `{\*\arpsl\slN\slmult1}`(미지정은 `{\*\arsl}`)로
  Word의 값을 한 번 더 적는다 — 배포된 1.4.1로 읽혀 확인했다. 남은 한계: 빈 문단과 한 글자·링크 하나뿐인 문단은 한글에서 133%.
- Word의 `.htm`: 목록(`mso-list`)은 글자로, 상대 경로의 그림과 스타일 시트의 글꼴은 읽지 않는다(알려진 한계).
- **개선 후보**: 창을 닫을 때 `Clipboard.Flush`, 키보드로 여는 메뉴의 자리, 그림 복사에 대체 글과 여백, 목록 단추 툴팁의 단축키, `hsl()` 색. (속도·메모리 후보 넷은 위의 절에서 했다.)
- **실기 확인(2026-12-25, 두 데모를 화면 제어로 직접)**: 인쇄 창의 용지·방향과 미리 보기, PDF로 인쇄(가로 A4 2쪽), 한 프로세스의 두 창에서 인쇄 창을 함께 열기(하나를 취소해도 다른 하나가 제 문서를 인쇄한다),
  끌기 중 Esc, 빈 줄에서 "크게"를 누르고 한글 치기, 한글 실행 취소, 큰 그림을 지나는 PageDown/PageUp, 그림을 지운 자리의 캐럿, 우클릭과 선택, Word·한글이 만든 RTF·HTML. 여기서 넷을 찾아 고쳤다:
  ① `<col>` 없는 HTML 표의 열 너비(`StatedWidth`) ② 붙여 넣은 넓은 웹 표(`FitWebTables`; 셀 안의 표는 `FitNested`) ③ 글보다 넓은 표의 오른쪽 테두리(쪽의 클립을 종이 끝까지) ④ 짧은 글 아래의 빈 곳 —
  캔버스는 문서만큼만 크므로 그 밑에 `_surface`를 깔고 포인터 이벤트와 바탕색을 거기에 둔다. ①~③은 상류도 같았고 함께 고쳤다. ④는 여기만의 것이다.
- **테스트가 클립보드를 되돌리지 않던 것**: `ClipboardGuard`가 새 스레드의 첫 WinRT 읽기에서 빈 클립보드를 보고 아무것도 저장하지 못했다. Win32로 메모리에 있는 모든 형식을 저장하고 되돌리며, UI 테스트 묶음 전체를 한 번 감싼다.
- **게시 전에 남은 확인**: AOT 동등성 스윕, NuGet 소비자 스모크. 이 기계에서 볼 수 없는 것: Windows 10의 툴바 아이콘, AltGr·사(死)키 자판.

### 1.5.0의 동작 변경 (2026-12-25, 브랜치 `claude/1.5.0-decisions`, 상류 1.5.0과 같은 결정)
- **표 메뉴의 행/열 삭제**는 선택한 셀들의 행·열 전부(`TableDeleteRows`/`TableDeleteColumns`, 모두 고르면 표를 지움). 공개 명령은 하나씩 그대로.
- **열 추가**가 본문·셀 폭을 넘으면 열들을 비례로 줄인다(`FitColumns`). 이미 넘던 표는 그 폭을 지킨다.
- **RTF 각주·미주**는 제 파서로 읽어(`ReadNote`) 문서 끝에 모으고 `[n]`으로 표시한다.
- **툴바에서 바꾼 용지·방향·여백**만 "수정됨"으로 친다(`EditDocumentPageSetup`). 빈 문서로 시작하는 것은 이미 되어 있었다.
- 데모에서 화면으로 확인(12-25): 여러 행·열 삭제와 되돌리기, 꽉 찬 표에 열 추가, 각주 RTF 붙여넣기, 용지 바꾸기, 모두 선택 위에 치고 되돌리기.
- 테스트 `Release15BehaviourTests` 22건 — 변경 없이 20건 빨강. 네트워크 공유 주소의 우회 표기 4가지도 여기서 지킨다.

### 상류 12-23 감사와의 대조 — 여기에도 있던 10건 (2026-12-23, 브랜치 `claude/audit-ten-fixes`)
- 목록은 CHANGELOG `[Unreleased]`. 테스트 `Audit20261223FixesTests` 31건 — 수정 전 26건 빨강, 나머지 5건은 원래 맞던 동작을 지키는 것. 줄 간격 칸은
  테스트 프로세스에 툴바를 띄울 수 없어 데모 안에서 확인했다.
- **셀 안의 ↑/↓는 이제 줄과 블록 목록으로 움직인다**(`VerticalInCell` (a)). 점으로 찍어 보던 방식은 그림·구분선에 닿으면 셀의 마지막 문단으로 떨어졌다.
- **바꾸기의 서식**: 12-22에 "남긴 결정"이던 것. 찾은 글자의 첫 글자가 든 `Run`에 새 글자를 먼저 넣고 나서 옛 글자를 지운다(`ReplaceLocalText`).
- ~~**미확인**: Word가 `\highlight`를 16색 중 가까운 색으로 바꾸는 것~~ → 2026-12-25에 재고 고침(위의 "글자 배경색" 절).

### 셀의 마지막 문단이 RTF에서 서식을 잃던 것 (2026-12-22, 브랜치 `claude/rtf-cell-last-paragraph`)
- 상류로 옮기다 찾았다(상류 #133에서 먼저 고침). 중첩 표를 쓴 셀은 `\cell` 앞에 `\pard\intbl\itapN`을 한 번 더 썼는데, 표 뒤에서 `ReopenCell`이
  이미 같은 일을 하므로 하는 일은 마지막 문단의 서식을 지우는 것뿐이었다. 뺐다. 테스트 `LastParagraphOfACell_KeepsItsFormat_AfterATable_TwoCycles`(4건, 수정 전 모두 빨강).
- 같은 브랜치: **같은 말로 바꾸기**(사용자 결정 — 경고 없이, 이미 같은 곳은 세기만 하고 그대로). 비교는 찾은 곳마다(`AlreadyReads`) — 대소문자 구분 없이
  `foo`→`foo`면 `Foo`만 바뀐다. 전에는 빈 Undo 단계뿐 아니라 굵게 같은 서식도 잃었다. 상류도 같은 코드로 고쳤다.

### 전수 검토 — 남은 결함 (2026-12-22, 브랜치 `claude/command-matrix`)
- 상위 8건 뒤에 남긴 재현 결함(편집·표·그림·HTML/RTF 가져오기·툴바·UIA)을 모두 고쳤다. 목록은 CHANGELOG `[Unreleased]`. 테스트
  `ReviewLeftovers20261222Tests` — 상위 8건 이전 코드에서 75건 빨강, 나머지는 대조용이거나 새 코드끼리의 상호작용을 지키는 것(해당 부분을 망가뜨려 빨강 확인).
- **RTF 문단 서식은 이어진다**: `TakeParagraph`가 다음 문단에 서식을 넘기고 `\pard`가 끝낸다. 그래서 라이터는 셀 안 그림·구분선 앞에서도 `\pard\intbl`을 쓴다(`NextLine`).
- **HTML 끝의 `<br>`**: 리더(`DropClosingBreak`)와 라이터(`EmitClosingBreak`)가 짝이다. 하나만 바꾸면 왕복마다 줄이 줄거나 는다. **상류는 아직 한 줄로
  센다** → 상류 #133에서 같게 했다.
- **결함이 아니라고 본 것**: RTF `\~`(줄바꿈 없는 공백)가 보통 공백이 되는 것. → 12-25에 U+00A0로 바꿈(위 절).
- **남긴 결정**: 모두 바꾸기가 바뀐 글자의 서식을 잃는 것(상류도 같은 동작). → 12-23에 고침(위 절).
- **실기 확인(2026-12-22, 화면 제어로 직접)**: 링크 위 손 모양 커서, 줄 간격 칸(90% 유지·섞인 선택·112.5%), 글꼴·크기 다시 고르기, 링크 위 밑줄 단추,
  실제 Word에서 복사한 목록(`\listtext`와 옛 `\pntext`) 정상. 옛 방식 목록이 한 단계 더 들여 써지는 것을 여기서 찾아 고쳤다.
- **한글 목록 붙여넣기도 고쳤다**: 한글은 `\lsN\ilvlN`과 머리의 `\listtable`·`\listoverridetable`만 쓰고 표식 글자를 싣지 않아, 목록이 보통 문단으로 들어왔다.
  이제 표식 글자가 없을 때 그 표를 읽는다(`ApplyListTable`). 한글 2022에서 복사한 글머리표·번호·하위 번호로 실기 확인. 가나다·원문자 번호는 모델에 그 모양이 없어 "1."로 들어온다.
- **실기에서 찾은 남은 것 → 고침(#112)**: 줄 간격이 100% 미만인 문단이 문서·쪽·셀의 첫 줄이면 글자 위쪽이 잘렸다. 기준선이 줄 상자의
  80%라 상자가 글자보다 작아지면 글자가 위로 나갔다. 기준선의 하한을 100%일 때 자리로 두었다(줄 사이 거리는 그대로, 넘치는 몫은 아래로).
  글자가 상자 아래로 넘치므로 화면 일부만 다시 그릴 때 윗문단부터 그린다(`TextBottom`). 테스트 `TightLineSpacingRenderTests` 8건.
- **쪽 가장자리의 글자 잘림도 고침(브랜치 `claude/page-edge-text`)**: 줄 간격이 120%보다 좁으면 글자가 줄 상자를 넘는데 쪽의 잘림 영역이 상자에서 끝나, 쪽 마지막 줄의
  아래와 첫 줄의 위가 잘리고 잘린 몫이 이웃 쪽에 나타났다(쪽 보기·인쇄). 가장자리에 닿는 문단의 글은 종이까지 허용하는 잘림 영역으로 나중에 그리고(`FlushPageEdgeText`),
  다른 쪽의 줄은 투명하게 한다(`DrawLinesOnPage` — Win2D는 레이아웃을 통째로만 그린다. 공유 캐시가 아닌 제 레이아웃에 한다). 테스트 `ControlPageEdgeTextTests` 12건.
  상류의 같은 결함(기준선이 달라 133% 미만에서)은 상류 PR #135로 고쳤다. 두 레포 모두 표 셀 안의 글은 예전대로다.
- **실기 확인(2026-12-22, 두 데모를 화면 제어로 직접)**: 30pt 글로 쪽 첫 줄·마지막 줄, 쪽을 넘는 80% 문단(이모지 포함), 쪽을 넘는 선택, 같은 말로 모두 바꾸기 정상.
  상류는 오래 미뤄 둔 항목(인라인·셀 안 표 테두리 선택과 Delete·Undo, 셀 블록 Ctrl+X, 여러 문단 Tab, 글 끌어 옮기기·Ctrl 복사, 쪽 보기의 행 크기·그림·빈자리·표 그리기)까지 정상.
- **AOT 동등성 스윕(2026-12-22, 이 브랜치 `claude/page-edge-text`)**: JIT와 AOT 게시본에서 되읽은 문서(699자)와 쪽 여백 탐침이 같고 fault는 양쪽 다 0건. 스윕은 연속 보기만 지나므로
  쪽 가장자리 그리기는 AOT에서 따로 보지 않았다. 게시 전에 코드가 더 바뀌면 다시 돌릴 것.
- **실기에서 찾은 것 → 고침(#114, 상류 PR #136)**: ① HTML의 `<br>`(과 `<li>` 안 블록 사이 줄바꿈)이 둘레의 글자 서식을 받지
  않아, 줄바꿈 뒤 줄 머리의 커서가 기본 크기로 보이고 글이 세 런으로 갈렸다(두 레포). 빈 줄 `<p style=…><br></p>`도 이제 제 크기다. ② 문서를 열면 앞 문서를 보던 스크롤
  자리에 남던 것 — 맨 위로(두 레포, Undo/Redo는 그대로). ③ 상류만: 문서를 연 뒤 `StatusChanged`가 오지 않아 툴바가 앞 문서의 값에 머물던 것.
  두 데모에서 정상 확인(2026-12-23).
- **Enter가 글자 서식을 이어받는다(브랜치 `claude/enter-keeps-format`, 상류 `fix/enter-keeps-format`)**: 위를 실기로 보다 찾았다. 분할 뒤 비게 된 쪽의 빈 런을 서식 없이 만들고 있었다 —
  나누기 전에 커서 서식(`CaretFormatRun`, 대기 중인 서식 포함)을 떠 둔다. 제목 다음은 본문, 링크(와 HTML 가져오기가 런에 적는 파랑)는 끊는다. 테스트 `EnterKeepsFormatTests` 6건.
  상류는 빈 문단이 빈 런의 크기를 무시하고 기본 높이로 그려져 그것도 고쳤다(PR #136, 포트의 `EmptyLinePt`와 같은 규칙). 두 데모에서 정상 확인(2026-12-23).
- **그대로 둔 것**: 연속 보기에서 줄 간격 100% 이하인 첫 줄이 캔버스 위쪽 끝에 2px 걸린다(30pt 기준, 전부터 그랬다).

### 전수 검토 — 상위 8건 (2026-12-22, 브랜치 `claude/command-matrix`)
- 추적 파일 전체를 읽고 의심 결함을 재현한 뒤, 글을 잃거나 예외가 나거나 일상적으로 밟는 8건을 고쳤다. 테스트
  `ReviewFixes20261222Tests` 28건 — 고치기 전 코드에서 23건 빨강, 나머지 5건은 대조용(원래 초록).
  1. **끌기로 글이 사라짐(미릴리스 회귀, #100)**: 문단 병합이 빈 런을 버리게 되면서(상류 #115/#117) 끌어 옮기기의 위치 표식
     런까지 버렸다. 상류는 표식을 쓰지 않아 해당 없음. 표식(`TextRange.PositionMarkerUri`)은 병합이 남기고, 그래도 없으면 글을 원래 자리에 돌려놓는다.
  2. **셀 안 여러 문단 삭제**: `TextRange.Delete`가 "최상위 블록인가"로 판정 → 같은 블록 목록인가(`SharedContainer`). 상류 `ContainerOf`와 같은 규칙.
  3. **HTML 빈 줄**: `Inlines.Count == 0` → 아무것도 쓰지 않는 문단(`IsBlank`). **상류도 같은 코드 — 옮길 것**. 그때까지 빈 줄의 출력 바이트가 상류와 다르다.
  4. **용지 변경 뒤 여백**: `OnPaperChanged`. **상류도 여백을 바꿀 때만 검사 — 옮길 것**.
  5. **스크롤 두 번 뺌**: `TransformToVisual(null)`이 이미 스크롤을 포함한다(`DocPointToScreen`·`ScreenPointToView`).
  6. **개체 선택이 둘**: 필드 셋 중 하나만 지우던 다섯 곳을 `ClearObjectSelection()`으로.
  7. **늦은 비동기 로드가 `Document` 대입을 덮음**: 대입도 `_documentLoadGeneration`을 올린다(상류와 같음).
  8. **가져오기 셀 합계 한도**: `ImportCellBudget`(채운 셀만 센다). **상류도 표마다만 — 옮길 것**.
- **실기 확인(2026-12-22, 사용자)**: 1~6번과 HTML 빈 줄 왕복 모두 정상 — IME 후보 창이 스크롤한 문서에서도 캐럿 옆에 뜬다. 7·8번은 자동 테스트로만.
- ⚠ 툴바의 여백은 30mm까지라 4번은 툴바만으로 재현되지 않는다. 좌우 80mm를 담은 문서를 열고 용지를 바꿔 확인했다.
- 나머지 재현된 결함은 바로 위 절에서 고쳤다.

### 명령 × 선택 상태 행렬 + 상류 #129·#130 대조 (2026-12-20, 브랜치 `claude/command-matrix`)
- **행렬**(`CommandMatrixTests`, 13건, 약 50초): 상류 12-18 감사의 행렬을 옮김 — 선택 상태 31개 × 키 약 50·공개 API 약 80·상태별
  우클릭 메뉴 전 항목. 판정: 바뀌면 Undo 한 단계 + Undo/Redo 재현, 안 바뀌면 단계·수정 표시 없음, 읽기 전용 무변경, `AllowTables`·
  `AllowImages` 끔에 유입 없음, 문서·캐럿 없음·화면 밖·이벤트 처리기 재진입에서 예외·구조 깨짐 없음. 상류에 없던 "수정 표시" 판정을
  더했다(`NotifyDocumentChanged`는 호스트가 바꿨다는 알림이라 예외).
- **결과**: 이 레포만의 결함 0 — #104·#105가 이미 덮었다. 반증: `WouldChange`(서식)·`InsertDivider` 읽기 전용·`InsertTable`
  `AllowTables` 가드를 빼면 행렬 셋이 각각 118·7·7건 빨강.
- **상류와 다른 점**: 키는 `HandleKeyDown`/`HandleCharacter`(키·문자 처리기에서 이벤트 인자만 뗀 internal 메서드)로 — 그 앞의 프레임워크
  단계는 밖. 블록 캐럿 상태 2개는 이 컨트롤에 블록 캐럿이 없어 뺌. 대화상자·보조 플라이아웃을 여는 메뉴 항목(링크 편집·열기, 대체 텍스트,
  표 격자, 셀 배경)과 Ctrl+K는 건너뜀. OS 클립보드 명령(약 400케이스)은 기본에서 빼고 `RICHEDITOR_MATRIX_CLIPBOARD=1`일 때만 —
  첫 전체 실행 몇 번 중 두 번 붙여넣기 케이스가 UI 스레드 한도를 넘겨 멈췄고(같은 케이스가 두 번 나온 적 없음, 다른 세션이 같은 기계에서
  클립보드를 쓰는 중), 막힌 스레드가 다음 클래스까지 실패시켰다. 켜서 돌린 실행은 통과(12-20). 켜면 클립보드를 1초 넘게 못 잡은 케이스는
  건너뜀으로 세고, 2%(최소 5)를 넘으면 실패.
- ⚠ 함정: 케이스 묶음을 UI 스레드 본문 하나로 돌리면 60초 한도를 넘긴 본문이 **계속 돌아** 다음 테스트와 같은 편집기를 동시에
  건드린다 — 첫 실행의 "Clear 뒤 캐럿이 옛 문서에" 13건이 그것이었다(케이스마다 본문을 나누자 사라짐). 지금은 케이스마다 본문 하나,
  시간 초과는 그 케이스 이름으로 HANG 보고 후 중단.
- ⚠ 함정 2: 케이스를 쉼 없이 이어 돌리면 UI 스레드가 그리기를 따라잡지 못해 케이스마다 약 9ms의 일이 남고, 상태 하나 끝에 1초가
  밀려 **다음 클래스**의 `UiThread.Host`가 60초 안에 Loaded를 못 받았다(전체 실행 둘에 한 번꼴, 매번 다른 클래스). 진단: 새 자식이
  측정조차 안 됨(0×0), 렌더 틱 0, 창은 앞·보임·복원 상태, 자원 정상, 상태 끝에 넣은 Low 우선순위 항목의 대기 = 새 요소 Loaded 대기.
  TSF가 편집마다 되묻는 것(상태당 약 1000회)도 보였지만 그걸 끊어도 밀림이 같아 원인이 아니었다. 고침: `Settle`이 마지막에 Low
  우선순위 항목이 돌 때까지 기다린다 — 케이스가 남긴 일이 그 케이스 안에서 돌고, 행렬도 2분 20초 → 약 50초로 줄었다.
- **남긴 것**: `ReplaceAll(q, q)`(같은 글자로 모두 바꾸기)이 바뀐 것 없이 Undo 단계·수정 표시를 남긴다. 상류도 같은 코드이고 Word도
  바꾼 수를 센다 — 상류와 함께 정할 일이라 행렬에서 뺐다. → 2026-12-22 고침(위 절), 행렬에도 넣음.
- **상류 #130**: 크기 조절의 첫 이동이 Undo 단계를 쌓고도 놓을 때까지 알리지 않아 툴바 Undo가 끄는 내내 회색(상류는 다음 캐럿 이동까지).
  `StatusChanged`만 올림 — `RaiseStatusChanged`는 `TextChanged`를 첫 이동의 폭으로 미리 내보내 놓을 때 낼 것을 비운다
  (`ADrag_IsOneEdit_ReportedOnce_AndOneUndoStep`가 그 1회를 고정). 테스트 3건(열·행·그림), 빼면 3건 빨강.
- **상류 #129**: 연속 캔버스가 내용 높이라 경로 없음 — `ShortDocumentScrollTests`, 캔버스를 뷰포트 높이로 늘리면 빨강.

### 창 비활성 시 끌기 종료 (2026-12-19, **#109 병합**) — 실기에서 발견
- 버튼을 누른 채 다른 창이 포그라운드를 가져가도 WinUI는 캡처를 놓지 않아 열·행 리사이즈가 이어지고, 표 그리기는 놓는 순간 표를 넣었다.
  `PointerStep.AppInactive`(끌기 중일 때만 읽음)로 이동·놓기 첫 줄에서 `EndPointerDrags` — 상류의 창 비활성화와 같은 결과.
  `ControlPointerSequenceTests`에 회귀 추가.

### 클립보드 RTF 끝의 NUL (2026-12-19, **#108 병합**) — 상류와 같은 수정
- .NET이 넣는 RTF의 닫는 괄호 뒤 NUL을 파서가 글자로 읽어 U+0000만 든 문단이 생겼다. 최상위 그룹이 닫히면 읽기를 멈춘다.
  `RtfTrailingNulTests`(수정 없이 빨강 확인).

### 표 리사이즈 중 키 (2026-12-18, 미릴리스, **#103 병합**) — 상류에서 먼저 재현, 같은 수정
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

### 상류 2026-12-18 감사 백포트 (2026-12-18, 미릴리스 — 공개 API 변경 없음, **#104 병합**)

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
- **남긴 것 2차**(같은 날, **#105 병합**, 상류와 같이): ① 지울 것이 없는 선택 위의 Delete/Backspace·
  `DeleteSelection()`·Ctrl+Backspace/Delete가 빈 Undo 단계를 남기던 것(`SelectionDeleteIsNoOp`·`TextRange.DeletesNothing`),
  ② 로더(JSON·`.flow`·HTML·RTF)와 TSV 붙여넣기의 줄바꿈 제어 문자(`RunNormalizer.Compact`가 런마다 정규화). `AuditLeftoversTests` 22건,
  수정 전 20건 빨강.
- **남긴 것 3차**(같은 날, **#106 병합**, 상류와 같이): 서로게이트 쌍을 가르는 찾기·바꾸기 매칭(`IndexOfWhole`),
  자동화 피어 `SetValue`의 줄바꿈 문자. `AuditLeftovers2Tests` 14건, 수정 전 12건 빨강.
- 상류가 남긴 것은 여기서도 그대로다: 그래핌 클러스터 안에서 멈추는 ←/→·Backspace.

### 포인터 제스처를 한 값으로 (2026-12-17, 미릴리스 — 공개 API·동작 변경 없음, **#103 병합**) — 상류와 같은 타입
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

### 끌어 선택이 문서 교체를 넘어 남음 (2026-12-17, 미릴리스, **#103 병합**)
- 상류 상호작용 상태 정리(포인터 제스처 한 값으로)를 대조하다 찾았다. 포트의 `ResetInteractionState`는 끌어 선택(`_isSelecting`)과
  자동 스크롤을 끝내지 않아, 끄는 중 문서가 바뀌면 다음 이동이 새 문서를 선택하고 타이머가 계속 굴렸다. 상류는 문서 교체 때 끝낸다.
- 수정: 문서 교체 때 `_isSelecting = false` + `StopAutoScroll()`(읽기 전용 전환은 그대로 — `CancelAllInteractiveModes`에 넣지 않음).
  회귀 1건, 두 줄을 하나씩 빼면 각각 빨강. 로컬은 화면 잠김으로 전체 스위트가 멈춰(클립보드·UI 대기 시간 초과, 변경 없는 기준도 같음)
  관련 클래스 8개 95건으로 확인.

### HTML 소프트 줄바꿈 뒤 공백 왕복 (2026-12-17, 미릴리스, **#102 병합**) — 상류 퍼즈 시드 14192·19657, 상류 #121과 같은 수정
- `PreserveDroppableSpaces`가 줄바꿈 앞 공백만 `&nbsp;`로 썼다. `"\n "`은 `<br/> `로 나가 사라졌고, 분리된 `" "` run은 1회차에
  살았다가 리더가 `"\n "`으로 합쳐 2회차에 사라졌다. 포트 퍼즈는 이 모양에 안 닿아 시드 20000에서도 초록이었다(상류 퍼즈가 잡음).
- 수정: 줄바꿈 바로 뒤 공백도 `&nbsp;`. 회귀 2건(한 run·분리 run), 수정 빼면 2건 빨강. 로컬 전체 스위트·시드 20000 퍼즈는 화면 잠김(OS 클립보드 접근 거부로
  WinUI 호스트 테스트가 멈춤, 변경 없는 main도 같음)으로 못 돌려 CI로 확인.

### HTML 목록 번호 모양 왕복 (2026-12-17, 미릴리스, **#101 병합**) — 퍼즈 시드 13779(시드 20000), 상류 공통
- 상류 #115~#119 백포트(#100) 검증 중 시드 20000 퍼즈에서 나왔고 `main` `aa01f98`에도 있었다. HTML `ListNesting.Sync`가 같은 수준·같은
  종류면 열린 `<ol>`을 재사용해 뒤 항목의 번호 모양(`Default` 뒤에 `LowerAlpha`)이 앞 항목 것으로 돌아왔다. 사이 빈 문단이 1회차를
  가리고 2회차에 드러나는 꼴이라 1회 왕복으로는 안 보였다.
- 수정: 열린 목록마다 쓴 `list-style-type`을 기억하고 다르면 닫고 연다(마커가 아니라 CSS 값 비교 — `Disc`/`Default`처럼 같게 쓰는 건 한 목록).
  회귀 2건(본문·셀), 수정 빼면 2건 빨강. 전체 1221 통과, 퍼즈 시드 20000 통과. 상류 `HtmlDocumentFormatter.Writer.cs`에도 같은 코드 — 같은 수정 centwon/AvaloniaRichEditor#120.

### 상류 #115~#119 대조 (2026-12-17, 미릴리스, **#100 병합**)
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
- **링크는 편집 중에도 일반 클릭으로 연다**(상류와 같음, 사용자 결정 2026-11-01). Alt+클릭은 글자 안에 캐럿, Shift+클릭은 선택 확장.
- **붙여넣은/읽은 HTML의 스크립트 링크는 읽을 때 버리고, 네트워크 공유 `file://` 그림은 설정과 무관하게 읽지 않는다**(상류와 같음).
- 렌더 백엔드 **Win2D** · 패키징 **Unpackaged**(MSIX 아님) · **Native AOT** 게시 가능 · 컨트롤은 **XAML 없는 코드 전용**.

## 보류 / 백로그

### 다음 마이너 후보 (공개 API 추가 — 1.4·1.4.1에 안 들어감)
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

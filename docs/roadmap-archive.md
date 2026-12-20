# Roadmap archive — WinUIRichEditor

The dated work log from the port's development: the phase-by-phase build-out (model → rendering →
input → IME → clipboard/formatting), the memory-optimization pass, review rounds 1–7, the parity-gap
analysis and two-way convergence with AvaloniaRichEditor, the 0.9.0 and 1.0.0 release preparations,
and every audit and backport round from 1.0 through 1.4.1 (the last three sections, oldest first, newest
entry first within each).

Kept because the *reasoning* is the valuable part — most entries record why a fix looks the way it
does, and several record judgements that were later found to be wrong. Current status and open work
live in [`../Project_Roadmap.md`](../Project_Roadmap.md).

---

## 🎯 최종 목표: AvaloniaRichEditor **0.8.0 기능 동등성(parity)** — 달성
원본 README의 전체 기능 셋을 따라잡는 것이 목표였고, 현재 달성했다. 아래 Phase 이력은 포팅 과정 기록이다.

> **현재 상태 (2026-06-25):** AvaloniaRichEditor **0.8.0 기능 동등성 달성**.
> - 솔루션 빌드 **0 warn / 0 err**, 단위 테스트 **26/26** 통과.
> - **Native AOT 게시**(self-contained `win-x64.pubxml`)가 빌드·실행·Win2D 렌더·편집·IME까지 동작.
> - 데모 4페이지 셸(컨트롤 / 읽기전용 / 컨트롤+툴바 / View)로 실동작 검증.
>
> 아래 "0.8.0 격차" 체크리스트는 모두 완료 상태다. 시간순 상세 변경 이력은 [CHANGELOG.md](CHANGELOG.md),
> 포팅 사전·핵심 규칙은 [CLAUDE.md](CLAUDE.md) 참조.
>
> **🔧 전수 감사 배치 (2026-07-08):** 전체 소스(~14k줄) 정독 감사 후 30개 항목을 일괄 처리했다 — 빌드 0/0, 테스트 **43/43**(신규 9).
> 버그 15건(IME pending 서식, 셀 내 블록 삽입 no-op, 붙여넣기 undo 구멍, RTF 특수문자 소실, 이미지 측정/렌더 불일치,
> 중첩 표 캐시, TextPointer/Undo 인덱스 재귀, ImageCache 재설계 등), 성능 4건(캐럿/히트테스트 O(visible)화, 페이지 모드
> 가상화, 마커 캐시, HTML 파서 O(n)화), 기능 11건(RTF 병합셀·정렬·형광, WEBP VP8/VP8L, 드래그 자동 스크롤, 내장 찾기 바
> Ctrl+F/H/F3, Ctrl+클릭 링크·Ctrl+K, 리스트 Tab 레벨, 다크 테마 DP, IsModified, 원격 이미지 옵트아웃, 셀 세로 정렬,
> 블록 캐럿, PrintManager 헬퍼, TextPattern). 상세는 CHANGELOG "2026-07-08" 항목.
> **실기 미검증(사람 확인 필요):** IME pending 서식(한글), 드래그 자동 스크롤, 찾기 바, 블록 캐럿, 인쇄 대화상자, 셀 세로 정렬 히트테스트, 페이지 모드 스크롤 회귀.
>
> **⚠️ parity 이후 의도적 이탈 (2026-07-06):** 툴바/에디터 모델을 재정립하며 **`EditorMode` enum을 폐기**했다
> (능력 = `IsReadOnly` DP + `Allow*` 플래그, 뷰어 = `IsReadOnly=true` + 툴바 없음/최소의 조합). 툴바에 밀도 프리셋
> **`ToolbarLevel`**(Auto/Minimal/Normal/Maximum)과 페이지/줌·파일 액션 내장, 컨텍스트 메뉴 HWP식 재구성(+슬림
> 기본 `ShowFormattingMenu`), 단축키 중앙 테이블(`RichEditorShortcuts`, Word 표준)을 추가했다. 상세는 CHANGELOG의
> "2026-07-06" 항목. 아래 EditorMode 관련 서술은 그 이전 기준이다.
>
> ~~**남은 외부 의존(차단 아님):** Win2D의 WinUI 1.8 의존 → PRI 충돌 → 스트립 워크어라운드~~ —
> **해소(2026-07-25).** Win2D 1.4.0은 여전히 `Microsoft.WindowsAppSDK.WinUI` **1.8.260204000 하한선**을
> 선언하지만(nuspec 확인), 라이브러리·데모가 WindowsAppSDK **2.3.x를 명시 참조**하므로 NuGet이 그 위로
> 해석해 1.8 PRI가 병합에 도달하지 않는다. **PRI 스트립 타깃은 삭제**했다 — 타깃을 끄고 AOT
> self-contained 게시를 돌려 성공하는 것으로 확인했다(추정이 아니라 실측).
> ⚠ 명시 참조를 빼면 Win2D의 하한선이 1.8을 다시 끌어와 충돌이 되살아난다. `WinUIRichEditor.csproj`의
> 해당 `PackageReference`는 load-bearing이다.

### 0.8.0 격차 (parity gap — 남은 것 / [x]=완료)
- **표**: [x] Tab 셀 이동, [x] 행/열 추가·삭제·셀 병합 UI(우클릭), [x] **draw-to-size 삽입**(툴바 그리드 피커), [x] **열 너비·행 높이 리사이즈**(경계 드래그), [x] **표 블록 선택**(좌/상단 경계 클릭→Delete), [x] **인라인 표 편집**(마우스 셀 클릭 `HitInlineTable`)·**블록↔인라인 토글**(우클릭). 표 parity 완료.
- **이미지**: [x] 클립보드 **이미지 붙여넣기**, [x] 블록 이미지 선택·**리사이즈 핸들**·삭제, [x] **인라인 이미지 삽입·선택·리사이즈·삭제**, [x] **우클릭 메뉴(크기 프리셋·교체·저장·삭제)**. 이미지 항목 사실상 완료.
- **클립보드**: [x] 외부 **RTF 붙여넣기**, [x] **Excel/TSV → 표** 붙여넣기, [x] 표 객체 우클릭 메뉴, [x] 이미지/링크 객체별 우클릭 메뉴(`RichEditor.ContextMenu.cs`/`RichEditor.Hyperlink.cs`), [x] **이미지 클립보드 복사**(우클릭 "복사"→`CopyImageToClipboardAsync`, `DataPackage.SetBitmap`), [x] **Ctrl+Shift+V 평문 붙여넣기**(`PasteAsync(plainOnly)`), [x] **이미지 파일 드래그앤드롭**(`OnEditorDrop`, 헤더 검증 후 삽입). 클립보드·객체 메뉴 parity 완료.
- **입력/키보드**: [x] 화살표·Shift 선택·더블/트리플 클릭·Shift+클릭, [x] **Home/End 시각 줄 경계**(`MoveToLineEdge`, `LineMetrics` 기반), [x] **Ctrl+←/→ 단어 이동**(`WordMove`, 한글 어절=1단어)·**Ctrl+Backspace/Delete 단어 삭제**(`WordDelete`), [x] **Ctrl+Home/End 문서 처음/끝**(`GoToDocEdge`), [x] **PageUp/PageDown**(`MovePage`). 입력 parity 완료. (미세 차이: 원본의 화살표 키 "블록 캐럿"(`_caretBlock`)은 미이식 — 이미지/표는 클릭 선택+화살표 통과로 대체.)
- **서식 UI**: [x] 글꼴/크기/색 선택기(툴바), [x] **시스템 폰트 열거**(`SystemFontInfo` P/Invoke로 OS UI 기본 폰트=맑은 고딕, `FontFamilyChoices` DP가 `CanvasFontSet.GetSystemFontSet()`로 설치 폰트 전체를 OS 언어 로컬라이즈 이름으로 열거→툴바 콤보·우클릭 폰트 서브메뉴, 각 항목 자기 서체 렌더), [x] **커스텀 줄 간격 렌더**+명령, [x] **하이퍼링크 편집 다이얼로그**(ContentDialog, 우클릭 열기/편집/제거/삽입), [x] **포맷 페인터**(`StartFormatPainter`, 드래그 선택 시 적용, 툴바 토글). 서식 UI 완료.
- **페이지 뷰**: [x] PageSize/Orientation/ShowPageBoundaries + 용지 치수, [x] 페이지 스택 렌더(translate+clip), [x] doc↔view 좌표 변환(연속 모드 항등), [x] **줄단위 페이지 나눔**(문단=줄·표=행 원자, `ComputePageBreaks`+`LineMetrics`), [x] **머리글/바닥글/쪽번호**(여백 밴드), [x] **엔진 레벨 crisp 줌**(`Zoom` DP [0.25~5.0] → Win2D 드로잉 세션 스케일 + 캔버스 크기 + `ViewToDoc`/`DocToView`에 fold. 어느 배율에서도 글리프 선명, 연속 모드 reflow, 줌 상태 히트테스트 정확 — 200% 실기 검증). 페이지 뷰 완료.
- **인쇄 & PDF**: [x] `RenderPrintPage`(`CanvasRenderTarget` 오프스크린 렌더, content-only `_printMode` 가드), [x] `SavePdf`(페이지 RGB 추출→이식된 `PdfWriter` 연결), `GetPrintPageCount`. 데모 "PDF 저장" 버튼.
- **호스트 컨트롤**: [x] 드롭인 `RichEditorView`(에디터+툴바+상태바), [x] `RichEditorToolbar`, [x] 기능 플래그(`Allow*`), [x] **페이지/줌**(줌 콤보 50~200%, 용지 콤보 Continuous/A4/A3/A5/B4/B5/Letter/Legal/Tabloid→`PageSize`+`ShowPageBoundaries`, 방향 콤보, 상태바 페이지 수). 호스트 컨트롤 완료. *(2026-07-06: `EditorMode`→`IsReadOnly`+`Allow*`, 페이지/줌·파일 액션이 `RichEditorView` 크롬 바에서 **툴바 내장**으로 이동, 툴바 밀도 `ToolbarLevel` 추가 — CHANGELOG 참조.)*
  - [x] **아이콘 추상화**(`RichEditorIcons.cs`+`ToolbarIcons.cs`): 원본 `RichEditorIcon` enum(45개, ordinal 동일) + `RichEditorIcons.Provider`(`Func<RichEditorIcon, UIElement?>?` 호스트 오버라이드) 이식. 내장 기본은 **FontIcon(Segoe Fluent Icons)** — WinUI엔 `Geometry.Parse`가 없어 원본의 벡터 Path 대신 FontIcon 채택(코드전용 동작 확인, `SymbolIcon`만 크래시였음 → [[winui3-fonticon-ok]]). 글리프 없는 슬롯(포맷페인터·번호목록·들여쓰기·표구조·구분선)은 텍스트 폴백, 컬러 이모지는 VS15로 모노크롬화. 해석 체인 `Provider > FontIcon > 텍스트`.
  - [x] **툴바 구성 원본 parity**(`RichEditorToolbar.cs`+`ToolbarWrapPanel.cs`): ① **`LeadingItems`/`TrailingItems`** 호스트 슬롯(원본 PublicAPI 갭) + **`ToolbarWrapPanel`**(WinUI엔 WrapPanel 부재→자체 `Panel`, 좁아지면 줄바꿈) ② **40색 팔레트 + hex 입력** 색상 피커(글자색=**"A" 글자 + 현재색 스와치 바**(FontIcon 미사용, 색 중복 회피), 캐럿 색 반영) ③ **리스트 콤보박스**[아이콘(토글)|마커 프리뷰|▾ 스타일 메뉴] + 공개 `SetListStyle(ListMarkerStyle)`(내부 `SetListType` 래핑) ④ **줄간격 박스**[↕|편집%|▾ 프리셋|▲▼ 스테퍼] ⑤ **이미지 버튼 1개**(블록 삽입)로 통합 + 삽입 후 **이미지·표 우클릭 block↔inline 토글**(`ToggleMenuFlyoutItem` 체크박스 "글자처럼 취급", 인라인일 때 체크 표시; 이미지=`ConvertImageBlockToInline`/`ConvertInlineImageToBlock`, 표=`ConvertTableBlockToInline`/`ConvertInlineTableToBlock` 모두 동일 체크박스 UX) ⑥ **인용 툴바 버튼 제거**(원본도 툴바 버튼 없음, 우클릭/`ToggleQuote()`로 제공) + 글자색 콤보 폭 확대. 글꼴/크기 콤보는 원본대로 아이콘 없음.
  - [x] **View 파일 액션**(`RichEditorView.FileActions.cs`): 원본 `RichEditorView`의 **Export/Import/Print**를 툴바 `TrailingItems`에 이식 — `ShowFileActions`, `WindowHandle`(unpackaged 파일 피커 HWND interop), `PrintRequested` 이벤트(호스트 처리 전까지 인쇄 버튼 숨김). Export=JSON/.flow/HTML/RTF(확장자별), Import=내용 스니핑(PK/RTF/HTML/JSON). 데모 ViewDemoPage가 `WindowHandle`+`PrintRequested`(→PDF 저장) 배선. 표 drag-to-size(`BeginTableDraw`)도 이식 완료(아래 ⓚ).
- **로컬라이제이션**: [x] KO/EN `RichEditorLocalization`(이식 완료). [x] **접근성 오토메이션 피어**(`RichEditorAutomationPeer : FrameworkElementAutomationPeer, IValueProvider`).
- **컨트롤 편의 API**: [x] `ToJson/LoadJson/ToHtml/LoadHtml/ToRtf/LoadRtf/SavePackageAsync/LoadPackageAsync/Clear/GetPlainText/CanUndo/CanRedo/InsertHtml`, [x] `GetCaretFormat/GetStatus/StatusChanged`.
  - [x] **이벤트 parity**(`RichEditor.Status.cs`): 원본 0.8.0 `PublicAPI`에 있던 `TextChanged`(문서 내용·구조·서식 변경), `SelectionChanged`(캐럿/선택 이동), `DocumentChanged`(Document 인스턴스 교체) 이식. `PushUndo`(모든 변경의 보편 초크포인트)에서 `MarkTextChanged` 마킹→`RaiseStatusChanged`가 pending 플러시, 선택은 `_selSnapshot` 비교로 실제 이동 시에만 발화. `StatusChanged`는 coarse 신호로 유지.
  - [x] **외형 커스터마이징**(`RichEditor.Appearance.cs`): `SelectionBrush`/`CaretBrush` DP(WinUI `Brush`, 기본 SolidColorBrush) — 하드코딩 `SelectionFill`/`CaretColor` static을 brush에서 색을 뽑아내는 인스턴스 계산으로 치환(캐럿·선택 하이라이트·표 선택·IME 밑줄 모두 반영), 변경 시 캔버스 무효화.
  - 남은 순수 명명 차이(기능은 이미 존재): 원본 `SetFontFamily`↔포트 `SetRunFontFamily`, 원본 `InsertImageBytes/InsertImage/InsertImageFromFileAsync`↔포트 `InsertImageBlock/InsertInlineImage`, 공개 래퍼 미노출 `SetListStyle`(내부 `SetListType`)·`FocusDocumentEnd`·`PasteFromClipboardAsync`(Ctrl+V 경로는 존재). 기능 parity는 충족, API 시그니처 별칭은 선택 사항.
- **Native AOT 퍼블리시 완료** — self-contained `win-x64.pubxml`(PublishAot+SelfContained+SingleFile+Trimmed)로 13.2MB 네이티브 exe 게시·실행·Win2D 렌더 모두 확인. 정식 단위 테스트.

## 진행 상황
- [x] **Phase 0 — 스캐폴드**
  - `src/WinUIRichEditor` (라이브러리, net10.0-windows, Win2D 1.4.0, IsAotCompatible).
  - `samples/WinUIRichEditor.Demo` (unpackaged WinExe, WindowsPackageType=None).
  - `WinUIRichEditor.slnx`.
  - 데모 `MainPage`에 Win2D `CanvasControl` 스모크 렌더(`CanvasTextLayout` 텍스트). 빌드 0 warn/0 err, 런타임 실행 확인.
- [x] **Phase 1 — 문서 모델 + 포매터**
  - `Documents/` 16개 모델 파일 + 헬퍼(ColorUtil, ListMarkers, ImageInfo, ImageEncoder, FontExtensions).
  - 타입 치환: `IBrush?`→`Color?`, `TextDecorationCollection`→`[Flags] TextDecorationFlags`, `FontWeight`(enum)→`Windows.UI.Text.FontWeight`(struct, 비교는 `.IsBold()`), `FontStyle`→`Windows.UI.Text.FontStyle`, `TextAlignment`→`Microsoft.UI.Xaml.TextAlignment`, `AvaloniaList`→`List`, `AvaloniaObject` 제거, `Bitmap`→`CanvasBitmap`(디코드는 렌더 계층으로 연기).
  - `Formatters/`: DocumentSerializer(JSON source-gen), DocumentPackage(.flow zip), HtmlDocumentFormatter, RtfDocumentFormatter, PdfWriter, RoundTripHarness.
  - 이미지: 자연 크기는 `ImageInfo`가 인코딩 헤더에서 동기 파싱(디바이스/비동기 디코드 회피), PNG 인코딩 폴백은 `ImageEncoder`(SaveAsync + ConfigureAwait(false)).
  - 검증: 라이브러리+데모 0 warn/0 err 빌드. 데모에 JSON/HTML/RTF 라운드트립 자가검증 하니스(6 checks).
  - 비고: `WinRT TextDecorations`와 충돌 피해 enum명 `TextDecorationFlags`. RTF writer의 `RichEditor.ListMarkerText`는 공유 `ListMarkers.Text`로 추출(컨트롤은 Phase 2에서 forward).
- [x] **Phase 2 — 렌더링 엔진**
  - [x] **2a**: `RichEditor : ContentControl`(ScrollViewer + `CanvasVirtualControl`), `Document`/`DefaultFontFamily`/`DefaultFontSize` DP.
    - `BuildTextLayout`→`CanvasTextLayout`(공유 디바이스, per-range `SetFontFamily/Size/Weight/Style/Color/Underline/Strikethrough`), 문단 서식 캐시(`ParagraphSig`).
    - 인라인 이미지: `SpacerInlineObject : ICanvasTextInlineObject`로 U+FFFC 공간 예약 + 레이아웃 후 `GetCharacterRegions`로 비트맵 직접 그리기.
    - 이미지 비동기 디코드 `ImageCache`(요소 키, RawBytes 보존, 완료 시 invalidate).
    - 렌더: 문단(배경·인용막대·리스트마커 per-line·정렬·헤딩), 구분선, 블록이미지. 표/인라인표=placeholder 박스.
    - 콘텐츠 높이 측정 → 캔버스 크기 → ScrollViewer 스크롤.
  - [x] **2b (표)**: 재귀 `LayoutTable`+`AssembleTableLayout`+`MeasureCellContentHeight`+`CellImageSize` 이식(`RichEditor.Tables.cs`), rowH는 위치 독립이라 `tb` 키로 캐시. 읽기 전용 표 렌더(셀 배경·테두리·재귀 셀 블록·중첩 표), 인라인 표 렌더(region 원점에 `DrawNestedTable`).
  - [x] **2c**: 커스텀 줄간격(LineHeight/LineSpacing), 런 배경 하이라이트, 페이지네이션(페이지 뷰) — 모두 완료(아래 Phase 5 / "페이지 뷰" 항목 참조).
- [x] **Phase 3 — 입력**
  - [x] **3a**: 포커스(IsTabStop), 포인터 히트테스트(`HitTest(x,y,out region)`→오프셋), 캐럿(블링크·`GetCaretPosition`)·드래그/Shift 선택, 자체 편집 코어(텍스트 삽입·Backspace/Delete·Enter 분할·Shift+Enter 소프트개행·좌우상하/Home/End·Ctrl+A). 부모 와이어링(`UpdateParents`/`NormalizeBlocks`) 이식. 최상위 문단 대상.
  - [x] **3b**: 더블클릭=단어 선택, 트리플클릭=문단 선택(`OnCanvasPointerPressed` 수동 클릭카운트 — WinUI는 ClickCount 미제공, 시간+근접 판정), Shift+클릭 선택 확장. 표 **Tab/Shift+Tab 셀 이동**(`HandleTab`+`AllCellsInOrder`/`FindCell`, 문서순·중첩표 하강, 마지막 셀 Tab=최상위 표 행 추가), 셀 밖 Tab=공백 삽입. 블록(이미지/표) 클릭 선택은 Phase 5(`BlockSelection`/`TableResize`).
  - [x] **3c (키보드 마감, 2026-06-25)**: Home/End 시각 줄 경계(`MoveToLineEdge`), Ctrl+←/→ 단어 이동(`WordMove`), Ctrl+Backspace/Delete 단어 삭제(`WordDelete`), Ctrl+Home/End 문서 처음/끝(`GoToDocEdge`), PageUp/PageDown(`MovePage`). (원본의 화살표 "블록 캐럿" `_caretBlock`만 미이식 — 클릭 선택+화살표 통과로 대체.)
  - 비고: 한글 등 IME 조합 입력은 Phase 4(`CoreTextEditContext`). 평문/확정 문자는 `CharacterReceived`.
- [x] **Phase 4 — IME** (`CoreTextEditContext`)
  - `CoreTextServicesManager.GetForCurrentView()`가 WinUI3 데스크톱(Win26100)에서 **동작 확인**(런타임 프로브). 우회책 불필요.
  - 설계: IME 버퍼 = **캐럿 문단 평문**. `TextUpdating`이 조합/확정 문자를 문단에 삽입, `FormatUpdating` 범위에 밑줄 오버레이, `CompositionStarted/Completed`로 조합 상태 추적.
  - `RichEditor.Ime.cs`: TextRequested/SelectionRequested/TextUpdating/SelectionUpdating/FormatUpdating/LayoutRequested + 포커스 알림 + `SyncIme`(편집/캐럿 후 IME 동기화).
  - **핵심 발견**: WinUI3 데스크톱에서 `TextUpdating`은 **IME 조합에만** 발화. 평문 영문은 `CharacterReceived`로 들어옴 → `CharacterReceived`는 `_composing`일 때만 억제(=`_imeEnabled`로 막으면 영문 전멸). 영문+한글(a: 조합·밑줄·정상확정) 둘 다 동작 확인.
  - [x] **후보창 위치 수정**: `CaretScreenRect`가 `TransformToVisual(null)`(DIP)×rasterization scale + `GetActiveWindow`/`ClientToScreen` 클라이언트 원점(물리 px)을 더해 진짜 화면 물리좌표 반환 → LayoutRequested가 캐럿 아래에 IME UI 배치(문서화된 WinUI3 CustomEditControl 방식과 일치). 한글 조합 회귀 없음 확인.
  - [x] **undo 연계**: `OnImeTextUpdating`이 편집 전 `PushUndo("ime")`로 스냅샷 → 조합의 다수 TextUpdating이 undo 한 그룹으로 코얼레스, `CompositionCompleted`가 `_coalesceKey`를 리셋해 다음 조합/편집이 새 그룹. 실기 확인: "안녕" 조합 후 Ctrl+Z 한 번에 전체 제거.
  - [x] **표 셀 내 IME 검증**: 표 셀 클릭→캐럿 진입→한글 조합("안녕") 확정이 셀 문단에 정상 삽입(실기 확인). IME 버퍼가 캐럿 문단 기반이라 셀도 동일 경로로 동작.
- [x] **Phase 5 — 클립보드·서식·표·이미지·찾기·툴바**
  - [x] **Undo/Redo**: `UndoManager` 이식(스냅샷+전역 인덱스 캐럿 복원), 코얼레싱(type/del/ime 묶음), Ctrl+Z/Y/Shift+Z. `ApplyHistoryState`가 Document DP 교체 후 캐럿 복원.
  - [x] **클립보드**: Ctrl+C/X/V. 복사=평문+HTML(`HtmlFormatHelper.CreateHtmlFormat`)+내부 리치 스냅샷. 붙여넣기 우선순위 내부리치(텍스트 일치 시)→외부HTML(`GetStaticFragment`→ParseHtml)→평문. `InsertDocumentAtCaret`(단일 문단=인라인, 다중=문단 분할+스플라이스).
  - [x] **서식 명령**(`RichEditor.Formatting.cs`): ToggleBold/Italic/Underline/Strikethrough, SetForeground/Highlight(Color), SetFontSize/RunFontFamily, 정렬, 헤딩, 인용, Indent, 불릿/번호(하드라인 분할+선택 재매핑). 캐럿 워드 적용 + pending 스타일(빈 위치 토글→다음 타이핑). Ctrl+B/I/U. 런 배경(형광) 렌더 추가(`GetCharacterRegions` 직접 채움).
  - [x] 데모 툴바(텍스트 버튼) — Symbol enum 크래시 회피 위해 StackPanel+Button.
  - [x] **찾기/바꾸기**(`RichEditor.FindReplace.cs`): FindNext/Prev/ReplaceNext/ReplaceAll(랩어라운드), `ScrollCaretIntoView`(캐럿/매치를 뷰포트로 스크롤 — 화살표·편집·찾기 공통). 데모 찾기 바.
  - [x] **파일 열기/저장**(데모): FileOpen/SavePicker + HWND interop(`WindowNative.GetWindowHandle`/`InitializeWithWindow`), .flow(`DocumentPackage`)/.json(`DocumentSerializer`)/.html(`HtmlDocumentFormatter`). `App.MainWindow` 노출.
  - [x] **컨텍스트 메뉴**(`RichEditor.ContextMenu.cs`): 우클릭 MenuFlyout. *(2026-07-06 HWP식 재구성 + 슬림 기본 `ShowFormattingMenu` + 단축키 힌트 — CHANGELOG "2026-07-06" 참조.)*
  - [x] **이미지 삽입**(`RichEditor.Images.cs`): `InsertImageBlock(bytes)` — 자연 크기는 `ImageInfo`, 콘텐츠 폭에 맞춰 축소, 문단 분할 후 블록 삽입. 데모 피커.
  - [x] **표 셀 편집(3b 일부)**: 히트테스트 셀 하강(`HitTestBlockList`), 셀 캐럿 위치(`CaretInBlockList`), 셀 문단에 캐럿/선택/IME밑줄 렌더, 셀 편집 시 조상 표 행높이 캐시 무효화(`InvalidateCaretTableMeasure`).
  - [x] **표 구조 우클릭 메뉴**(`RichEditor.ContextMenu.cs`+`RichEditor.Tables.cs`): 셀 안 우클릭 시 "표" 서브메뉴 — 위/아래 행 삽입·행 삭제, 좌/우 열 삽입·열 삭제, 셀 병합/분할(선택 사각형 `SelectedCellRange`+`IsCleanRect`), 표 삭제. 모델 `InsertRow/DeleteRow/InsertColumn/DeleteColumn/MergeCells/UnmergeCell` 활용.
  - [x] **클립보드 확장**(`RichEditor.Clipboard.cs`): 붙여넣기 우선순위 내부리치→**RTF**(`view.GetRtfAsync`+`RtfDocumentFormatter.Parse`)→HTML→**이미지**(`StandardDataFormats.Bitmap`→바이트→`InsertImageBlock`)→**TSV/Excel→표**(`LooksTabular`+`InsertTableFromTsv`)→평문. `AllowRichPaste`/`AllowImages`/`AllowTables` 플래그 게이트. **이미지 클립보드 복사**(`CopyImageToClipboardAsync`+`DataPackage.SetBitmap`), **Ctrl+Shift+V 평문 붙여넣기**(`PasteAsync(plainOnly)`), **이미지 파일 드래그앤드롭**(`OnEditorDrop`, `ImageInfo` 헤더 검증) 포함.
  - [x] **컨트롤 편의 API**(`RichEditor.DocumentApi.cs`): `ToHtml/LoadHtml(Async)`, `ToRtf/LoadRtf`, `ToJson/LoadJson(Async)`, `SavePackageAsync/LoadPackageAsync`(.flow), `Clear`, `GetPlainText`, `CanUndo/CanRedo`, `InsertHtml`. 값타입 색상이라 async는 Clone 스냅샷+백그라운드 인코딩.
  - [x] **커스텀 줄 간격 렌더**(`RichEditor.cs`): `LineSpacing`(비례)·`LineHeight`(절대 DIP) → `CanvasTextLayout.LineSpacingMode=Uniform`. `ParagraphSig`/`EmptyLineHeight` 반영. 명령 `SetLineSpacing/SetLineHeight`(선택 문단 전체).
  - [x] **기능 플래그**(`RichEditor.Features.cs`): `AllowImages/AllowTables/AllowRichPaste`.
  - [x] ~~**EditorMode 프리셋**~~ → **2026-07-06 폐기.** 능력은 `IsReadOnly` DP + `Allow*` 플래그로 직접 표현(모드 번들 없음). `RichEditor.Modes.cs`에는 `IsReadOnly` 콜백(`OnReadOnlyChanged`: 블링크 정지·undo 클리어)과 이미지 소프트 리밋(`MaxRecommendedImages`/`GetImageCount`/`RecommendedImageLimitExceeded`)만 남음. 상세: CHANGELOG "2026-07-06".
  - [x] **상태/캐럿 서식 API**(`RichEditor.Status.cs`): `StatusChanged` 이벤트(편집·서식·캐럿/선택 이동 시), `GetCaretFormat()`(record struct), `GetStatus()`(글자/단어/줄·칸).
  - [x] **로컬라이제이션**(`RichEditorLocalization.cs`): KO/EN 키 테이블, `Language`/`Register`/`GetString`, `LanguageChanged`(원본 직역).
  - [x] **호스트 컨트롤(코드 전용)**: `RichEditorToolbar`(undo/redo, 글꼴·크기 콤보, B/I/U/S 토글+캐럿 반영, 색/형광 Flyout, 제목·정렬 콤보, 불릿/번호/인용, 들여쓰기, 줄간격, 표/이미지/구분선 삽입; `Target.StatusChanged`로 동기화, `ImagePicker` 콜백). `RichEditorView`(툴바+에디터+상태바 Grid). **데모는 4페이지 네비 셸**(MainWindow 네비 바 + Frame): ① 컨트롤 ② 읽기 전용(`IsReadOnly=true`, ControlPage 파라미터) ③ 컨트롤+툴바(ToolbarPage) ④ View(ViewDemoPage). 공유 샘플 `DemoContent`. View 툴바는 동일 `RichEditorToolbar`에 파일 액션(`TrailingItems`)+크롬 줄+상태바를 더한 것(레이어 차이 의도적).
  - [x] **블록 이미지 선택·리사이즈·삭제**(`RichEditor.BlockSelection.cs`): 블록 이미지 클릭→선택(파란 테두리+우하단 핸들), 핸들 드래그→비율 고정 리사이즈(`BlockImageRects` 워크가 DrawDocument y-전진 미러), Delete/Backspace 삭제. 타이핑·다른 키·다른 클릭·문서변경 시 선택 해제.
  - [x] **하이퍼링크**(`RichEditor.Hyperlink.cs`): `SetHyperlink/CurrentLinkUri/EditHyperlinkAsync`(ContentDialog: OK/제거/취소)/`OpenLinkAtCaretAsync`(`Launcher.LaunchUriAsync`). 우클릭 메뉴에 링크 열기/편집/제거/삽입.
  - [x] **포맷 페인터**(`RichEditor.Formatting.cs`): `StartFormatPainter`(소스 런 서식 캡처·토글), 드래그 선택 후 release 시 `ApplyFormatPainterToSelection`, 툴바 🖌 토글 버튼+armed 반영.
  - [x] **인라인 이미지 선택·리사이즈·삭제 + 삽입**(`RichEditor.BlockSelection.cs`+`RichEditor.Images.cs`): 렌더가 `_inlineImageRects`에 인라인 이미지 rect 적재(DrawInlineObjects→TrackInlineImage), 클릭 선택·핸들 드래그 리사이즈(비율 고정, 셀 내부면 표 행높이 무효화)·Delete 삭제. `InsertInlineImage(bytes)` + 툴바 🖼ᵢ 버튼. 블록/인라인 선택은 `_selectedBlock`/`_selectedInline`로 분리, `ClearObjectSelection`로 통합 해제. 핸들 hover 시 `ProtectedCursor`로 대각 리사이즈 커서(`OnCanvasPointerMoved`→`UpdateHoverCursor`).
  - [x] **이미지 우클릭 메뉴**(`RichEditor.ContextMenu.cs`+`RichEditor.Images.cs`): 이미지 우클릭 시(블록/인라인) 크기 프리셋(원본/½/⅓/¼, 자연크기×비율, 콘텐츠폭 캡)·교체(`ImageReplacePicker` 콜백+`ImageCache.Invalidate`)·저장(`ImageSaveHandler` 콜백)·삭제. 데모에서 picker/save 콜백 연결.
  - [x] **draw-to-size 표 삽입**(`RichEditorToolbar.cs`): 표 버튼 Flyout에 8×10 그리드 피커 — 칸 hover로 행×열 미리보기("R × C"), 클릭 시 `InsertTable(r,c)`.
  - [x] **표 열 너비 리사이즈**(`RichEditor.TableResize.cs`): 렌더가 `_columnBoundaries`에 열 경계 rect 적재(`RecordTableResizeBoundaries`, `DrawNestedTable`에서 호출해 **최상위·중첩·인라인 표 모두** 커버), 경계 드래그로 너비 조정(내부=인접 두 열 재분배·총폭 고정, 우측끝=표 폭 변경), hover 시 ↔ 커서. 중첩/인라인은 조상 표 행·호스트 문단까지 리플로되도록 `_tableRowHeights.Clear()`.
  - [x] **표 행 높이 리사이즈**(`RichEditor.TableResize.cs`): `_rowBoundaries`에 행 하단 경계 적재, 드래그로 `RowHeights[r]` 조정(min 20, 콘텐츠 높이 미만으론 안 줄어듦), hover 시 ↕ 커서.
  - [x] **표 블록 선택**(`RichEditor.TableResize.cs`): `_tableRects`에 표 외곽 rect 적재, 좌/상단 경계(우/하단은 리사이즈 경계라 제외) 클릭 시 `_selectedBlock=tb`, 파란 외곽선 그리기(`DrawTableSelectionChrome`), Delete로 표 삭제(`DeleteSelectedBlock` 재사용), hover 시 ⤧ 이동 커서.
  - [x] **접근성 피어**(`RichEditorAutomationPeer.cs`): `IValueProvider`(Value=평문, IsReadOnly, SetValue=줄별 `<p>`로 LoadHtml), `OnCreateAutomationPeer` 연결, ReadOnly 변경 시 `NotifyReadOnlyChanged`.
  - [x] **인라인 표 편집·블록↔인라인 토글**(`RichEditor.Tables.cs`+`RichEditor.Input.cs`): `ConvertTableBlockToInline`/`ConvertInlineTableToBlock`(우클릭 표 메뉴 "글자처럼 취급"/"본문 표로 전환"), `HitInlineTable`로 인라인 표 셀 마우스 히트테스트(클릭해 캐럿 진입·편집).
  - [x] **표 셀 세로 캐럿 이동**(`RichEditor.Input.cs` `VerticalInCell`): 인라인 표는 `SetInlineObject`로 표 전체 박스를 레이아웃에 예약해 ±2px 캐럿 넛지가 셀 여백에 갇혀 포인트 기반 ↑/↓가 안 됐음 → 셀 안에서는 **논리적 행 이동**으로 처리. (a) 같은 셀의 위/아래 줄 → (b) 위/아래 행 같은 열 셀(desiredX 보존) → (c) 표 첫/끝 행이면 표 박스 전체를 건너뛰어 바깥 문단으로 탈출. 표 doc 사각형은 `_inlineTableRects`(인라인)·`_tableRects`(최상위 블록 표)에서 조회(`TableDocRect`). `CaretToDocPoint`/`CaretInBlockList`에 `CaretInInlineTable` 하강 추가(인라인 셀 캐럿 기하 해상).
  - [x] **페이지네이션→인쇄/PDF** 완료(위 페이지 뷰·인쇄&PDF 항목 참조).
- [x] **Phase 6 — 테스트 + 데모 마감 + AOT 퍼블리시 검증**
  - [x] Release 솔루션 빌드 0/0. 플레인 `dotnet publish -c Release -r win-x64` 성공(~97MB exe).
  - [x] **Native AOT 퍼블리시 — 빌드+런타임 모두 성공**(2026-06-23 재검증).
    - 게시 레시피: self-contained `samples/.../PublishProfiles/win-x64.pubxml`(`PublishAot`+`SelfContained`+`PublishSingleFile`+`PublishTrimmed`, csproj `WindowsAppSDKSelfContained=true`) → **13.2MB 네이티브 exe**. 산출물에 `coreclr.dll`/`clrjit.dll`/`System.Private.CoreLib.dll`/관리형 `WinUIRichEditor.dll` 부재(=진짜 AOT), 동봉 DLL(Microsoft.ui.xaml/Win2D/WindowsAppRuntime 등)은 self-contained WinAppSDK 네이티브 런타임.
    - 실행·렌더 확인: `PrintWindow` 캡처로 H1·서식 런·정렬·인용·리스트·표까지 Win2D `CanvasTextLayout`이 정상 렌더. → **Win2D `CanvasDevice.GetSharedDevice()`가 AOT에서 동작.**
    - **빌드 차단(PRI277) 해결책**(유지 필요): ① 라이브러리 `GenerateLibraryLayout=true` ② 데모 MSBuild 타깃 `_StripStaleWinAppSdkRuntimePri`로 `windowsappsdk.winui\1.8` PRI 제거(Win2D 1.4.0이 WinUI 1.8.x 런타임 의존 → WinAppSDK 2.2와 `TextCommandDescriptionCopy` 충돌).
    - **핵심 교정**: 이전 "런타임 크래시(combase 0x80004005)"는 **framework-dependent** AOT의 한계였고, **self-contained**로 게시하면 WinRT 활성화가 되어 해결됨. "Win2D #960이 AOT를 막는다"는 이전 결론은 이 구성에서 **오류**. (메모리 `winui3-aot-pri-conflict`)
  - [x] **단위 테스트**(`tests/WinUIRichEditor.Tests`, xUnit.v3, `dotnet test`로 헤드리스 실행, 프로젝트는 `OutputType=Exe`(v3 요건)): 모델·포매터 26개 통과 — JSON/HTML/RTF/.flow 라운드트립(텍스트·서식·표·병합셀), TableBlock 연산(행열 삽입삭제·병합·span·clone), TextRange(GetText/Delete/ApplyPropertyValue/Coalesce), ImageInfo·ListMarkers·Localization. **헤드리스 가능 핵심**: 모델 생성자/포매터가 `Microsoft.UI.Text.FontWeights`(WinRT 정적)를 호출하던 것을 값 구조체 `FontWeightValues`로 치환 → WinAppSDK 런타임 활성화 없이 테스트(겸 런타임 팩토리 호출 제거로 미세 성능 이점). 컨트롤(`RichEditor`) 자체는 DP 등록 정적 생성자가 런타임을 요구해 헤드리스 불가 → 모델/포매터 위주.

## 메모리 최적화 (2026-06-26)
parity 달성 후 라이브러리 메모리 사용량을 측정·개선. 측정 하네스 `samples/MemBaseline`(env `MEMTEST_MODE`로
baseline/editor/editorbig/editorro/editorfrag/multi/reclaim 모드 전환, `MEMTEST_COUNT`로 규모 지정) 추가.
WinUI3 키보드 포커스가 자식 콘텐츠-아일랜드 HWND라 외부 입력 주입이 에디터에 안 닿아, 자가구동 인앱 하네스로 측정.

**측정된 한계(marginal) 비용:** 호스트 앱에 더해지는 라이브러리 비용 = **고정 ~33MB**(Win2D `CanvasDevice`/D3D,
`GetSharedDevice`로 인스턴스 간 공유 → multi 모드 1→8개 ≈ +0.1~0.5MB/개, 다중 에디터 저렴) + **문서 내용 비례**.
**누수 없음**(load→clear 사이클마다 관리 힙 완전 해제, Priv는 할당자 재사용으로 평탄화). **read-only는 렌더 비용이
동일해 메모리 절감 아님**(실측 확인) — undo 미적립·블링크 정지는 CPU/의미 기능. 상세는 `CHANGELOG`/소스 주석.

- [x] **배포 다이어트**(`samples/.../PublishProfiles/win-x64.pubxml` + `WinUIRichEditor.Demo.csproj`): AOT 게시 폴더
  **181.5 → 80.3MB**. (1) MSBuild 타깃 `_TrimUnusedWindowsMlRuntime`로 미사용 `onnxruntime.dll`+`DirectML.dll`(~38.5MB,
  WinAppSDK self-contained이 끌고 온 Windows-ML, 프로세스에 미로드) 제거 (2) `CopyOutputSymbolsToPublishDirectory=false`로
  네이티브 AOT pdb(~64MB) 미복사(`DebugType=none`·후처리 삭제는 ILCompiler `_CopyAotSymbols`가 이후 복사라 무효).
- [x] **레이아웃 캐시 가상화**(`RichEditor.cs`/`RichEditor.Tables.cs`): `MeasureContentHeight`가 스크롤바 높이 때문에
  전 문단 `CanvasTextLayout`을 빌드·캐시(상한 10,000)하던 근본 원인 → ① 싼 `_heightCache`(double)로 측정 분리 ② 측정은
  캐시 안 거치는 transient `CreateLayout`(`using`으로 즉시 dispose) ③ 무거운 layout 캐시는 렌더/히트테스트만 채워 뷰포트
  크기 유지(안전망 cap 2048). 캐시 비울 때 네이티브 layout/bitmap **Dispose**(기존 GC 파이널라이저 의존 제거).
  `ImageCache`: 미호출이던 `Prune` 누수 수정 + `Clear`로 문서 교체 시 GPU 비트맵 해제. 대용량 Priv 200→4000문단
  128→170MB(준선형, 기존 추정 ~600MB → ~75%↓).
- [x] **Undo 메모리 예산**(`UndoManager.cs`): 최대 50개 전체 문서 깊은 복제 → **개수(50)+바이트 예산(64MB, 최소 3단계)
  이중 제한**(`ApproxBytes`는 텍스트만; 이미지 RawBytes는 Clone 참조공유라 제외). 대용량 편집 시 undo 폭증 방지.
- [x] **모델 컴팩션**(`Documents/RunNormalizer.cs`): 로드/파싱(HTML/.flow/RTF)이 단어별 span→Run 단편화를 남기던 빈틈
  (편집 경로만 `TextRange.CoalesceRuns` 호출) → 로드 진입점(`ParseHtml`/`ParseHtmlAsync`/`FromDto`/`RtfDocumentFormatter.Parse`)에
  `RunNormalizer.Compact`(인접 동일서식 Run 병합 + FontFamily 인터닝) 연결. Word/Docs 붙여넣기형 문서에서 run 수 20×↓,
  관리 힙 ~46%↓(11.4→6.1MB). 단 헤드라인 Priv엔 미미(모델은 전체의 작은 조각, 네이티브 렌더가 지배) — GC압력·붙여넣기
  perf 이득 위주. 콘텐츠 불변이라 .flow 라운드트립 호환 유지.

> **검증 상태:** 빌드 0/0, 데모가 리치 샘플(표·이미지·리스트)로 회귀 없이 렌더. 단, 스크롤/캐럿/편집·undo의
> **인터랙티브 정확성은 외부 입력 주입 불가로 미검증** — 사람이 긴 문서 스크롤·편집·undo로 확인 권장.
> 더 짜낼 여지: 모델 플라이웨이트는 한계체감(모델이 작은 조각)이라 비권장. 이미지 위주 문서는 Tier2(오프스크린
> 디코드 축출/해시키 공유)가 네이티브를 실제로 줄일 수 있음(미구현).

## 전수 코드 리뷰 후속 수정 (2026-07-13)
전 소스 정밀 리뷰에서 나온 버그·성능 항목 중 안전한 것들을 일괄 수정 (빌드 0/0, 테스트 43/43 통과).

- [x] **셀 내 문단 병합**(`RichEditor.Input.cs` `MergeContainerOf`): Enter는 셀 안 문단 분할을 지원하는데
  Backspace/Delete 병합은 top-level 전용이던 비대칭 → 컨테이너 일반화(FlowDocument | TableCell). 셀 경계는
  여전히 병합 경계(다른 셀로 안 넘어감). `InsertParagraphBreak`도 분할 불가 컨테이너면 PushUndo 전에 반환
  (유령 undo 스텝 방지).
- [x] **HTML 내보내기 소프트 줄바꿈**(`HtmlDocumentFormatter.EmitInline`): Run 내 '
'(Shift+Enter)을 `<br/>`로
  방출(기존엔 HTML 공백으로 붕괴 → 복사/저장 시 소실). 파서의 `<br>`→"
"과 라운드트립 폐합.
- [x] **셀 문단 Home/End 폭 오류**(`RichEditor.Tables.cs` `ParagraphWrapWidth` + `MoveToLineEdge`): 셀 문단을
  top-level 폭으로 레이아웃해 시각적 줄 경계가 틀리고 layout 캐시를 스래싱하던 것 → 셀 내부 폭(anchor span
  열너비 합 − 패딩)으로 계산.
- [x] **IME 조합 시 문단 걸친 선택 미삭제**(`RichEditor.Ime.cs`): CaretSelectionRange가 collapsed로 보고하는
  cross-paragraph 선택 상태에서 한글 조합 시작 시 선택을 먼저 삭제(영문 CharacterReceived 경로와 동일 동작)하고,
  이동한 캐럿만큼 `_imeRangeDelta`로 이후 조합 범위를 재매핑. CompositionCompleted/FocusEnter/버퍼 재통지 시 리셋.
- [x] **찾기/바꾸기 이벤트 플러시**(`RichEditor.FindReplace.cs`): FindNext/FindPrev/ReplaceAll에
  `RaiseStatusChanged()` 추가 — TextChanged/SelectionChanged가 다음 무관한 입력까지 밀리던 지연 해소.
- [x] **페이지 카운트 캐시**(`RichEditor.Print.cs` `GetPrintPageCount`): 페이지 모드에선 `EnsurePageBreaks()` 재사용
  (상태바가 StatusChanged마다 전체 문서를 재페이지네이션하던 비용 제거).
- [x] **드롭 위치 삽입**(`RichEditor.Input.cs` `OnEditorDrop`): 이미지 드롭 시 드롭 지점으로 캐럿 이동 후 삽입
  (기존엔 드래그 전 캐럿 위치에 삽입).
- [x] **RTF 검정 하이라이트**(`RtfDocumentFormatter.ColorIndex(blackIsDefault)`): 검정 배경 하이라이트가
  colortbl 인덱스 0으로 접혀 소실되던 것 수정(전경색 검정=기본 규칙은 유지).
- [x] **렌더 perf — 셀 선택 캐시**(`_renderCellSel`): `CellBlockSelection()`(문서 2회 전수 탐색)을 draw 패스당
  1회로 — 문단마다 재계산해 선택 렌더가 O(문단×문서)이던 것 제거.
- [x] **렌더 perf — 표 리사이즈 무효화 표적화**(`InvalidateTableMeasure`): 열/행 드래그 중 `_tableRowHeights.Clear()`
  (전 표 재측정) → 해당 표+조상 체인만 무효화. `AfterStructuralEdit`와 헬퍼 공유.

- [x] **P1 — 키 입력당 전체 문서 텍스트 해싱 제거**(`Run.TextHash` + `ParagraphSig` + `GetStatus` 캐시):
  ① `Run.Text`를 backing field로 바꾸고 FNV 해시를 run 단위 lazy 캐시(문자열 불변 → 모든 텍스트 변경이 setter 경유,
  누락 불가능한 무효화). `Clone`은 해시까지 복사(undo 스냅샷 재해싱 방지). ② `ParagraphSig`가 `MixStr(r.Text)` 대신
  캐시 해시+길이를 mix → 문단 sig가 O(문자수)→O(런수). 측정(`MeasureContentHeight`)·페이지네이션(`_lineCache`)·
  렌더 컬링·`_heightCache`/`_layoutCache` 판정이 전부 자동 수혜. 서식 필드는 여전히 live로 읽으므로 stale 불가.
  ③ `GetStatus`(상태바가 StatusChanged마다 호출)도 문단별 (chars,words,breaks)를 sig로 캐시(`_statsCache`,
  `ClearLayoutCache`에서 해제) — 캐럿 문단만 문자 단위 스캔. 합산 정합성: 단어는 문단 경계('
')를 못 넘으므로
  문단별 합=전체. 타이핑 비용이 문서 문자수 비례 → 문단수(런수) 비례로.

- [x] **P2 — 매 프레임 문서 전체 지오메트리 기록 패스 제거**: 히트테스트 rect(인라인 이미지/표, 표 외곽·리사이즈
  경계)를 "매 draw마다 전 문서 재기록"에서 "그려질 때 객체 identity 키로 기록(Dictionary) + `RelayoutToViewport`에서만
  무효화(`ClearRecordedGeometry`)"로 전환. rect는 문서 좌표라 스크롤엔 불변; 위치가 변하는 모든 경로는 relayout을
  지나므로 무효화 누락 없음. 상호작용은 가시성이 전제라 클릭 가능한 객체는 항상 기록돼 있음. 이로써
  `_recordGeometryThisPass` 제거 — 연속 모드에서 atomic-inline 문단·표도 완전 컬링, 페이지 모드의 "0페이지 강제
  워크"도 제거(보이는 페이지만 그림). print는 `_printMode` 게이트로 화면 지오메트리 오염 방지. 부작용: 캐럿이
  화면 밖 표에 있을 때 상하 이동이 정밀 지오메트리 없이 폴백 경로를 탈 수 있음(스크롤 복귀 시 자동 회복).
- [x] **RTF `onttbl` 파싱**(2순위 기능): `N`+폰트 테이블을 읽어 붙여넣기/로드 시 폰트 패밀리 보존(기존엔 전량
  소실). 폰트별 `charset`→코드페이지 매핑(129=cp949 등)으로 **폰트명과 본문 'hh 바이트 모두** 문서 `nsicpg`보다
  정확한 인코딩으로 디코드. 자체 Write와 라운드트립. 테스트 3건 추가(폰트 라운드트립, cp949 폰트명/본문, HTML `<br/>`).
- [x] **Ctrl+휠 줌**(3순위 기능): 노치당 ~10%, `SetZoom` 클램프·fit-width 해제, Handled로 스크롤 차단.

> ⚠ 테스트 실행 주의: `dotnet build WinUIRichEditor.slnx` 후 `dotnet test --no-build`는 **다른 출력 경로의 스테일
> DLL**(bin\Debug vs bind\Debug)을 실행할 수 있음 — 테스트는 `dotnet test <csproj>`(빌드 포함)로 돌릴 것.

- [x] **P3 — 선택 비교 O(문서) 제거**(`ComparePositions` + `_paraIndexMap`): 문단 순서 인덱스 맵을 lazy 캐시
  (`MarkTextChanged`=모든 편집 경로 + `RelayoutToViewport`에서 무효화). `HasSelection`·`DrawSelectionHighlight`가
  `TextPointer.CompareTo`(전체 문서 워크) 대신 맵 조회 — 드래그 선택 렌더가 O(가시문단×문서)→O(가시문단).
  순서는 AllParagraphs와 CompareTo 모두 문서순 재귀라 동일; 미등록 문단은 -1(CompareTo와 같은 규칙).
- [x] **링크 파란색 렌더 일관성**(`CreateLayout`): NavigateUri가 있고 명시 Foreground가 없는 런은 링크 파랑으로
  렌더 — HTML 붙여넣기 링크(파랑 명시)와 인앱 `SetHyperlink`(기존엔 검정 밑줄)가 동일하게 보임.
- [x] **URL 자동링크**(`AutoLinkOnType`, 기본 on): 공백/탭/Enter로 토큰 완성 시 http(s)://·www. 토큰에 NavigateUri
  적용(www.는 https:// 접두). 문장부호 꼬리 제외, 이미 링크된 토큰은 불변경, 타이핑과 같은 undo 그룹.
- [x] **`DefaultFontSize` DP 계약 문서화**: 에디터 생성 런은 명시 10pt(원본 와이어 포맷 호환)라 이 DP가 입력
  텍스트를 재스타일하지 않음을 XML doc에 명시(호스트 구성 문서의 미지정 런·빈 문단 줄높이·툴바 폴백에만 적용).
  동작 변경은 .flow 호환/패리티 리스크로 보류.

- [x] **RTF 내보내기 심화 + 필드 파싱**: ① 하이퍼링크를 `{ield{\*ldinst{HYPERLINK "url"}}{ldrslt ...}}`
  실제 필드로 내보내고, 파서도 `ldinst`를 읽어(중첩 그룹 닫힘 시 URL 보존 가드) `ldrslt` 런에 NavigateUri
  적용 — Word/HWP/자체 라운드트립. ② 셀 콘텐츠: 블록/인라인 이미지 `\pict` 내보내기, 셀 내 중첩 표는 텍스트로
  평탄화(탭/\line — `\itap` 진짜 중첩은 subset 밖, 무단 드롭보다 나음).
- [x] **번호 리스트 단축키** Ctrl+Shift+7(Docs 관례; Word 표준 없음) — 단축키 테이블+컨텍스트 메뉴 힌트.
- [x] **여러 줄 평문 붙여넣기 = 문단 분할**(`InsertPlainTextBlock`): 개행을 문단 경계로(Word/HWP 기대). 한 줄이면
  기존 InsertText(서식 상속·undo 병합 유지), 셀 캐럿은 InsertDocumentAtCaret의 소프트 '
' 폴백.
- [x] **HTML `<pre>` 공백 보존**: pre 서브트리는 CollapseWhitespace 미적용(들여쓰기·개행 유지), 상속 폰트 없으면
  Consolas 기본. 테스트 2건 추가(RTF 하이퍼링크 라운드트립, pre 공백) — 총 48개.

- [x] **HWP/Word 이미지 붙여넣기 호환 보강**(사용자 리포트): ① RTF 파서 — `\dibitmap`(raw DIB)을 BMP 헤더
  래핑으로 수용, blip 키워드 없는 `\pict`도 바이트 스니핑으로 수용(WMF/EMF는 여전히 미지원 → ②로 폴백).
  ② PasteAsync — RTF가 `\pict`를 담고 있는데 파싱 결과에 이미지가 없으면 HTML 플레이버를 파싱해 이미지가
  있으면 그쪽 선택(표 충실도는 RTF 우선 원칙 유지). ③ HTML 파서 — file: 이미지 차단 상태에서도 `%TEMP%` 아래
  경로는 허용(Word/HWP CF_HTML이 방금 복사한 그림을 임시 파일로 참조; 임시 폴더 밖은 계속 차단). ④ RTF 라이터 —
  `\pict`에 `\picw/\pich`(자연 픽셀 크기) 동봉(goal만 있으면 무시하는 소비자 대응). HWP 실붙여넣기: 에디터→HWP OK,
  HWP→에디터 실패 지속 → 실제 HWP 클립보드 덤프로 진단: HWP RTF는 그림을 `\wmetafile8`(EMF 래핑, 디코드 불가)로
  넣고, HTML은 `file:///%TEMP%\Hnc\BinData\*.png` + `width="168pt"` 속성. **진짜 원인 2개 추가 발견·수정**:
  ⑤ `HtmlFormatHelper.GetStaticFragment`가 `file:///`를 **`ms-clipboard-file:///`로 재작성** → LoadImage가
  이 스킴을 file:로 정규화해 수용. ⑥ `ReadPx`가 속성의 pt/px 접미사 수용(pt→px ×4/3). 헤드리스 재현으로
  앱 경로 이미지 2/2 파싱 확인, 회귀 테스트 추가(총 49개). **HWP 양방향 사람 검증 완료(2026-07-13)**.

## 2차 전수 리뷰 + 블록 레이아웃 맵 (2026-07-13)
1차 리뷰에서 못 본 파일(툴바 본체·WrapPanel·PrintHelper·SystemFontInfo)과 이번 세션 신규 코드를 재검토,
남은 최대 핫패스를 제거. 빌드 0/0, 테스트 49/49.

- [x] **블록 레이아웃 맵**(`EnsureBlockLayout` — RichEditor.cs): 최상위 블록별 (top, height, 번호시작)을
  (내용×폭)당 1회 계산해 모든 doc-space 워크가 공유. 효과: ① `DrawContentWalk` — 스크롤 프레임마다 전 블록
  y-누적(컬링된 문단도 sig+캐시 조회)하던 것 → 이진 탐색 + 가시 블록만, 클립 지나면 break. ② `GetPositionFromPoint`
  (클릭/드래그마다) → O(log n) + 최근접 문단은 정렬된 top 기반 양방향 스캔·조기 종료. ③ `CaretToDocPoint`
  (키 입력마다 수 회: 스크롤/IME/desiredX) → **부모 체인**으로 최상위 블록 O(깊이) + 맵 O(1) 조회
  (`TopLevelBlockFor`). ④ `BlockImageRects`·`MeasureContentHeight`도 맵 소비. 번호 리스트는 블록별
  orderedStart를 맵에 저장해 컬링과 무관하게 정확.
  **무효화 계약**: `MarkTextChanged`(모든 편집) + `ClearLayoutCache` + `RelayoutToViewport` 진입 시 무조건
  (드래그 리사이즈는 PushUndo가 드래그 시작 1회뿐이라 per-move 무효화가 필수 — RelayoutToViewport가 그 funnel).
- [x] **붙여넣기 이중 언두 스텝 수정**(`InsertPlainNoUndo`): `InsertDocumentAtCaret`의 셀 폴백이 `InsertText`를
  불러 caller의 스냅샷 + InsertText의 스냅샷 2개가 쌓이던 것 → 언두 없는 삽입 헬퍼로 교체(1 붙여넣기 = 1 언두).
- [x] **툴바 Sync 할당 제거**: 키 입력마다 `new SolidColorBrush(Black)` 3개 만들던 것 → 정적 `BlackInk` 공유.
- 추가 검토 결과: ToolbarWrapPanel/PrintHelper/SystemFontInfo/AutomationPeer 특이사항 없음.

> **인터랙티브 검증 완료(2026-07-13, 사람 확인)**: 대형 문서 스크롤·클릭·드래그 선택, 이미지/표 드래그 리사이즈,
> 번호 리스트 연속성, 페이지 모드, 붙여넣기 언두 — 블록 레이아웃 맵 이후 전부 정상.

- [x] **읽기 전용 링크 UX(브라우저 관례)**(2026-07-13, 사용자 요청·검증 완료): 뷰어(IsReadOnly)에서 링크에
  호버하면 손 커서, **일반 클릭**으로 바로 열기. 누를 때가 아닌 **뗄 때** 발사(`_pressLink` arm→release) +
  무선택·슬롭 이내 조건 — 링크 텍스트 드래그 선택은 그대로 가능. 편집 모드는 기존 Ctrl+클릭(Word 관례) 유지.
  데모 샘플(DemoContent)에 하이퍼링크 문단 추가.

> ~~**잔여 큰 항목**: 원본 대비 패리티 갭 분석 미실시~~ — **완료(2026-07-24~25)**: 갭 분석 + 트랙 1(원본→포트)
> + 트랙 2(포트→원본, 원본 저장소에서 수행) + 역방향 스윕까지 끝나 양방향 수렴 완료. 아래 해당 절 참조.
> **인터랙티브 검증 완료(2026-07-13, 사람 확인)**: P1(대형 문서 타이핑)·P2(이미지/표 문서 스크롤 + 객체 선택/
> 리사이즈/우클릭)·P3(드래그 선택), RTF 폰트 유지 붙여넣기, Ctrl+휠 줌, URL 자동링크, 링크 파란색, 상태바 통계
> 모두 정상.

> **인터랙티브 검증 완료(2026-07-13, 사람 확인)**: 셀 내 Enter→Backspace 병합, 한글 IME로 여러 문단 선택
> 덮어쓰기, 셀 안 Home/End, 표 열/행 드래그 리사이즈, 이미지 드롭 위치, 캐럿 어피니티(End/클릭/상하 이동) 모두 정상.

## 3차 전수 리뷰 후속 수정 (2026-07-16)
전 소스 재정독(3차)에서 나온 버그 7건 일괄 수정. 빌드 0/0, 테스트 **52/52**(신규 3).

- [x] **LoadJson 예외 계약**(`DocumentSerializer.ParseJson`): 손상 JSON에서 `JsonException`이 그대로
  전파되던 것(문서화는 "빈 문서 반환") → catch 후 null DTO(=빈 문서). .flow 경로는 원래 안전했고
  평문 문자열 경로(LoadJson/LoadJsonAsync)만 뚫려 있었음.
- [x] **HTML 붙여넣기: 블록 래퍼 없는 최상위 인라인 서식 소실**(`HtmlDocumentFormatter`):
  `WalkBlocks`가 bare `<span style>`/`<b>`(브라우저 소량 복사의 CF_HTML 형태)를 `ParseInlines`로 넘겨
  요소 **자신의** 태그/style이 무시되던 것 → 루프 본문을 `ParseInlineNode`(노드 1개 처리, 자기 서식
  적용 후 하강)로 추출해 그 경로로 태움.
- [x] **인라인 표 sig 누락 필드**(`RichEditor.ParagraphSig` → `MixTable`): sig가 RowHeights/병합
  span/셀 세로정렬/셀 내 비문단 블록을 미포함 → 행높이 드래그·셀 병합 후 호스트 문단의 캐시된
  레이아웃(스페이서 박스)·높이가 stale, 표가 예약 박스보다 커져 다음 줄과 겹침 → 전 필드 mix.
- [x] **Enter 분할/블록 삽입 tail 서식 승계**(`Paragraph.CloneFormat()` 신설): 분할 시 ListMarker(◦,
  "a)" 등 글리프 튐)·LineSpacing/LineHeight·MarginRight·IsQuote·여백이 소실되던 것 → 전 문단 서식
  승계. Enter의 HeadingLevel→0(제목 뒤 본문) 기존 의도는 유지. `InsertBlockAtCaret`/
  `InsertDocumentAtCaret`의 tail(같은 문단의 연속)도 CloneFormat 사용.
- [x] **SelectAll 이벤트 미발화**: `RaiseStatusChanged()` 추가 — Ctrl+A 후 SelectionChanged/툴바
  반영이 다음 무관 입력까지 밀리던 것(2026-07-13 FindNext 수정과 동일 부류).
- [x] **임의 줌 배율 콤보 공백**(`SyncPage`): Ctrl+휠이 만든 110%/121% 등 비프리셋 배율에서 줌
  콤보가 빈 값 → 동적 "N%" 항목을 만들어 선택(프리셋 복귀 시 제거).
- [x] **글자색 "자동(기본색)" 복귀**(`SetForeground(Color?)` + 팔레트에 AutoColor 버튼): 기존엔
  명시색만 지정 가능해 다크테마(TextForeground)에서 검정이 박히고 ClearFormatting 외 복귀 수단이
  없었음. 형광펜의 "형광 없음"과 대칭.
- 신규 테스트 3: 손상 JSON→빈 문서, bare 인라인 서식 보존(+bare `<b>`), CloneFormat 전 필드 승계.
- **1차 실기 검증 후속 수정 2건**:
  - ⚠ **Ctrl+휠 줌 크래시**(combase E_INVALIDARG, stowed 0xc000027b — 사용자 재현): 줌 콤보의 동적
    ComboBoxItem 방식(위 항목의 최초 구현)이 휠 노치마다 Items 추가/제거+선택 변경을 반복해 WinUI
    ComboBox가 사망 → **Items 무변경 `PlaceholderText` 방식으로 재구현**(SelectedIndex=-1 + "N%"
    표시). 보험으로 `OnRegionsInvalidated`에 stale region 가드 추가(줌/리사이즈 폭주 시 캔버스가
    줄어든 뒤 도착한 옛 region의 `CreateDrawingSession`이 E_INVALIDARG → skip; 방치 시 앱 즉사).
  - **리스트 마커 베이스라인 정렬**(사용자 리포트: 200% 줄간격에서 불릿이 글자보다 위에 뜸):
    마커를 줄 상단이 아니라 **그 줄 텍스트 베이스라인**에 정렬(`LineMetrics.Baseline` − 마커 자체
    baseline). 자연 간격에선 두 베이스라인이 일치해 기존과 동일, 커스텀 간격에서만 내려앉음.
> **인터랙티브 검증 완료(2026-07-16, 사람 확인)**: 인라인 표 행높이 드래그 리플로, ◦/200% 문단
> Enter 승계 + 불릿·글자 베이스라인 정렬, Ctrl+A 툴바 반영, Ctrl+휠 연속 줌(크래시 없음 + 콤보
> "N%" 표시), 글자색 팔레트 "자동(기본색)" 모두 정상.

### 성능 후속 4건 (2026-07-16, 같은 리뷰의 perf 항목)
빌드 0/0, 테스트 **53/53**(신규 1: RTF 이미지 hex 라운드트립).
- [x] **RTF 이미지 hex 단일 할당**(`RtfDocumentFormatter`): `WritePict`의 바이트당 `ToString("x2")`
  (1MB 그림 = 문자열 100만 개; 이미지 포함 **모든 복사**에서 실행) → `Convert.ToHexStringLower` 1회.
  파서 `HexToBytes`도 `Convert.FromHexString`으로(입력은 hex만 수집되므로 catch는 계약 유지용).
- [x] **붙여넣기 이중 클론 제거**(`InsertDocumentAtCaret`): 모든 호출처가 1회용 문서(신선한 파스
  또는 명시 Clone)를 넘기므로 내부의 전체 deep clone은 순수 중복 → **소유권 이전 계약**으로 변경
  (블록을 그대로 배선; 호출처 5곳 검증). 단일 문단 경로의 `InsertInlinesAtCaret`도 이동으로 통일
  (인라인 표 재복제 제거).
- [x] **GetStatus 키입력당 할당 제거**: `AllParagraphs()`(전 문서 List 구축) → `ParagraphsInBlocks`
  lazy 열거. 툴바 폰트 콤보도 `_fontReflected` 캐시로 키입력당 O(설치 폰트) 항목 스캔 skip
  (Build/PopulateFontList에서 리셋).
- [x] **ImageCache 콘텐츠 해시 공유**(Tier2, 로드맵 잔여 항목): 캐시 키를 배열 identity → **SHA256
  콘텐츠 해시**로. 같은 그림을 여러 번 붙여넣어도(배열 상이) 디코드 1회·GPU 비트맵 1개. 해시는
  배열당 1회만 계산(`ConditionalWeakTable` memoize — per-draw `Get`은 재해싱 없음), Invalidate/Prune의
  byte[] 키도 같은 키 공간으로 매핑. 이미지 반복 문서의 네이티브 메모리 실절감.
> **인터랙티브 검증 완료(2026-07-16, 사람 확인)**: 리치/이미지/표 붙여넣기 + 붙여넣기 언두(소유권
> 이전), 같은 이미지 다중 붙여넣기 렌더(해시 캐시), 이미지 포함 선택 복사 모두 정상.

## 기능 확장 8건 (2026-07-17, 3차 리뷰의 기능 제안 전부)
빌드 0/0, 테스트 **57/57**(신규 4: HTML/RTF 줄간격 라운드트립, alt JSON+HTML, RTF 레벨별 번호).

- [x] **① 셀 배경색 UI**(`RichEditor.ContextMenu.cs` `ShowCellBackgroundPalette`): 표 우클릭 서브메뉴
  "셀 배경색…" → 툴바 40색 팔레트(공유, `RichEditorToolbar.Palette` internal화) + "없음" 플라이아웃.
  셀 사각형 선택 시 전체, 아니면 현재 셀. 모델/직렬화는 원래 지원 — 편집 수단만 신설.
- [x] **② 찾기 전체 하이라이트 + n/m 카운터**: 에디터 `SetFindHighlight`/`ClearFindHighlight`/
  `GetFindMatchPosition` + 렌더 `DrawFindHighlights`(앰버 틴트, top-level·셀 문단 모두; 찾기 UI 열려
  있을 때만 스캔). FindBar는 타이핑 즉시 라이브 하이라이트 + "n/m" 라벨, 닫으면 해제.
- [x] **③ 레벨별 목록 번호**(`EnsureBlockLayout` + `RtfWriter.Build`): 단일 ordered 카운터 →
  ListLevel별 카운터 스택(HTML 중첩 `<ol>` 의미론). 하위 목록은 재진입 시 1부터, 상위는 자기 번호
  이어감, 불릿은 컨텍스트 유지, 비리스트 블록은 리셋. 기존엔 하위 목록이 부모 번호를 이어받았음.
- [x] **④ 줄간격 직렬화**: HTML `line-height`(%·px·무단위) 라운드트립(문단·리스트 항목),
  RTF `\slN\slmult1`(비례)/`\sl-N\slmult0`(절대) 라운드트립 + `\pard` 리셋. 기존엔 내보내기에서 전량 소실.
- [x] **⑤ 텍스트 드래그&드롭 이동**(`RichEditor.DragText.cs`): 선택 내부 프레스→드래그로 이동(Ctrl=
  복사), 회색 드롭 프리뷰 캐럿, 슬롭 미만이면 일반 클릭(캐럿 배치). 이동은 빈 마커 런(고유 서식 →
  Coalesce/Delete에서 생존)으로 삭제 후 드롭 위치 복원, 언두 1스텝. 셀 블록 선택은 제외, 멀티클릭과
  비충돌(트리플클릭 유지).
- [x] **⑥ 이미지 대체 텍스트**: 모델 `AltText`(ImageBlock/InlineImage, Clone 포함) + JSON `Alt`
  (null 생략 → 기존 포맷 불변) + HTML `alt` 라운드트립 + 이미지 우클릭 "대체 텍스트…" 다이얼로그.
- [x] **⑦ 접근성 지오메트리**(`RichEditorAutomationPeer`): `GetBoundingRectangles`(범위→물리 화면
  줄 rect, 256개 캡)·`RangeFromPoint`(화면점→오프셋) 구현. doc↔screen 변환을 IME `CaretScreenRect`와
  공용 헬퍼로 재구성(`DocPointToScreen`/`DocRectToScreen`/`ScreenPointToView`), 문단 원점은
  `CaretToDocPoint(0) − CaretInLayout(0)`으로 셀 문단까지 커버.
- [x] **⑧ 가로 캐럿 추적**(`ScrollCaretIntoView`): 줌/페이지 모드로 캔버스가 뷰포트보다 넓을 때
  캐럿을 가로로도 따라감(ScrollableWidth>0일 때만, 세로와 동일 마진).
- **1차 실기 검증 후속 2건 (2026-07-17)**:
  - **찾기 입력창 포커스**: Ctrl+F 직후 타이핑이 문서로 들어가던 것 — 바가 같은 틱에 막 Visible이
    되어 WinUI가 `Focus()`를 조용히 무시(레이아웃 전) → `DispatcherQueue.TryEnqueue`로 지연 포커스.
  - **목록 제거**(`RemoveList()` 공개 API): 글머리표/문단 번호 속성(마커 스타일·중첩 레벨 포함)을
    명시적으로 제거. 셀 블록 선택에도 적용. (토글은 캐럿 문단과 같은 종류일 때만 꺼져 발견성이 낮았음.)
    사용자 피드백으로 UI 재배치: 툴바 리스트 ▾ 드롭다운과 컨텍스트 메뉴 글머리표/번호 모양
    서브메뉴의 **첫 항목 "없음"**(HWP/Word 스타일 피커 관례) — 하단 "목록 제거"보다 발견성 우선.
> **인터랙티브 검증(2026-07-17, 사람 확인)**: 찾기 입력창 포커스, 목록 제거("없음" 재배치 후) 정상.
> 나머지(셀 배경색 팔레트, 찾기 하이라이트+카운터, 중첩 번호 목록, 줄간격 내보내기 라운드트립,
> 텍스트 드래그 이동/Ctrl 복사, 이미지 alt 저장·재로드, 200% 줌 가로 캐럿 추적)는 사용 중 확인 예정.

- [x] **툴바 Export에 PDF 추가**(2026-07-17): 내장 Export의 확장자 선택에 .pdf — 컨트롤의 `SavePdf`
  엔진을 툴바가 배선(그동안 데모만 자체 버튼으로 연결). PDF는 재로드 불가한 출력 전용이라
  **dirty 플래그(`MarkSaved`)는 문서 포맷(.json/.flow/.html/.rtf)에서만 해제**하도록 분기.
  ViewDemoPage의 중복 크롬 줄(페이지 토글·PDF 저장 버튼) 제거 — 툴바 용지 콤보/Export가 대체,
  인쇄 실패 폴백(`SavePdfFallbackAsync`)만 잔류.
- [x] **툴바 시각 정돈**(2026-07-17, 사용자 리포트 "들쭉날쭉"): ① `ToolbarWrapPanel.Arrange`가 줄
  안에서 자식을 **세로 중앙 정렬**(기존 top-정렬이 높이 차이를 그대로 노출 — 최대 원인) ② 전 컨트롤
  **높이 32px 통일**(버튼·토글·색버튼·리스트박스·줄간격박스 = WinUI 콤보 기본 높이), 아이콘 버튼
  최소폭 36px ③ 텍스트 폴백 글리프 14px 통일, 구분선 20px 고정, 🔍 이모지 → Segoe Fluent Zoom
  (0xE71E) FontIcon.
- [x] **툴바 그룹 순서 원본 정렬 + 아이콘 2차 통일**(2026-07-17): ① Build 순서를 원본 툴바와 동일하게
  재배열 — 실행취소·재실행 → **B I U S → 글자색·형광·페인터·서식지우기 → 글꼴·크기** → 본문·정렬 →
  목록·들여쓰기·줄간격 → 표·이미지·구분선 → 페이지/줌 → 파일 (기존엔 글꼴·크기가 B I U S 앞).
  ② "▾" 텍스트 캐럿 3곳 → 10px ChevronDown(0xE70D) FontIcon, 구분선 삽입 버튼 → 0xE738 가로 바
  FontIcon, 형광펜 버튼 얼굴 → Highlight(0xE7E6) FontIcon 14px(✎ 텍스트가 유독 작아 보이던 것).
  ③ **글자형 글리프 시각 크기 보정**(`ToolbarIcons.SizeFor`): B/I/U/S(+글자 서식 계열)는 em을 꽉
  채워 그려져 같은 FontSize에서 사물형 아이콘(저장 등)보다 커 보임 → 해당 슬롯만 16→13px.
  ④ **폭·간격 통일**: 아이콘 버튼 고정 Width(내용 편차 제거), 콤보·리스트박스·줄간격 박스의 개별
  Margin 전부 제거 — 간격은 패널 `HorizontalSpacing` 단일 소스(그룹 사이만 구분선 마진 +2).
- [x] **툴바 미세 조정 3차**(2026-07-17, PrintWindow 캡처로 실측 확인): 콤보 콘텐츠 FontSize 12
  고정(글꼴 콤보가 자기 서체로 커 보이던 것), 사물형 아이콘 16→15/글자형 13, **아이콘 버튼 폭
  36→30→26**(30px에서도 15px 글리프 주위 여백이 커 인접 아이콘 간격이 넓어 보임 — 특히 표↔이미지·
  들여쓰기), 텍스트 폴백 Content를 `AsElement`(15px·`TextLineBounds.Tight`·중앙)로 감싸 FontIcon과
  수직·크기 정렬(표 ▦ 원시 문자열이 낮게·넓게 앉던 것).
  **최종 치수**: 컨트롤 높이 **28**(버튼·토글·색버튼·리스트/줄간격 박스 + 콤보), 아이콘 버튼 폭 26,
  패널 간격 4(그룹 구분선 +2), 콤보 12pt·아이콘 15/13pt. 콤보는 기본 스타일의 `MinHeight`
  (TextControlThemeMinHeight=32)가 Height를 도로 늘리므로 **MinHeight도 함께 28**로 내려야 함.
  > **캡처 검증 방법(재사용)**: unpackaged 데모는 computer-use가 못 잡으므로 `FindWindow` +
  > `PrintWindow(hwnd, dc, 2 /*PW_RENDERFULLCONTENT*/)`로 창을 비트맵에 렌더 → 크롭/확대해 확인.

## 4차 전수 리뷰 (2026-07-23) — 진행 중
1~3차가 커버한 범위를 확인한 뒤 재정독. **아직 완주하지 못했고**, 약 4,000줄이 미정독으로 남아 있다.
빌드 0/0, 테스트 57/57.

**정독 완료**: `RichEditor.Input.cs`(1930 전체), `TextRange.cs`, `UndoManager.cs`, `TableCell.cs`,
`RichEditor.cs` 핵심부, `Clipboard.cs` 복사/붙여넣기, `Rendering.cs`, `Pagination.cs`, `Tables.cs`(1–450),
`TableBlock.cs`, `Ime.cs` 합성 경로, `Status.cs`, `FindReplace.cs`, RTF 파서, HTML 포매터 주요부.

**정독 추가분(2차 라운드)**: `Formatting.cs`(463, 2건 발견), `BlockSelection.cs`(292, 이슈 없음),
`TableResize.cs`(247, 1건 발견), `ContextMenu.cs`(568, 이슈 없음 — 선언적 메뉴 구성).

**여전히 미정독(~3,400줄)**: `RichEditorToolbar.cs`(853)+`PageFile`(277),
`RichEditorLocalization.cs`(353), `AutomationPeer.cs`(309), Tables·RTF-writer·DocumentSerializer 잔여분,
HTML 포매터 1–240·680–893. → 배선/문자열 테이블 위주라 수확 기대는 낮다.

### 수정 완료 (3건 + UX 1건, CHANGELOG 참조)
- [x] **IME 합성이 `AfterEdit` 우회** — 셀 안 한글 입력 시 행 높이 미갱신 + 캐럿 스크롤 없음 +
  `TextChanged` 지연. `ReplaceNext`/`ReplaceAll`도 같은 원인의 형제 경로였다.
  **핵심 계약**: 표 행높이 캐시 `_tableRowHeights`를 버리는 경로는 `AfterEdit()`뿐이며
  `RelayoutToViewport()`는 이를 건드리지 않는다 — `AfterEdit`을 우회하는 새 편집 경로를 만들 때 주의.
- [x] **`CreateLayout`의 `CanvasTextFormat` 미해제** — 최다 호출 경로의 네이티브 누수.
- [x] **`FindCell` O(문서) → 부모 체인** + 렌더 핫패스용 `CellTableOf`(O(1)).
- [x] **찾기 바 `▸`/`▾` 바꾸기 전환 셰브런**(사용자 요청).
> **인터랙티브 검증 완료(2026-07-23, 사람 확인)**: 셀 안 한글 입력 행 성장, 셀 안 찾아 바꾸기 행 성장,
> 한글 입력 중 캐럿 스크롤, 셀 드래그 선택, 중첩/인라인 표 캐럿·Tab·Home/End, 셰브런 동작 모두 정상.

### 수정 완료 (2차 라운드 — 정독 진행분 + 실기 리포트)
- [x] **선택이 표를 가로지를 때 행높이 stale**: `AfterFormat`이 캐럿 조상 표만 무효화해, 표 위→아래
  드래그 선택에 서식을 적용하면(캐럿이 표 밖) 그 표의 행 높이가 옛 서식 기준으로 남았다.
- [x] **`SplitByNewlines` 문단 서식 소실**: 서식을 5개 필드만 수기 복사 → `CloneFormat()`으로 교체.
- [x] **리사이즈 핸들 클릭만으로 문서가 "수정됨"**: press 시점 `PushUndo` → 첫 이동으로 지연
  (`PushDragUndoOnce`). 드래그 없는 클릭이 문서를 복제하고 `IsModified`를 뒤집던 것.
- [x] **언두 예산이 인라인 표 미계수** / **HTML `font-weight` 오탐** / **RTF 셀 그림 탈출** /
  **인라인 표 셀 미정규화** / **동기 `ParseHtml`의 UI 블로킹**(⚠️ 공개 API 동작 변경).
- [x] **↑/↓가 표를 건너뛰던 문제**(실기 리포트, 원인 4겹) + **Shift+Enter 캐럿 위치** — 상세는
  CHANGELOG 참조. **핵심 계약**: 인접 형제 표 진입은 포인트 히트보다 **먼저** 평가해야 한다
  (`HitTestBlockList`는 실패 시 "셀의 마지막 문단 끝"을 주는데 이것이 유효한 결과처럼 보인다).
  중첩 표는 `_tableRects`/`_inlineTableRects` 어디에도 없으므로 기하가 필요하면 `_tableOrigins`를 쓸 것.
> **인터랙티브 검증 완료(2026-07-23, 사람 확인)**: 최상위/중첩 표 ↑↓ 진입·탈출, 진입 시 열 보존,
> Shift+Enter 캐럿, 셀 안 한글 입력 행 성장, 셀 드래그 선택, 찾기 바 셰브런 모두 정상.

### 표 셀 목록·붙여넣기·Ctrl+A (2026-07-24, 실기 리포트 후속)
- [x] **셀 안 목록 마커가 렌더링되지 않던 문제**: `DrawListMarkers` 호출부가 최상위 경로뿐이었다.
  `DrawCellBlockList`에 마커 그리기 + 셀 단위 번호를 추가하고, 마커 거터를 렌더·히트테스트·캐럿·측정
  네 walk에 동일 적용하는 `CellParaLeft`를 도입. **핵심 계약**: 셀 문단의 좌측 인셋을 바꾸면 네 walk를
  전부 맞춰야 한다(규칙 #1).
- [x] **셀 안 툴바 목록 토글 무산**: `SetListType`이 캐럿-단독-셀에서 `SplitByNewlines`(doc.Blocks 전용)를
  타 no-op였다 → 셀 문단 제자리 토글.
- [x] **여러 문단 셀 붙여넣기가 평문으로 납작해짐**: `InsertDocumentAtCaret`이 셀 캐럿에서 `PlainTextOf`
  폴백. 컨테이너를 규칙 #3대로 일반화(`MergeContainerOf`). 빈 문단 승계는 `Paragraph.CopyFormatFrom`으로
  (CloneFormat/Clone과 필드 목록 통일).
- [x] **Ctrl+A 단계 선택**(HWP/Excel): 셀 → (중첩 타고 오르는) 표 → 문서.
> **인터랙티브 검증 완료(2026-07-24, 사람 확인)**: 셀 안 목록 마커 + 클릭/캐럿 정합, 툴바 목록 토글,
> 빈 문단 서식 승계, 표 밖/셀/중첩 표 Ctrl+A 단계 선택 모두 정상.

### 미수정 (4차에서 확인된 잔여 결함 — 낮음만 남음)
- [x] **`DrawInlineObjects`만 `GetCharacterRegions` 가드 없음** — `e1b00db`에서 try/catch로 감쌈.
- [x] `EvictLayouts`가 사용 중 레이아웃 dispose 가능 — `e1b00db`에서 `_layoutPinDepth` 핀 카운터로
  walk 중 eviction 유예(`HitInlineTable`/`CaretInInlineTable`/`DrawInlineObjects`에 `LayoutPin`).
- [x] 죽은 `_pressLink.uri` — `e1b00db`에서 `OpenUriAsync(pl.uri)` 오버로드로 press 시점 캡처 URI 사용.
- [x] `TextRange`의 `TopLevelBlockOf`·`RemoveParagraphFromDocument`가 중첩·인라인 표 미재귀 —
  **2026-07-25 수정**(`BlockHolds` 재귀 판정). ⚠️ 4차·6차가 두 번 "호출부(`Delete`)가 셀 엔드포인트를
  감지하므로 무해"로 판정했으나 **틀렸다**: 그 가드는 병합 분기만 막고, 그 앞의 "선택이 가로지른
  최상위 블록 제거" 구간은 `si`/`ei == -1`로 통째로 건너뛰고 있었다. 같은 함수의 다른 분기를 보고
  안전하다고 결론 낸 사례 — 무해 판정은 반증 테스트로 확인할 것.

## 5차 전수 리뷰 (2026-07-24) — 완료
4차의 미정독 잔여분(~3,400줄)을 전량 정독하고 전체를 재스윕. 빌드 그린, 테스트 **67/67**.

**정독 완료**: `RichEditorToolbar.cs`(853)+`PageFile`(277), `RichEditorAutomationPeer.cs`(309),
`HtmlDocumentFormatter.cs`(896 전체), `RtfDocumentFormatter.cs`(976 전체), `DocumentSerializer.cs`(551 전체),
`RichEditor.Tables.cs`(450–681 잔여), `RichEditorLocalization.cs` 스윕.

**결과: 새 결함 0건.** 위젯 배선·이벤트 짝맞춤·Clamp/TryParse 폴백·UIA 범위 재산정(offset 재fetch로 stale
graceful)·RTF 병합셀/코드페이지/필드 파싱·HTML bare-inline/pre/원격이미지 게이트·직렬화 라운드트립 모두 정상.
- 확인된 **무해한 코드 스멜 1건**(수정 불요): `RichEditorToolbar.TryParseHex`의 `v >> (s.Length == 8 ? 16 : 16)`
  삼항이 양쪽 동일(6자리 `RRGGBB`·8자리 `AARRGGBB` 모두 r=비트16이라 결과는 정답).
- 4차 "미수정" 3건은 이미 마지막 커밋 `e1b00db`에서 처리됨을 확인(위 체크박스 반영). 로드맵만 stale였음.

## 파리티 갭 분석 + 수렴 (2026-07-24)
원본 `PublicAPI.Shipped.txt`(499줄) + README 기능 셋을 포트 전체 공개 표면과 대조. **기능 레벨 갭 0건**
(README 전 항목 존재), 포트가 순 신규 API에서 오히려 앞섬. 남은 차이는 공개 API 이름/토글 수준.
방향 결정: **원본은 살아있는 상류** → 양방향·선별 수렴.

### 트랙 1 — 원본 → 포트 (드롭인 소스 호환) — ✅ 완료
`RichEditor.Compat.cs` 신설 + `RichEditorView` 2건. 빌드 라이브러리/데모/테스트 **0/0**.
**실기 검증 완료(2026-07-25, 사람 확인)** — 데모 View 페이지 상단 compat 스트립에서 8개 멤버 전부 호출 확인.
- 원본 이름 별칭(`[EditorBrowsable(Never)]`로 IntelliSense 비오염): `SetFontFamily`→`SetRunFontFamily`,
  `InsertImageBytes`→`InsertImageBlock`, `PasteFromClipboardAsync`→`PasteAsync`.
- 공개 래퍼: `FocusDocumentEnd()`(캔버스 포커스+`GoToDocEdge(end)`), `InsertInlineTable(r,c)`(인라인 삽입 패턴
  네이티브 구현 — `SplitInlinesAt`+`InlineTable`, 변환 우회 아님), `InsertImageFromFileAsync(nint hwnd)`
  (unpackaged 피커 HWND interop 편의 오버로드).
- `RichEditorView.ShowStatusBar`(상태바 토글, 원본 유일 실 갭 해소), `RichEditorView.ZoomFactor`
  (→`Editor.Zoom`/`SetZoom` 프록시 — 줌은 에디터 레벨 유지, 원본 표면만 복원).
- **제외**(원본 타입 종속으로 소스 별칭 불가): `InsertImage(Avalonia.Bitmap)` — 플랫폼 타입 상이라 별칭 무의미.

### 트랙 2 — 포트 → 원본 (플랫폼-무관 개선 역이식) — ✅ 완료 (2026-07-25, 원본 저장소에서 수행)
대상 5건 전부 원본 `AvaloniaRichEditor`에 착륙한 것을 소스로 확인:
`IsModified`/`MarkSaved`/`IsModifiedChanged`(`RichEditor.cs`), `AutoLinkOnType`(`RichEditor.cs`),
찾기 하이라이트+n/m(`SetFindHighlight`/`ClearFindHighlight`/`GetFindMatchPosition` — `RichEditor.FindReplace.cs`),
`RemoveList`(`RichEditor.Formatting.cs`), `AllowRemoteImagesOnPaste`(`RichEditor.Modes.cs`, StyledProperty).
원본은 0.9.0 이후 `f5e647e`(PR #6 winui-parity-backport) → `924d366` → `86427cf` → `bcc12e4`로 진행했고,
5건 외에 **동기 `ParseHtml`의 네트워크 I/O 제거**(포트 4차 변경)·**셀 목록 마커**·**Ctrl+A 단계 선택**까지
함께 가져갔다. **제외**(원본에 이미 존재): `InsertInlineImage`·`SetHyperlink`.
**역이식 금지(유지)**: 줌 아키텍처(원본은 View 줌으로 충분)·이미지 콜백(WinUI HWND 제약 산물)·
Win2D 전용(`CanvasBackground`/`Dispose`).

### 역방향 스윕 (2026-07-25) — 원본 감사 결과를 포트에 대조, 완료
원본의 `924d366`(full source audit 결함 5건)·`86427cf`(backport 결함 7건)·`bcc12e4`를 포트 대응 코드와
1:1 대조. **포트에 남아 있던 결함 4건 수정**, 8건은 포트가 이미 가지고 있음을 확인.

- [x] **찾기 하이라이트가 현재 매치를 흐림**(`DrawFindHighlights`): 앰버 틴트를 **모든** 매치에 칠하고
  그 위에 반투명 선택 파랑이 얹혀, 캐럿이 어느 매치에 있는지 구분이 안 됐다. 선택이 곧 매치인 경우
  그 오프셋만 틴트에서 제외한다(브라우저/VS Code 방식, `GetFindMatchPosition`과 동일한 판정).
- [x] **한 셀 안에서 여러 문단을 선택하고 목록 토글 시 캐럿 문단만 적용**(`SetListType`): 같은 셀 안의
  선택은 `CellBlockSelection`이 아니라(양 끝이 같은 셀) 캐럿 문단만 건드리는 분기로 빠졌다. 셀 분기를
  `SelectedParagraphs()` 기반으로 통합 — 사각 셀 선택·셀 내 다중 문단·무선택을 한 경로로 처리.
- [x] **`LoadHtmlAsync`가 `AllowRemoteImagesOnPaste`를 무시**(`RichEditor.DocumentApi.cs`): 3번째 인자를
  안 넘겨 기본값 `true`가 먹었다. 프라이버시 목적으로 끈 호스트도 `LoadHtmlAsync`에서는 원격 이미지를
  **실제로 다운로드**했다(추적 픽셀). `LoadHtml`/`InsertHtml`도 일관성을 위해 함께 연결 — 동기 파서는
  애초에 네트워크를 안 타므로 그 둘은 실질 영향 없음. 속성 문서도 "paste 전용 아님"으로 정정.
- [x] **블록 오브젝트 선택 중 Ctrl+Shift+X가 잘라내기로 먹힘**: 블록 선택 분기의 Ctrl+C/Ctrl+X가 shift를
  배제하지 않아 취소선 단축키를 삼켰다. `!shift` 추가(원본이 평문 잘라내기 분기에서 맞은 것과 동종).

**포트가 이미 가지고 있어 해당 없음(8건)**: `MergeCells` 다중 블록 일반화(원본만 `.Para` 시절이었음) ·
`TextPointer.CompareTo` 재귀 · Enter/붙여넣기/목록 변환의 문단 서식 승계(`CloneFormat`/`CopyFormatFrom`) ·
셀 목록 마커 · 리사이즈 핸들 no-op 언두 · HTML `font-weight` 오탐 · RTF 셀 그림 탈출 ·
인라인 표 셀 정규화. 중첩/인라인 표의 셀 블록 선택 틴트도 `DrawNestedTable`이 `_renderCellSel`을 보므로 정상.

> **자동 검증 없음**: 4건 모두 렌더 패스 또는 컨트롤 레벨(DP 정적 생성자가 WinUI 런타임을 요구)이라
> 헤드리스 테스트가 불가능하다.
> **실기 검증 완료(2026-07-25, 사람 확인)**: 찾기 하이라이트에서 현재 매치만 파랑, 셀 내 다중 문단
> 목록 토글 전체 적용.

### 목록 토글 완결 + "없음" 중복 제거 (2026-07-25, 사용자 요청)
"툴바 글머리표/번호 ▾의 '없음'은 없어도 될 것 같다"에서 출발. 그냥 빼면 중첩 목록 되돌리기가 우클릭
메뉴에만 남으므로, 토글을 온전하게 만든 뒤 중복을 걷어냈다.
- [x] **토글-오프가 목록 상태를 절반만 지우던 결함**: 끄는 경로 3곳이 `ListType`만 지웠는데
  `ParaLeft`는 `ListLevel * 20`을 **ListType과 무관하게** 더한다 → 중첩 목록을 끄면 마커 없이
  레벨×20px 들여쓰기가 남았다. 새 `ClearList(Paragraph)`(`ListType`+`ListMarker`+`ListLevel`)를
  `RemoveList`와 토글-오프 3경로가 공유. **핵심 계약**: 목록을 끄는 새 경로는 반드시 `ClearList`를
  거칠 것 — `ListType`만 지우면 유령 들여쓰기가 남는다.
- [x] 툴바 ▾ 드롭다운에서 "없음" 제거(스타일 피커는 스타일만), 우클릭 메뉴의 `RemoveList` 3중 노출을
  1개("목록 제거")로, 로컬라이제이션 키 `ListNone` 제거.
> **자동 검증 없음**(컨트롤 레벨). 실기 확인 필요: 중첩 글머리표(Tab으로 레벨↑)를 만든 뒤 툴바
> 아이콘으로 끄면 **들여쓰기까지 원래대로** 돌아오는지, ▾에 "없음"이 사라졌는지.

### 오탐으로 배제 (재조사 방지 — 5차에서 다시 파지 말 것)
붙여넣기 이미지 분기의 `AfterEdit` 누락(내부 호출됨) · 이미지 붙여넣기 `CaretCanHostBlock` 조기 반환
(부모가 FlowDocument/TableCell이라 도달 불가) · `RenderPageToTarget` 미해제(소유권 이전) ·
`Clipboard.cs` 스트림 미해제(DataPackage가 소유) · `TableCell` 문단 불변식(3중 방어) ·
`ComputePageBreaks` vs 블록맵 전진량(동일) · 열 리사이즈 행높이 stale(`InvalidateTableMeasure` 호출) ·
`TableBlock.Clone()`의 `RowHeights.Clear()` 누락(생성자가 시딩하지 않으므로 정상) ·
RTF 코드페이지(`CodePagesEncodingProvider` 등록됨) · `DrawCellBlockList` 전진량(동일) ·
HTML 파서 정적 상태 누수(`[ThreadStatic]`+`finally`) · IME 중 `IsModified` 미발화(즉시 발화됨) ·
`ParseList` 중첩 리스트 이중 파싱(`ul`/`ol`은 인라인 경로에서 skip).

## 6차 전수 리뷰 (2026-07-25) — 완료
전 소스 재정독 + 미커밋 신규 코드(`RichEditor.Compat.cs`, `RichEditorView` 트랙1 변경분) 검토.
빌드 0/0, 테스트 **71/71**(신규 4). 새 결함 **6건**(정독 4 + HWP 실기 리포트 2) — 상세는 CHANGELOG
"6차 전수 리뷰" 절.

### HWP 붙여넣기 실기 리포트 후속 2건 (RTF writer 상호운용)
- [x] **표가 평문으로 풀림**: `\trowd`/`\cellx`/`\cell`/`\row`는 다 있었지만 **행 정의를 한 번만**
  방출했다. HWP처럼 엄격한 리더는 `\row` 시점에 행 정의가 살아 있어야 한다(Word는 셀 앞·`\row` 앞
  두 번 쓴다) → `BuildRowDefinition`으로 두 번 방출 + `\trgaph108\trleft0`·`\itap1`·표 뒤 `\pard\plain`.
- [x] **오른쪽 정렬이 뒤 문단으로 샘**: HWP가 `\pard`를 정렬 리셋으로 취급하지 않는다 →
  왼쪽도 `\ql`로 **모든 문단이 정렬을 명시**.
> **핵심 계약**: RTF writer의 대상은 스펙이 아니라 **실제 리더(HWP/Word)** 다. 스펙상 생략 가능한
> 것도 Word가 항상 쓰는 형태면 그대로 따라갈 것 — 리더 기본값에 기대지 말 것.
> 진단 방법(재사용): 헤드리스 테스트에서 `HtmlDocumentFormatter.ParseHtml(DemoContent.SampleHtml)` →
> 블록 구조 덤프 + `RtfDocumentFormatter.Write` 출력을 파일로 뽑아 실제 RTF를 눈으로 볼 것.
> 스크린샷만 보고 모델을 추측하면 틀린다(이번에도 인라인 표로 오진했다 — 실제로는 최상위 `TableBlock`).

- [x] **RTF 내보내기가 인라인 표("글자처럼 취급")를 통째로 버림** (유일한 실제 데이터 손실,
  사용자 실기 확정). HTML·JSON은 처리하는데 RTF writer만 `InlineTable` 분기가 없었다. 모든 복사가
  RTF를 싣고 Word/HWP가 RTF를 우선하므로 붙여넣기에서 표가 사라졌다. **최상위 문단**은 호스트
  문단을 표 앞뒤로 쪼개고 **진짜 `\trowd` 행**을 방출(다시 읽으면 블록 표), **셀 안**은 subset 밖이라
  텍스트 평탄화 유지.
  **핵심 계약**: 인라인 오브젝트(`InlineImage`/`InlineTable`)를 소비하는 곳은 **네 포매터 모두**
  (HTML/RTF/JSON + 클립보드) 분기를 갖춰야 한다. RTF 파서는 `InlineTable`을 만들지 않으므로
  라운드트립 테스트로는 절대 안 걸린다 — 단방향 writer는 별도 테스트가 필요하다.
  **교훈**: "내용은 살리고 구조는 버린다"(평탄화)는 사용자에겐 **손실과 구분되지 않는다**.
  표는 표로 나가야 한다 — 포맷이 그대로 표현 못 하면 주변을 쪼개서라도.
- [x] **IME `_imeRangeDelta`를 `FormatUpdating`/`SelectionUpdating`이 미적용** → 문단 걸친 선택 위 조합
  시작 시 조합 밑줄이 어긋남. **핵심 계약**: `_imeRangeDelta`가 살아 있는 동안 IME에서 들어오는
  **모든** 범위는 같은 시프트를 받아야 한다(현재 `TextUpdating`/`FormatUpdating`/`SelectionUpdating` 3곳).
- [x] **`RunNormalizer.Compact`가 인라인 표 셀 미재귀** — 4차의 `UndoManager.EstimateBytes`와 같은 사각지대.
- [x] **읽기 전용에서 표 블록 선택·이동 커서가 열려 있음** — 다른 표 상호작용 3곳과 가드 일치화.

### 6차 후속 기능 1건 (2026-07-25, 사용자 요청)
- [x] **읽기 전용 뷰어 캐럿 옵트인** `ShowCaretWhenReadOnly`(기본 off, `RichEditorView`에도 포워딩).
  읽기 전용에서도 키보드 탐색이 전부 동작하는데 위치를 볼 수 없다는 지적에서 나왔다.
  **설계 근거**: 기본 off — 캐럿은 "입력 가능" 어포던스이고 브라우저·PDF 뷰어 관례가 그렇다(이 컨트롤은
  이미 읽기 전용 링크를 브라우저 관례로 맞춰 놨다). **깜빡이지 않음** — 정적=위치표시, 깜빡임=편집가능.
  `RestartBlink`가 읽기 전용에선 타이머를 안 돌린다(캐럿을 숨길 때도 초당 2회 무효화하던 낭비 제거).
  `OnReadOnlyChanged`의 `StopBlink()`가 `_caretOn`을 영구히 꺼 캐럿이 다시 켜질 수 없던 것도 함께 수정.
  데모 "읽기 전용" 페이지에서 켜 둠.

### 무해 4건 정리 (2026-07-25, 사용자 요청) — 완료
6차에서 "확인만 하고 수정하지 않음"으로 남겼던 것들. 하나는 무해가 아니었다.

- [x] **`TextRange.TopLevelBlockOf`/`RemoveParagraphFromDocument` 미재귀** — *무해가 아니었다.*
  둘 다 정확히 한 단계(최상위 표의 셀)만 봐서, **중첩/인라인 표 안의 문단은 "이 문서에 없음"으로 읽혔다.**
  그 결과 `Delete()`가 선택이 가로지른 최상위 블록들을 지우지 않고 남겼다(중첩 셀에서 시작해 뒤쪽
  문단까지 끄는 선택에서 중간 문단이 살아남음). 공용 재귀 판정 `BlockHolds`를 도입해 임의 깊이 셀 +
  인라인 표까지 훑는다(`CollectParagraphs`와 같은 논리 셀 순회). **회귀 테스트 추가** — 수정 전 FAIL을
  확인했다. 4차·6차 두 번 "호출부가 막고 있어 무해"로 판정했던 건이라, 그 판정 근거(`Delete`의 셀
  엔드포인트 가드)가 **다른 분기**를 막을 뿐 이 경로는 막지 않았음을 놓쳤다.
- [x] `ImageCache.Clear()` 삭제(사문화). 문서 교체는 의도적으로 `Prune(liveKeys)`를 쓴다 — undo 스냅샷이
  공유하는 비트맵을 살려두기 위해서다. 필요하면 빈 집합 `Prune`이 곧 `Clear`라고 주석에 남겼다.
- [x] `RichEditorToolbar`가 `Target.StatusChanged`를 `Unloaded`에서 해제하도록(+`Loaded`에서 재구독,
  `-=` 후 `+=`로 멱등). 에디터가 핸들러를 쥐고 있어 툴바만 분리하면 툴바 전체가 도달 가능하게 남았다.
- [x] `OnPaperChanged`의 `SyncPage()`를 `_suppress`로 감쌈(SelectionChanged 핸들러에서 호출되므로
  suppress가 걸려 있지 않은 상태였다). `Sync()`가 하는 것과 동일하게 맞췄다.

> **실기 검증 완료(2026-07-25, 사람 확인)**: 블록 표·인라인 표 모두 HWP에 격자로 붙고 정렬 정상.
>
> **실기 미검증 + 검증 방법**:
> - **IME 조합 밑줄**: **정방향(아래로) 드래그만 재현된다.** 델타는 "IME에 보고된 캐럿"과 "선택 삭제 후
>   실제 캐럿"의 차이인데, 역방향 드래그는 캐럿이 이미 병합 지점이라 델타가 0이다. 긴 문단의 **오른쪽
>   깊은 지점**(예: 20번째 글자)에서 시작해 **아래 문단 앞쪽**(2~3번째)까지 선택 → 한글 자모 입력 →
>   조합 중인 글자 바로 밑에 밑줄이 있으면 정상(수정 전엔 ~17글자 왼쪽에 그려졌다).
> - ~~**뷰어 표 테두리**~~ — **검증 완료(사람 확인)**. 확인 방법 기록: 읽기 전용은 기본적으로 캐럿을
>   안 그리므로(`ShowCaretWhenReadOnly` off) "캐럿이 놓이는지"로는 확인할 수 없다. 표 좌/상단 테두리에서
>   ① 호버 시 이동(✥) 커서가 뜨지 않고 I-beam 유지 ② 클릭해도 파란 선택 테두리가 안 생김
>   ③ 드래그하면 텍스트 선택 하이라이트가 정상 — 이 셋으로 확인한다.
> - ~~**읽기 전용 캐럿**(신규)~~ — **검증 완료(2026-07-25, 사람 확인)**: 데모 "읽기 전용" 페이지에서
>   캐럿 표시·비깜빡임 정상.
> - ~~**파리티 트랙1 API**~~ — **검증 완료(2026-07-25, 사람 확인)**. 데모 View 페이지 상단의 compat
>   스트립(`SetFontFamily`·`InsertImageBytes`·`PasteFromClipboardAsync`·`FocusDocumentEnd`·
>   `InsertInlineTable`·`InsertImageFromFileAsync`·`ShowStatusBar`·`ZoomFactor`)에서 8개 멤버 전부 통과.
>   스트립은 상시 유지 — 앞으로 compat 표면이 늘면 여기에 버튼을 더한다.

> **데모 GUI 검증 워크플로(재사용)**: `--page=control|readonly|toolbar|view` 인자로 시작 페이지를 지정한 뒤
> `PrintWindow`로 캡처한다. 캡처는 열려 있는 페이지만 보여주므로 이 인자가 없으면 첫 페이지밖에 못 본다.
> ⚠ 산출물 경로 함정: 데모 exe는 **`bin\x64\Debug\...`**에 나온다. `bin\Debug\...`에도 옛 exe가 남아 있어
> `Get-ChildItem -Recurse | Select -First 1`로 잡으면 어제 빌드를 띄운다(테스트 DLL 함정과 같은 부류).

> **오진 기록(재발 방지)**: 데모의 h2 "표"가 표 왼쪽 아래에 겹쳐 보인 것은 **버그가 아니라** 사용자가
> 그 표를 "글자처럼 취급"으로 바꾼 상태였기 때문이다(인라인 오브젝트가 든 줄은 줄 높이가 오브젝트
> 높이가 되고 텍스트는 베이스라인 = 아래쪽에 앉는다 — 인라인 이미지와 동일). 이때 내가 뜬 모델 덤프는
> `ParseHtml` 직후의 **원본**(블록 표)이라 화면 상태와 달랐다. **스크린샷과 덤프가 같은 문서 상태인지
> 먼저 확인할 것.**

## 7차 전수 리뷰 (2026-07-25) — 완료
6차 이후 이 세션에서만 소스 24개 파일 722줄이 바뀌었으므로, **자기 변경분 감사**를 1순위로 두고
(새로 넣은 결함이 가장 위험하다) 그동안 한 번도 열지 않은 파일을 이어서 정독했다.
빌드 0/0, 테스트 **74/74**(신규 1). 새 결함 **1건**.

- [x] **인라인 표 앞에 빈 문단이 새던 문제**(`RtfWriter.WriteParagraph`, 6차의 인라인 표 승격이 넣은 결함):
  호스트 문단을 표 앞뒤로 쪼갤 때 `\par`를 **무조건** 먼저 방출했다. 표가 문단의 **첫 내용**일 때 —
  즉 "글자처럼 취급"의 통상적 형태(문단이 표 하나만 담음) — 그 `\par`가 빈 문단을 닫아 Word/HWP에서
  표 위에 빈 줄이 생겼다. 내용이 실제로 쓰였을 때만 닫도록 `wrote` 플래그 도입. 표 **뒤**의 빈 문단은
  RTF가 요구하므로 그대로 둔다. 회귀 테스트 추가 — 수정 전 FAIL 확인.

**정독/검증 완료, 이상 없음**: 이번 세션 변경분 전체(`RichEditor.Formatting`의 `ClearList` 통합 3경로 ·
`TextRange.BlockHolds` 재귀 · RTF 행 정의 2회 방출과 파서 재진입 · `DrawFindHighlights`의 현재 매치 제외 ·
`ShowCaretWhenReadOnly`/`RestartBlink`/`OnReadOnlyChanged` · 툴바 Hook/Unhook 멱등성 · 데모 `--page`),
그리고 `TableBlock`(구조 편집·병합·Extract·Clone 전부, 5차의 `RowHeights.Clear()` 판정 재확인),
`DocumentSerializer` DTO↔모델 양방향, `ImageInfo`/`ImageEncoder`/`DocumentPackage`/`InlineObjects`/
`RoundTripHarness`.

### 오탐/무해로 확인 (근거를 실제로 확인함)
- `DocumentSerializer`의 표 셀이 `Parent`를 세팅하지 않음 — **모든** 로드 경로가
  `LoadDocument`→`Document` DP→`OnDocumentAssigned`→`UpdateParents`를 지나므로 컨트롤이 채운다(경로를
  따라가 확인했다. "아마 괜찮다"로 넘기지 않는다 — 6차의 `TextRange` 오판이 그렇게 나왔다).
- 손상 JSON의 `Cells: null` → `Rows=0` 표. 레이아웃/네비/정규화 전부 빈 그리드에서 무해하게 통과하고
  높이 0으로 렌더된다. 정상 writer는 항상 Cells를 쓴다.

## 0.9.0 릴리스 준비 (2026-07-25) — 완료
게시 파이프라인은 이미 있다: `.github/workflows/publish.yml`이 `v*` 태그 푸시에 pack → nuget.org
(Trusted Publishing/OIDC, 장기 키 없음, user `kanu`). 따라서 준비 작업은 전부 **태그 밀기 전에 맞출 것**이다.

### 완료
- [x] **의존성 상향 + PRI 워크어라운드 제거** — WindowsAppSDK 2.2 → **2.3.x**
  (라이브러리 `Microsoft.WindowsAppSDK.WinUI` **2.3.2**, 데모 메타패키지 **2.3.1**, SDK.BuildTools/Test.Sdk 동반).
  `_StripStaleWinAppSdkRuntimePri` 삭제. csproj/CLAUDE.md/로드맵의 stale 문구 정정.
- [x] **AOT 게시 재검증(실측)** — 워크어라운드 없이 self-contained `win-x64.pubxml` 게시 성공:
  총 **85.2MB**, 네이티브 exe **14.2MB**, `coreclr.dll`·관리형 `WinUIRichEditor.dll` 부재(= 진짜 AOT),
  Windows-ML 다이어트 타깃 동작, **실행 + Win2D 렌더 확인**(PrintWindow 캡처). 빌드 0/0, 테스트 74/74.
  *(이전 기록 80.3MB는 WinAppSDK 2.2 기준. 2.3에서 ~5MB 증가.)*

### 남은 것 — ✅ 전부 완료, `v0.9.0`·`v0.9.1` 게시됨
버전 결정·CHANGELOG 재구성·README 정정·NuGet 소비자 스모크·태그 푸시 모두 끝났다.
(`PublicAPI.Shipped.txt` 도입은 "0.9.0 이후" 후속 후보였고 **2026-07-31 트랙 E에서 완료**했다.)

---

## 1.0 릴리스 · 상류 1.0.0 대조 (2026-07-31) — 완료

### 1.0 직전 2차 대조 + 전수조사 (2026-07-31) — 완료
동결 전 한 번 더. 상류는 `v1.0.0`에서 멈춰 있고 작업 트리도 깨끗 — 새로 들어온 것 없음.
**결함 4건 추가 발견·수정.** 빌드 0/0, 테스트 **91/91**, AOT 게시 재검증 완료.
- [x] **동작 플래그 8개가 더 CLR 속성**(`Allow*` 6 + `MaxRecommendedImages` + `ShowFormattingMenu`).
      **교훈**: 트랙 E에서 "`AutoLinkOnType`만 그렇다"고 판단한 근거가 틀렸다 — 공개 표면 대조는
      눈대중이 아니라 **원본 `PublicAPI.Shipped.txt`와 기계적으로** 맞출 것(그 스크립트가 이걸 잡았다).
- [x] **중첩 표 누산기가 표 사이에 누수**(이번 세션이 넣은 RTF 표 모델의 결함). `_nestRow`/`_nestRows`/
      `_cellPending`이 안 비워져, 끊긴 입력의 depth 2 잔여를 **다음 표의 첫 셀이 주워 갔다**.
      `FinalizeTable`에서 정리. **핵심 계약**: 최상위 표가 끝나면 중첩 상태는 전부 소비됐어야 하므로
      남은 것은 고아다 — 깊이 키 누산기를 새로 만들면 경계에서 비울 것.
- [x] **찾기 바 닫으면 캐럿이 죽던 것**(트랙 C의 커버리지 구멍 — 툴바만 보고 찾기 바를 안 봤다).
      `Editor.Focus()`는 컨트롤이 탭 스톱이 아니라 안 닿는다 → `FocusEditor()`.
      **재발 방지**: `RichEditor`에 포커스를 주는 코드는 **반드시** `FocusEditor()`를 쓸 것.
- [x] **찾기 바 버튼이 포커스 강탈**(다음 Enter가 검색 대신 버튼 재실행) → 검색 상자에 포커스 유지.
- [x] **포매터 클래스 문서가 실제 동작과 불일치**(XML 문서가 이제 배포되므로 소비자에게 그대로 간다)
      + 깨진 문자 4곳(`—`→`??`, 세션 이전부터 있던 것). 둘 다 수정.

### 1.0 직전 RTF 표 모델 테스트 보강 (2026-07-31) — 완료
동결 전 마지막. 표 모델은 이 영역 최대 변경이고 붙여넣기 경로에 있는데 축별 테스트가 **축을 겹친
조합**을 못 덮고 있었다. 테스트 **91 → 101**, 결함 1건 추가.
- [x] **셀 안 중첩 표 앞 문단에 왕복마다 개행 증식** — 쓰는 쪽은 하강 전 `\par`가 **필수**인데(Word 요구)
      읽는 쪽은 셀 안 `\par`를 내용으로 읽어, 구분자가 내용이 되고 다음 왕복에서 다시 쌓였다.
      깊이 전환 지점에서 후행 개행 하나를 떼어낸다(`TrimOneTrailingNewline`). 반증 확인 완료.
      **핵심 계약**: 셀 안에서 `\par`는 문맥에 따라 내용(소프트 개행)이거나 구조(문단 경계)다 —
      깊이가 바뀌는 자리의 것은 구조다.
- [x] **공허해진 테스트 1건 정정** — `RtfExportFlattensInlineTableInsideCell`이 리라이트 후
      이름·전제가 거짓인 채 통과하고 있었다(텍스트 존재만 단언). **교훈**: 동작을 바꿀 때 그 동작을
      단언하던 테스트가 *여전히 통과한다면* 무엇을 단언하고 있는지 다시 볼 것.
- [x] 축 교차 신규: 3단 중첩(`\itap3`) · 병합 셀이 중첩 표를 품은 경우 · 가로+세로 동시 병합 ·
      종합 문서 **2회 왕복**(위 결함을 잡음) · 손상 입력 6종(중첩 절단·`\itap` 레벨 점프·셀 없는 행·
      셀 중간 깊이 하강·`\cellx` 없는 `\cell`·음수 경계).
> **왜 2회 왕복인가**: 1회 왕복으로는 안 보이는 증식 계열이 이 코드베이스에서만 두 번 나왔다
> (HTML 인라인 표 뒤 공백, RTF 중첩 표 앞 개행). 왕복 테스트는 기본 2회로 쓸 것.

### 3차 전수조사 (2026-07-31) — 완료
앞선 두 패스가 훑은 곳을 반복하면 수확이 낮으므로, **이번 세션이 바꾼 것과 안 바꾼 코드의 접촉면**만
겨냥했다. 결함 2건(같은 뿌리) — 둘 다 **이 세션이 만든 것**이다. 테스트 101/101.

- [x] **큰 줄간격에서 세로 이동이 깨지던 회귀** — 캐럿을 baseline 기준·글자 높이로 바꾼 수정의 파생.
      세로 이동은 "캐럿에서 넛지"로 다음 줄을 찾는데 캐럿이 더는 줄 상자가 아니라, 넛지가 같은 줄 안에
      떨어졌다. 아래쪽 어긋남 `0.2×(줄상자−글자높이)`, **위쪽 `0.8×(…)`로 4배** — 위쪽은 300%에서 ~26px라
      셀 내 이동이 실패하고 **셀 탈출 단계로 빠졌다**(사용자 리포트: "맨 아랫줄에서 ↑ 하면 표 밖으로").
      `CaretInLayout`/`CaretToDocPoint`가 `LineTop`/`LineBottom`을 함께 돌려주고 이동만 그것을 쓴다.
      > **핵심 계약**: 세로 이동 probe는 **캐럿이 아니라 줄**을 넘어야 한다(위=`LineTop`, 아래=`LineBottom`).
      > **캐럿 기하를 건드리면 세로 이동 probe를 반드시 함께 볼 것** — 이 하나의 변경에서 결함이 셋
      > 파생됐고(아래쪽·위쪽·최초 정렬), 100%에서는 세 값이 다 일치해 **기본 설정에선 증상이 안 나온다**.
      > 줄간격 200/300%는 캐럿·이동을 만질 때마다 확인할 것.

### 근거로 해소(수정 불요) — 재조사 방지
- **플래그 9개 DP 전환의 스레드 안전성**: 코드베이스에 `ConfigureAwait(false)`가 **하나도 없고**
  `Task.Run` 본문은 정적 포매터만 호출(캡처된 지역변수만) → DP 읽기는 전부 UI 스레드.
- `Status.ParagraphDocOrigin`은 `docCaret − inLayoutCaret`이라 양쪽이 같은 값을 써서 상쇄된다.
- `ScrollCaretIntoView`·드롭 프리뷰는 캐럿의 **시각 범위**를 쓰는 것이 맞다(캐럿을 보이게 하는 목적).
- `MovePage`는 뷰포트 크기 스텝이라 캐럿/줄 차이가 무의미. "눌린 방향으로 움직였는가" 가드는
  캐럿 Y끼리 비교라 기준 일관.
- 툴바 아이콘 중복 4쌍(이미지 삽입/교체 등)은 **서로 다른 메뉴 + 라벨 있음** → 충돌 아님.
  충돌은 찾기/줌처럼 **라벨 없이 인접**할 때만 생긴다.

### 랜덤 편집열 퍼즈 도입 (2026-07-31) — 완료
정독·상류 대조·왕복 테스트를 다 소진한 뒤 남은 유일한 검출 수단. `tests/.../DocumentFuzzTests.cs`,
모델 레벨이라 헤드리스. 24시드 × 300스텝, 매 스텝 구조 불변식 + 네 포맷 2회 왕복 멱등성.
**결함 3건 적발**(상세는 CHANGELOG): 셀 안 다중 문단이 RTF 왕복마다 병합 · HTML `<br>` 구분자가
내용이 되어 증식 · **들여쓴 목록만 있는 문서가 HTML 왕복에서 전체 마크업 텍스트로 변질**(실데이터 손실).
- **왜 이것만 찾았나**: 셋 다 "코드는 읽혔는데 그 축의 다른 값을 안 넣어 본" 경우다. 정독은 각 조각이
  개별적으로 맞기 때문에 못 본다. 이 세션의 결함 상당수가 같은 성격이었다(인라인 표 위치, 왕복 2회째,
  줄간격 300%).
- **운용 규칙**: 시드 24는 CI 예산이다. **포매터를 건드리면 시드를 넓혀 돌릴 것** — 위 결함 중 하나는
  200시드에서만 나왔다.
- [x] ~~**알려진 미수정**: 시드 ≥27에서 병합 셀 안 공백 하나가 2회째 HTML 왕복에서 소실~~ →
      **2026-08-06 전수조사에서 수정**(위 절). 당시 유력하다고 적어 둔 방향("인라인 경로의 가드를 블록
      경로에도 맞춘다")은 **그대로 하면 틀렸다** — 인라인 경로는 공백을 즉시 넣는데, 블록 경로에서 그러면
      문단 끝에 공백이 쌓인다(실패 4 → 12건으로 실측). 미루는 판이어야 한다.

### 1.0.0 릴리스 — 완료 (2026-07-31 게시)
- [x] **`<Version>` 1.0.0** + `PackageReleaseNotes` 재작성(breaking 1건 + 동작 변경 2건을 앞세움).
- [x] **`PublicAPI.Unshipped.txt` → `Shipped.txt` 이관** — 552줄로 동결, Unshipped 비움.
- [x] **CHANGELOG `[1.0.0]` 절** — 맨 앞에 "이 버전으로 올릴 때 확인할 것"(breaking/동작 변경/SDK 하한).
- [x] **README** 상태 배지 → 1.0 동결 + SemVer, stale 문구 정정(테스트 수 26→91, "API may still change" 제거).
- [x] **AOT 게시 재검증(실측)** — self-contained `win-x64.pubxml` 성공: 총 **87MB**, 네이티브 exe
      **15.1MB**, `coreclr.dll`·`clrjit.dll`·`System.Private.CoreLib.dll`·관리형 `WinUIRichEditor.dll`
      전부 부재(= 진짜 AOT). **실행 + Win2D 렌더 확인**(PrintWindow 캡처 — 제목·서식·링크·인용·리스트·
      툴바 아이콘 정상).
- [x] **`dotnet pack` 실물 검사** — 패키지 = `dll` + **`xml`**(신규) + `README` + 메타데이터.
      분석기·`PublicAPI.*` 미포함 확인.
- [x] **NuGet 소비자 스모크 — 통과(13/13)**. 로컬 feed + `nuget.config` + **`PackageReference`**(ProjectReference
      아님)로 별도 unpackaged WinUI 3 앱을 세워 빌드·실행. 1.0의 업그레이드 위험을 겨냥해 확인:
      **breaking**(`RoundTripHarness`가 배포 어셈블리에 없음) · **동작 변경**(`LoadJson`/`LoadPackageAsync`가
      손상 입력에 예외를 던지고, 그때 **열려 있던 문서가 보존됨**) · **신규 DP**(`SetValue`로 설정 가능) ·
      `FocusEditor()` · HTML/RTF 왕복 · 중첩 표 `GetPlainText` · XML 문서가 복원된 패키지에 존재.
      **재현 레시피**(스캐폴드는 임시 폴더라 매번 사라진다): 데모 csproj를 본떠
      `WindowsPackageType=None` + 메타패키지 `Microsoft.WindowsAppSDK` + `WinUIRichEditor` PackageReference,
      `App.xaml`은 `XamlControlsResources`만, 체크는 `OnLaunched`에서 **async로** 돌리고 결과를 파일로 쓴다.
      ⚠️ 함정 3가지(실제로 다 밟았다): ① 비동기 API를 UI 스레드에서 `.GetResult()`로 블록하면 **데드락**
      (continuation이 같은 스레드를 필요로 함) — 소비자도 반드시 `await`할 것 ② `DispatcherQueueTimer`를
      지역 변수로 두면 울리기 전에 GC됨 ③ `FocusEditor()`는 **레이아웃 완료 전 `false`** — 실패가 아니라
      WinUI가 Focus()를 무시하는 것.
- [x] **`v1.0.0` 태그 푸시** → 워크플로 success, nuget.org 인덱싱 확인, GitHub Release 작성 완료.

### 구조적 잔여 (릴리스 차단 아님, 가장 큰 항목)
- **테스트 인프라 격차**: 포트 90 vs 원본 528 유닛 + 17 렌더 + 상호작용 하네스. 이번 세션의 결함 중
  컨트롤·상호운용 계층은 **전부 사람이 실기로** 잡았고 자동 검증이 하나도 없었다. 원본은 그 격차를
  `InteractionHost`(헤드리스 Window에 실제 클릭·드래그·키 주입)와 렌더 픽셀 테스트로 메웠다.
  WinUI는 DP 정적 생성자가 런타임을 요구해 더 어렵지만, **포매터·모델 계층은 헤드리스가 되므로**
  (트랙 A가 그 증거) 거기부터 세울 수 있다. 랜덤 편집열 퍼즈도 모델 레벨이면 가능하다 — 원본에서
  "목록 켜기가 인라인을 복제"를 찾아낸 것이 그 퍼즈다.
- **원본 백로그와 공유하는 항목**(원본에도 없음): 표 행/열 조작의 에디터 레벨 공개 API,
  `RichEditorShortcuts` 공개.

### 상류 1.0.0 대조 (2026-07-31) — 완료 (트랙 A~E)

원본 AvaloniaRichEditor가 **1.0.0**을 냈다(API 동결). 새 기능이 아니라 **검증 깊이**로 끊은 릴리스다 —
`InteractionHost`(헤드리스 Window에 실제 클릭·드래그·키 주입), 렌더 픽셀 9→17, 전 소스 감사 라운드 3~7,
랜덤 편집열 불변식 퍼즈(20시드×300스텝), Word/HWP/브라우저 **실물 육안검증**, 유닛 **355→528**.

**대조 기준점**: 양방향 수렴은 2026-07-25 원본 `bcc12e4`까지였다. 그 뒤 원본은 `c5a3b02`(라운드3)~
`08f1a11`로 **약 35커밋**을 더 갔고, 그 구간이 미대조 영역이다. 아래는 그것을 포트 소스에 1:1로
확인한 결과다. **방침(사용자 결정)**: 포트 쪽에 특별한 장점이 없으면 **원본에 맞춘다**.

### 트랙 A — 포매터 계층 ✅ 완료 (2026-07-31)
빌드 0/0, 테스트 **82/82**(신규 8). 상세는 CHANGELOG "상류 1.0 대조 — 트랙 A".
- [x] HTML `colspan` 상한(메모리 고갈 DoS) · `.flow`/JSON 선언 표 크기 선할당 제거 + 열 수 상한 ·
      JSON `null` 항목(Blocks/Cells/Inlines) NRE
- [x] 손상 문서 계약을 **예외로 통일**(3차의 "빈 문서 반환" 결정을 뒤집음 — 상류 논거 채택) ⚠️ 동작 변경
- [x] RTF 가져오기 3건: 무시 가능 그룹 앞 텍스트 소실 · 건너뛰는 그룹 안 `\trowd`/`\cell`/`\row`/`\cellx`가
      부모 셀 폐기 · `{\nonesttables}` 폴백 중복
> **반증 확인 완료**: 신규 8건 중 6건은 수정 전 FAIL, DoS 2건은 **테스트 프로세스가 정지**하는 것을
> 실측했다(8분 타임아웃). 로드맵의 "무해 판정은 반증 테스트로 확인할 것" 규칙 적용.

### 트랙 B — 컨트롤 계층 ✅ 완료 (2026-07-31, 실기 검증 완료)
빌드 0/0, 테스트 82/82. 상세는 CHANGELOG "트랙 B".
- [x] **목록 켜기가 non-Run 인라인을 복제**(`SplitByNewlines`) → **이동**으로. 인라인 표 셀 안 캐럿이
      문서에서 떨어진 트리를 가리키던 것(타이핑이 안 보이는 곳으로 감).
- [x] **표 셀 안 블록 이미지를 선택조차 할 수 없었다** — 원본은 "핸들이 안 먹는다"였지만 포트는
      **핸들 자체가 없었다**(셀 이미지가 블록 레이아웃 맵에 없어 클릭이 안 닿음). `_cellImageRects`
      레지스트리 신설(그려진 rect 적재) + 드래그를 **그려진 크기** 기준으로 + 리사이즈 시 조상 표 체인
      evict. **핵심 계약**: 핸들 그랩 밴드는 자기 rect 밖으로 나가므로 `TryBeginImageInteraction`에서
      **모든 핸들 검사가 모든 선택 클릭보다 먼저** 와야 한다.
- [x] **인라인 표 셀 안의 블록이 삭제되지 않았다**(`RemoveBlockFromCells`가 블록 표만 재귀).
      위 수정이 이 경로를 도달 가능하게 만들어 함께 고쳤다 — `TextRange.BlockHolds`(2026-07-25)와
      **같은 계열의 다른 사본**이다. ⚠️ 이런 워커는 사본이 더 있을 수 있다.
- [x] **`GetPlainText()`/`GetImageCount()` 1레벨 → 재귀**(보조기술 가시성 / 소프트 리밋 정확도).
- [x] **`Language` 스레드 마샬링**(`DispatcherQueue`) — 백그라운드에서 바꾸면 툴바가 죽던 것.
> **자동 검증 없음**(전부 컨트롤 레벨 — DP 정적 생성자가 WinUI 런타임을 요구). 82/82는 회귀 없음만
> 말해준다. **실기 검증 완료(2026-07-31, 사람 확인)**: ① 인라인 표/이미지가 든 문단의 글머리표 토글 후
> 표·이미지 잔존 + 셀 안 타이핑 표시 ② 셀 이미지 클릭 선택 → 핸들 드래그로 실제 크기 변경 + 행 즉시
> 성장 ③ 셀 이미지 Delete ④ 인라인 표 셀 안 이미지도 동일 ⑤ 최상위 이미지 리사이즈 회귀 없음 — 5건 모두 정상.

### 트랙 C — 툴바 포커스 ✅ 완료 (2026-07-31, 실기 검증 완료)
**사용자 실기 리포트로 결함 확정**("툴바 버튼 누른 뒤 타이핑이 안 된다"). 예측이 맞았다 — 포커스 보장이
한 줄도 없었다. 빌드 0/0, 테스트 82/82. 상세는 CHANGELOG "트랙 C".
- [x] **(a) 스트립의 어떤 것도 포커스를 안 가져간다** — `AllowFocusOnInteraction=false`를 버튼/토글
      팩토리에 + 빌드 시 논리 트리 워크로 **호스트 `LeadingItems`/`TrailingItems`까지**.
- [x] **(b) 열려 있는 동안 필요한 것은 닫을 때 반환** — 콤보는 `DropDownClosed`(`SelectionChanged`가
      **아니라** — 열린 목록을 화살표로 훑는 중에 포커스를 뺏는다), 피커 팝업 4종은 `Closed`.
      콤보는 전부 `MakeCombo` 한 곳을 지나므로 페이지/줌 콤보도 자동 커버된다.
- [x] 줄간격 입력 상자는 편집 필드라 포커스를 받되 **Enter=완료**로 반환. 커밋이 언두를 쌓으므로
      Enter가 유발하는 `LostFocus` 중복 커밋을 가드 — **Enter 1회 = 언두 1스텝**.
- [x] 신규 공개 API **`RichEditor.FocusEditor()`**(캐럿 불변). 포커스는 내부 캔버스에 있고 컨트롤은
      탭 스톱이 아니라, 호스트가 컨트롤에 `Focus()`를 불러도 안 닿는다. **핵심 계약**: 포커스를
      가져가는 새 크롬을 추가하면 반드시 이걸로 돌려줄 것.
> **자동 검증 없음**(컨트롤 레벨). **실기 검증 완료(2026-07-31, 사람 확인)**: ① 버튼 클릭 후 즉시
> 타이핑 ② 콤보 화살표 탐색 중 포커스 유지 + 선택 후 타이핑 ③ 피커 팝업 4종 닫은 뒤 타이핑
> ④ 줄간격 Enter → 적용 + 복귀 + **Ctrl+Z 1회로 되돌림**(언두 가드 동작) ⑤ View 파일 액션 —
> 5건 모두 정상.

### 캐럿 baseline 정렬 (2026-07-31, 사용자 리포트 — 트랙 대조와 무관한 포트 자체 결함)
- [x] **캐럿을 줄 상자가 아니라 그 줄의 baseline 기준으로.** 규칙이 두 개(커스텀 간격=줄 상자 바닥,
      자연 간격=줄 상자 전체)라 둘 다 글자보다 낮았다. 하나로 통일 + 빈 줄도 동일 규칙 +
      `BaselineFraction` 상수화. **핵심 계약**: DirectWrite에 지정하는 baseline 위치와 거기서 글리프
      상단을 역산하는 비율은 **같은 상수**여야 한다. 큰 인라인 오브젝트 줄만 예외(오브젝트 baseline =
      자기 바닥이라 바닥 정렬이 곧 baseline 정렬).
      **재발 방지**: 줄 상자(`LayoutBounds`)는 글리프 박스가 아니다 — 세로 배치는 `LineMetrics.Baseline`
      에서 출발할 것. 리스트 마커(2026-07-16)와 캐럿(오늘)이 같은 함정에 두 번 빠졌다.
> **실기 검증 완료(2026-07-31, 사람 확인)**: 100/200/300%, 빈 줄·Shift+Enter, 제목, 이미지·표 줄,
> 표 셀 안 캐럿 모두 정상.

### 트랙 D — 상호운용 갭 ✅ 완료 (2026-07-31, 실기 검증 완료)
빌드 0/0, 테스트 **86/86**(신규 4, 3건은 수정 전 FAIL 확인). 상세는 CHANGELOG "트랙 D".
- [x] **HTML 인라인 표 3중 결함**: `data-are-inline` 마커로 인라인 복원(기존엔 블록 표로 돌아와 호스트
      문단 영구 분할) + `display:inline-table`+자기 열 너비(기존 `width:100%`라 전폭 밴드) +
      인라인일 때 `</table>` 뒤 개행 제거(왕복마다 공백 1칸 증식).
- [x] **RTF 인라인 표**: 무시 가능 `{\*\arinline}` 마커 — 외부 앱은 종전대로 블록 표, 자체 리더만 복원.
- [x] **RTF 셀 배경**(`\clcbpat`) 쓰기+읽기. 검정 배경은 `blackIsDefault: false`(형광펜과 동일 이유).
      ⚠ `BuildRowDefinition`을 static에서 인스턴스로 바꿨다 — 색을 문서 색상표에 등록해야 하므로.
- [x] **RTF 중첩 표** — 아래 "트랙 D 마무리" 절에서 처리 완료(실기 검증 후 착수한다는 순서 근거대로).
- 이미 있음: `\clbrdr*` 테두리, 세로 병합 `\clvmgf`/`\clvmrg` 쓰기+읽기.
> **실기 검증 완료(2026-07-31, 사람 확인 — Word·HWP·Edge·자체 왕복 5종 비교 캡처)**:
> **이번 수정 3건 전부 동작 확인.** ① 브라우저에서 인라인 표가 텍스트 줄 안에 앉음(전폭 밴드 아님)
> ② RTF 저장→불러오기에서 인라인 표가 **인라인으로 복원** ③ 같은 경로에서 **셀 배경색 유지**.
> Word 붙여넣기는 중첩 표·셀 배경·세로/가로 병합 모두 정상.

### 트랙 D 마무리 — RTF 표 모델 ✅ 완료 (2026-07-31, HWP 실기 검증 완료)
실기에서 드러난 잔여 2건은 같은 코드를 건드리므로 함께 처리. 빌드 0/0, 테스트 **90/90**(신규 4).
- [x] **파서 셀이 블록을 담도록**(`List<List<Paragraph>>` → `List<List<TableCell>>`). 두 항목의 선행 조건.
- [x] **중첩 표 실제 `\itapN`+`\nestcell`/`\nestrow`** 양방향(임의 깊이, `\itap`으로 레벨 구분).
      **핵심 계약 2가지**: ① 중첩 표에 하강하기 전 `\par`로 앞 문단을 닫을 것(안 닫으면 Word가 부모
      텍스트를 첫 중첩 셀에 붙인다) ② 중첩 표가 끝나면 셀이 자기 `\itap`을 다시 선언할 것(안 하면 뒤
      문단이 닫힌 표에 들어가 Word가 버린다). 남은 손실: 중첩 표 열 너비(`{\*\nesttableprops}` 안).
- [x] **가로 병합을 기하 형태로**(병합 구간 = 셀 1개 + `\cellx`가 오른쪽 끝). 리더는 행별 `\cellx`
      합집합으로 격자를 만들어 colspan 역산 + **Word 플래그 형태도 계속 읽음**.
      세로 병합은 기하 표현이 불가능해 `\clvmgf`/`\clvmrg` 유지(HWP도 이쪽은 정상이었다).
      **문서화된 한계**: 모든 행이 똑같이 병합되면 격자 단서가 없어 한 열로 접힌다(렌더링은 동일).
      테스트로 고정해 뒀다.
> **실기 검증 완료(2026-07-31, 사람 확인 — 원본/HWP/Word/Word→에디터 캡처)**:
> ① **HWP 가로 병합 유지 — 가설 적중, 해결됨** ② HWP 중첩 표는 여전히 격자 아님(아래 참조)
> ③ 중첩 표 앞뒤 문단 순서 Word에서 정상 ④ **Word 붙여넣기 회귀 없음**(병합·중첩·세로병합·셀배경 전부)
> ⑤ **Word 문서 → 에디터 회귀 없음**(중첩 표가 격자로 들어옴, 열 너비만 기본값 = 문서화된 손실)
> ⑥ 자체 RTF 왕복 정상.

#### HWP는 RTF 중첩 표를 구현하지 않는다 (포트 결함 아님 — 재조사 방지)
HWP 캡처에서 중첩 셀이 **구분자 없이 이어붙는다**(`중첩1중첩2`). 즉 HWP는 `\nestcell`을 모르는 제어어로
버리고 중첩 셀 텍스트를 부모 셀의 이어지는 글로 읽는다. 우리가 쓰는 구성(`\nestcell` +
`{\*\nesttableprops …\nestrow}{\nonesttables\par}`)은 **원본 AvaloniaRichEditor 1.0과 바이트 단위로 동일**
하므로(소스 확인함) 원본을 HWP에 붙여넣어도 결과가 같다. Word는 이 구성을 정확히 읽는다.
- **가능한 절충(미적용, 실수요 시 판단)**: `\nestcell` 바로 앞에 `\tab`을 넣으면 HWP에서 `중첩1→중첩2`로
  최소한 읽히지만, **Word의 중첩 셀 끝에도 탭 문자가 들어간다**. 현재 Word 출력이 완벽하므로 더 중요한
  타깃을 오염시키지 않는 쪽을 택했다. 바꾸려면 이 트레이드오프를 의식적으로 받아들일 것.
- HWP로 표 구조를 온전히 보내야 한다면 **중첩 표를 쓰지 않는 것**이 현실적인 회피책이다.

### ~~트랙 D 후속 — 실기에서 드러난 잔여 2건~~ → 위에서 처리 완료
- [x] **HWP에서 가로 셀 병합이 풀린다**(신규 결함, 사용자 캡처). **Word는 정상**이므로 HWP 전용이다.
      현재 writer는 병합을 Word식 플래그 형태로 쓴다 — 열마다 `\cellx`를 하나씩 두고 앵커에 `\clmgf`,
      피복 슬롯에 `\clmrg`. HWP는 이 형태를 안 따르는 것으로 보이고, **가설**은 기본 RTF 표 모델
      (병합된 칸은 셀을 하나만 쓰고 그 `\cellx`를 병합 오른쪽 끝에 둔다)을 기대한다는 것이다. Word는
      그 형태도 읽으므로 그쪽으로 통일하는 것이 양쪽을 만족시킬 가능성이 높다 — **다만 검증 없이는
      가설이다**(HWP 실기 확인 필수). 세로 병합(`\clvmgf`/`\clvmrg`)은 HWP에서도 정상이었다.
      ⚠️ 이걸 바꾸면 **리더도 함께** 바꿔야 한다: 지금은 `\clmgf`/`\clmrg` 플래그로 span을 복원하는데,
      넓은 `\cellx` 형태에서는 **행별 `\cellx` 경계의 합집합**에서 열 격자를 만들고 각 셀이 덮는 경계
      수로 colspan을 역산해야 한다(현재 `FinalizeTable`은 첫 행의 cellx만 보관한다).
- [x] **RTF 중첩 표** — 위에서 처리 완료.
> **두 항목은 같은 코드(표 모델)를 건드리므로 함께 하는 것이 맞다.** 리더의 셀 모델을
> `List<List<Paragraph>>` → 블록 보유 셀로 바꾸는 리팩터가 두 작업의 공통 선행 조건이다.
> **인라인 표가 Word/HWP에서 줄에서 분리되는 것은 결함이 아니다** — RTF에 인라인 표 개념이 없어
> 호스트 문단을 쪼개는 구조이고, 원본 1.0도 동일하다(자체 왕복만 마커로 복원). HTML 경로는 브라우저에서
> 줄 안에 앉는 것으로 확인됐다.

### 트랙 E — API 표면 ✅ 완료 (2026-07-31)
빌드 0/0, 테스트 90/90, `dotnet pack` 정상(패키지 = dll + xml + README, 분석기·API 파일 미포함 확인).
- [x] **`RoundTripHarness`를 데모로 이관 + `internal`**(⚠️ breaking). 포트에서는 **아무도 참조하지 않는
      죽은 공개 API**였다. 데모 `--roundtrip=<dir>`로 실행(WinExe라 stdout이 없어 report 파일로 씀).
- [x] **`AutoLinkOnType` → 의존성 속성**(`AutoLinkOnTypeProperty`). 이름·기본값 불변이라 호환 영향 없음.
- [x] **`PublicAPI.Shipped.txt`/`Unshipped.txt` 도입** — 공개 표면 **543개** 기준선. 이제 공개 API 변경이
      빌드 경고 + diff로 드러난다. 기준선 생성법(재사용):
      `dotnet format analyzers <csproj> --diagnostics RS0016 --severity warn` → Unshipped에 전량 생성 →
      릴리스된 것만 Shipped로 승격. 이번 세션 델타는 Unshipped에 남겨 뒀다(`FocusEditor`·
      `AutoLinkOnTypeProperty` 추가, `RoundTripHarness` 제거).
- [x] **패키지에 XML 문서 포함**(`GenerateDocumentationFile`) — 켜자 **끊어진 cref 4건**이 드러나 함께
      수정. **교훈**: 문서 생성을 끈 채로는 XML 주석의 링크가 썩어도 아무도 모른다.

### 대조 결과 "이미 있음 / 해당 없음" (재조사 방지)
**이미 갖춤(소스 확인)**: 선택 인식 문단 명령 6종(`SelectedParagraphs()`가 셀 블록까지) · 셀 블록이 실제
명령 대상 · 단계 Ctrl+A · 셀 목록 마커 · `CompareTo`/`BlockHolds` 재귀 · `MergeCells` 다중 블록 ·
`CloneFormat`/`CopyFormatFrom` · 리사이즈 no-op 언두(`PushDragUndoOnce`) · 문서 끝 Backspace/Delete
no-op 언두(**검증 후 PushUndo**) · Enter 단일 체크포인트 · HTML `font-weight` · RTF 셀 그림 탈출 ·
인라인 표 셀 정규화 · 원격 이미지 게이트 전 경로 · 동기 `ParseHtml` 무네트워크 · 찾기 현재 매치 제외 ·
Ctrl+Shift+X · 수식키 단독 무시 · **읽기 전용 Tab이 트랩 아님**(명령별 게이트라 Tab이 안 잡힌다) ·
`HitTestBlockList`의 인라인 표 하강 · 히트테스트 오프셋 클램프 · `FindCell` 부모 체인 · ↑/↓ 표 진입.

**아키텍처상 무관**: 블록 캐럿 3건(포트엔 `_caretBlock`이 **없다**) · IME 3건(포트는 조합 텍스트를
**모델에** 넣으므로 측정·히트테스트·행 성장이 자동 정합. 원본은 렌더 오버레이라 3번 따로 고쳐야 했다) ·
셀 선택 모드가 문서 교체·화살표에서 stale(포트는 선택 끝점에서 **무상태 유도**) · 마우스 이동당
`new Cursor()`(포트는 `ProtectedCursor` 공유).

**구조적 격차**: 원본 528 유닛 + 17 렌더 vs 포트 82. 위 결함군은 원본에서 대부분 *퍼즈·상호작용 테스트·
악성 입력 투입*이 찾아냈고 포트엔 그 셋이 없다. 포매터·모델 계층은 WinUI 런타임 없이 헤드리스로
가능하므로(트랙 A가 그 증거) 거기부터 세울 수 있다.


---

## 1.0 이후 개발 라운드 (2026-08-06 ~ 2026-09-19, 1.1.0·1.1.1·1.2.0) — 완료

감사 · 수정 · 기능 라운드의 전체 기록. **최신이 위.** 각 항목의 날짜·테스트 수·반증 종수는
당시 기록 그대로다.

### 남은 것 정리: AltGr · 상류 찾기 UI · 간헐 실패 재현 시도 (2026-09-19) — 테스트 803 → 812
- **AltGr가 Ctrl+Alt 단축키에 먹히던 것**: AltGr는 Windows에 Ctrl+Alt로 들어와, AltGr 문자가 있는 자판에서 제목 단축키 Ctrl+Alt+1~6이
  독일어 AltGr+2(²)·AltGr+3(³)을, 개체 선택 중 복사 판정이 폴란드어 AltGr+C(ć)를 가로챘다(Word와 같은 충돌). 키 처리 맨 앞에서 "이
  조합이 현재 자판에서 문자를 만드는가"를 OS에 물어(`AltGrKeys`, `ToUnicodeEx` 데드키 보존 플래그, 포인터 인자라 AOT 안전) 만들면 처리하지
  않고 `CharacterReceived`로 넘긴다. 자판 표 없음 — 각 자판이 스스로 답한다. 테스트 9(결정 로직 + 실제 자판 조회). ⚠ **처리기 배선은
  자동 검증 밖**(`KeyRoutedEventArgs` 생성 불가) — AltGr 자판 실기 필요(자판 추가는 시스템 설정이라 하지 않음). 상류는 `KeySymbol`로
  같은 판정을 넣고 **배선까지 실입력 검증**(상류 라운드31).
- **상류 찾기 UI**: 상류 PR(라운드31)로 이식 — `FindRequested`·`LastFindQuery`·`FindAgain`·Ctrl+F/H·F3·뷰 찾기 막대. 도구 모음 찾기 버튼도
  상류 PR #44(라운드32)로 수렴 — `RichEditorIcon.Find` + 포트 돋보기 벡터, 받는 쪽이 있을 때만 표시(포트의 실기 결함을 처음부터 반영).
- **컨텍스트 메뉴 간헐 실패 재현 시도**: 실패 회차가 1분 44초(평소 30초)였으므로 16코어 전부에 부하를 걸고 전체 4회(각 1분 20초대) —
  **컨텍스트 메뉴 테스트 0회 실패**. 앞선 20회 동시 실행과 합쳐 재현 안 됨. 언어 경합 구멍은 이미 막았고, **여기서 종결** — 재발하면 그때의
  메시지로 다시 연다. 부하 중 실패 1건은 이번 세션 내내 보인 OS 클립보드 테스트(`AllowRemoteImagesOnPaste`: HTML 대신 평문 — 클립보드
  경합 중 HTML 읽기 실패 → 평문 폴백, 제품 동작으로는 정상).
- **실기 확인에서 나온 찾기 UI 결함 2건(포트·상류 공통 1, 포트 전용 1)**:
  - **검색 상자에서 F3가 안 됨**(양쪽): Enter 뒤에도 포커스가 검색 상자에 남아 F3가 편집기의 F3에 닿지 않았다. 상류 이식 테스트는 편집기에서만
    F3를 눌러 놓쳤다. 검색·바꾸기 상자에서 F3/Shift+F3 처리(포트는 `FindBoxKey`/`ReplaceBoxKey`로 분리해 테스트, 상류는 실입력).
  - **도구 모음의 죽은 찾기 버튼**(포트 전용 — 상류엔 버튼이 없다): "컨트롤+툴바" 페이지처럼 `FindRequested`를 받는 쪽이 없으면 Ctrl+F도
    버튼도 아무것도 열지 않았는데 버튼은 보였다. 인쇄 버튼처럼 받는 쪽이 있을 때만 표시(`HasFindUi`, 구독 변경은 내부 `FindUiChanged`로 —
    호스트가 세는 `StatusChanged`와 분리). 찾기 막대는 `RichEditorView`("View" 페이지)에 있다. 기존 플래그 테스트는 받는 쪽을 구독하도록 조정.
  - 테스트 `FindUiTests` 3, 반증 3종(받는 쪽 확인 제거 · 상자 F3 제거 · 변경 알림 제거) 전부 빨강. 815 통과.
- **실기 확인 ✅(2026-09-19)**: View 페이지 찾기 막대(Ctrl+F · Enter · F3 · Shift+F3 · Esc), 컨트롤+툴바 페이지에 찾기 버튼 없음, Ctrl+Alt+1~3 제목(한국어 자판). 상류 PR #43.

### 4순위: 간헐 실패 추적 · 바인딩 가능한 속성 (2026-09-19) — 테스트 796 → 803, 결함 1건(포트 전용), 반증 6종
- **간헐 실패(`ControlContextMenuTests`)**: 병렬 클래스가 쓰는 정적 상태를 기계 검사 → UI 테스트가 읽는 것은 전역 언어뿐. 재현은 못 했고
  구멍만 막았다(지역화 테스트를 UI 컬렉션으로, 원래 언어 복원, 가드). 상세는 위 9/16 절의 주석.
- **추적 중 드러난 진짜 결함 — 순서 의존 테스트**: 테스트 클래스를 추가하자 **main에서 전체 실행마다** PR #36의
  `VerticalMove_VisitsTheEmptyLineAfterATrailingSoftBreak`가 실패(6/6, 네이티브·AOT 경로 모두). 테스트가 `SetCaret`(리플렉션)으로 캐럿을
  놓아 **목표 열(`_desiredCaretX`)을 앞 테스트에게서 물려받았다**. 넓은 열로 재현 → 제품 결함: "one⏎"의 첫 줄 오른쪽 히트테스트가 줄바꿈
  글자를 잡고, `HitOffset`의 "뒤쪽 절반이면 뒤로"가 **줄바꿈 뒤(다음 줄 시작)**를 돌려줬다 — ↑가 빈 줄에서 못 나가고, 그런 줄 오른쪽을
  클릭하면 캐럿이 아래 줄로. 줄바꿈 글자에서는 넘어가지 않게(`IsLineBreakAt`). 테스트는 목표 열 명시(0/500) + 클릭 경로. 반증: 판정 제거 →
  넓은 열 2 + 클릭 1 빨강(목표 열 0은 초록 — 결함이 넓은 열에서만 드러난다는 분석과 일치). **상류는 정상**(실입력 프로브) → 포트 전용.
  > **리플렉션으로 캐럿을 놓는 테스트는 캐럿과 함께 움직이는 상태(목표 열, `AtLineEnd`)도 명시할 것.** 물려받은 상태는 순서가 바뀌기
  > 전까지 초록이다 — 이 테스트는 PR #36부터 이 결함을 우연히 비켜 가고 있었다.
  실기 확인 ✅(2026-09-19): "one⏎two"의 첫 줄 오른쪽 클릭이 "one" 끝에 놓인다.
- **바인딩 가능한 속성(1.1 후보)**: 공개 표면을 상류와 기계 diff → 상류는 툴바 `Target`, 뷰 `FitToWidth`·`ShowFileActions`·`ShowStatusBar`·
  `ZoomFactor`가 DP. 포트는 **컨트롤이 소유한 설정만** DP로: 툴바 `Target`·`ToolbarLevel`·`ShowPageControls`·`ShowFileActions`, 뷰
  `ShowStatusBar`·`ShowFileActions`·`ShowBuiltInFindBar`. 편집기 상태를 전달만 하는 뷰 속성(`Document`·`IsReadOnly`·`ZoomFactor` 등)은
  그대로 — 편집기 쪽이 이미 DP라 `Editor.Xxx`에 바인딩하면 되고 두 사본을 동기화할 필요가 없다(상류는 확대를 뷰가 소유해서 다르다).
  기존 필드·부수 효과(구독 교체·재빌드·표시 전환)는 변경 콜백으로 옮겼다 — 동작 불변. 공개 API 추가 7(Unshipped), 다음 릴리스 minor.
  - ⚠ **`TargetProperty`는 `object`로 등록**: `RichEditor`로 형식을 두자 `{Binding}`이 **null을 넣었다**(측정) — 바인딩 엔진이 XAML 형식
    메타데이터로 대입을 검사하는데, 앱은 자기 마크업이 이름을 댄 형식에만 그 메타데이터를 만든다. CLR 속성은 여전히 `RichEditor`.
  - 테스트 `BindablePropertyTests` 3(실제 `Binding`으로). ⚠ 첫 판의 "옛 편집기를 더 이상 듣지 않는다"가 **공허했다** — `Sync()`는 **현재**
    대상을 읽어 남은 구독이 겉으로 안 보인다(누수일 뿐). 구독자 목록을 직접 검사하도록 바꿔 반증(해제 제거) 빨강. 반증 3종 전부 빨강.

### 감사: 테스트 참조 0 파일 셋 (2026-09-19) — 테스트 772 → 796, 결함 6건(포트 전용 1, 상류 공통 추정 5), 반증 7종
심층조사 3순위. 파일별로 "테스트가 이름을 한 번도 부르지 않는 메서드"를 기계적으로 세어 고른 셋.
- **`RichEditorToolbar.PageFile.cs`**(가져오기·내보내기·용지·확대) — 가져오기를 `ImportBytesAsync`로 피커와 분리해 측정.
  - **BOM 있는 파일 가져오기 실패**: BOM은 `TrimStart`의 공백이 아니라 판별이 "<"도 "{
tf"도 못 보고 전부 JSON 리더로 —
    UTF-8 BOM의 HTML/JSON/RTF, UTF-16 HTML/JSON **5종 모두 실패**(진단 채널만, 화면엔 아무 일 없음). 메모장(1903 이전)·VS·PowerShell 5가
    BOM을 쓴다. BOM으로 인코딩을 정하고 한 번 디코드. **상류도 같은 코드**(바이트 판별 개선은 상류가 앞서 있음) → 백포트 후보.
  - **실행 중 읽기 전용 전환이 툴바에 늦게 반영**: `OnReadOnlyChanged`가 `StatusChanged`를 안 내 다음 입력까지 편집 툴바(가져오기 포함 —
    뷰어의 문서를 바꿀 수 있다)가 남았다. 기능 플래그와 같은 채널로. **포트 전용**(상류 툴바는 `IsReadOnlyProperty` 직접 구독).
  - **반증된 가설**: HTML 내보내기의 charset — 작성기가 비ASCII를 전부 숫자 문자 참조로 써서 출력이 ASCII(실제 바이트로 확인).
  - 대조군 고정: 인쇄 버튼은 `PrintRequested` 처리기가 있을 때만 · 비프리셋 확대(110%)는 placeholder · 연속 용지로 가면 폭 맞춤 해제.
- **`RichEditor.TableDraw.cs`**(표 그리기 모드) — 누르기·놓기를 `TableDrawPressAt`/`TableDrawReleaseAt`로 분리. 측정 결함 4, **전부 상류
  공통 추정**(코드 판독: `ResetInteractionState`·`OnPointerCaptureLost`·`InsertTableDrawn` 같은 구멍, 미측정):
  모드가 켜진 채 **문서 열기** → 다음 클릭이 방금 연 파일에 표 · **되돌리기**도 모드 유지 · **캡처 상실**에도 모드·드래그 유지 ·
  **200px 셀 안에서 그리면 600px 표**(드래그가 문서 폭으로만 잘림, 표 크기 끌기 감사와 같은 계열). 수정: 문서 교체·캡처 상실에
  `CancelTableDraw`, 폭은 캐럿 컨테이너(셀 내용 폭/페이지)로, 미리보기도 같은 사각형(`DrawnTableRect`).
  - ⚠ **자기 변경분 회귀(실기에서 발견, 같은 날 수정)**: 캡처 상실 취소를 넣자 **모든 그리기가 표를 못 넣었다** — 놓기 처리가
    `ReleasePointerCapture`를 먼저 불렀고 그것이 `PointerCaptureLost`를 동기로 일으켜 삽입 직전에 모드를 껐다. 삽입 먼저, 해제 나중
    (열 끌기와 같은 순서). 좌표 테스트는 포인터 이벤트 순서를 재현하지 못해 못 잡았다 — **캡처 상실 처리기에 무언가를 더하면 모든
    놓기 경로의 해제 순서부터 볼 것**(나머지 경로는 전부 상태 정리 → 해제 순서임을 확인).
- **`RichEditorShortcuts`** — 기계 검사: 중복 조합 0 · 표시 문자열 = 실제 조합 · `SelectCell` 외 전 명령에 처리 분기 → **결함 없음**,
  가드 테스트만(`ShortcutTableTests`). 상류 표와 기계 diff: 포트에만 Ctrl+F/H/K — 상류 라이브러리엔 찾기 UI가 없고 **Ctrl+K 링크
  단축키도 없다** → 백포트 후보. ⚠ 참고(미수정): 제목 Ctrl+Alt+1~6은 AltGr 배열(독일어 등)에서 AltGr+2/3(² ³) 입력을 가로챈다 — Word와 같은 충돌.
- **상류 백포트 완료(같은 날, 상류 PR #42, 라운드30)**: 먼저 측정 — BOM 5종·표 그리기 4건 **전부 상류에서도 재현**(200px 셀에 500px 표).
  Ctrl+K도 이식(상류는 캐럿 링크 도우미가 없어 `CaretLinkUri` 신설, 키 → 대화상자 → OK까지 테스트). ⚠ 놓기 순서(캡처 해제를 삽입 뒤로)는
  상류에서 반증해 보니 **무해**했다 — 상류는 `pd`/`startView`를 지역으로 먼저 복사한다. 포트가 당한 건 필드를 다시 읽었기 때문. 실기 확인 완료.
- **실기 확인 ✅(2026-09-19)**: BOM HTML(UTF-8·UTF-16)·RTF 가져오기, 실행 중 읽기 전용 전환(데모 툴바 페이지에 체크 상자 추가), 표 그리기
  (셀 밖 삽입·셀 폭 제한·문서 교체 시 해제). RTF 시험 파일의 한글 깨짐은 시험 파일 오류였다(작성 중 `\u` 이스케이프가 문자로 바뀜) —
  파서는 양수·음수 `\uN` 모두 정상임을 측정.
- **반증 7종 전부 의도한 테스트만 실패**: BOM 무시(5) · 읽기 전용 알림 제거(1) · 문서 교체 해제 제거(2) · 캡처 해제 제거(1) · 폭 제한 제거(1) ·
  표시 문자열 오기(1) · 중복 조합(2).

### 기능: 그림 가로·세로 손잡이 + 수정: 축소 앨리어싱 (2026-09-19) — 테스트 762 → 771, 반증 5종 + 1(수정 전 빨강)
PR #38 실기 확인에서 이어짐. 사용자: 2·3번(고DPI·인쇄 미리보기) 통과, 1번은 손잡이가 비율 유지뿐이라 재현 불가 → HTML
`<img width height>` 테스트 파일(`Documents\stretched-image-test.html`)로 확인 → 흐림은 사라졌으나 **짧은 축 모아레**("SHARP"→"SHAKI'").
- **앨리어싱**: 덮기 디코드 후 짧은 축을 GPU가 여러 배 줄이는데 `DrawImage` 기본값이 쌍선형. 오프스크린 비교(`Documents\interp-probe`):
  Linear 깨짐 / HighQualityCubic·Anisotropic 정상, 시간 0.3–0.7 / 1.1–4.5 / 0.6–1.1ms → `DrawPicture`(Anisotropic)로 세 곳 통일.
  테스트: 1px 줄무늬를 ~17:1로 줄인 행 색 범위. ⚠ 첫 판은 **16:1 정수비라 쌍선형도 통과(공허)** — 위상이 매번 두 줄의 정확한 중간.
  47px로 바꿔 수정 전 빨강(green 1~249) 확인.
- **손잡이**: 모서리(비율 유지) · 오른쪽 가운데(너비) · 아래 가운데(높이), 커서 ↘↔↕. `GripAt`(순수, 모서리 우선 — 작은 그림에서 셋이
  겹친다) · `BeginImageResizeAt`(캡처 없는 누르기, 테스트용 분리). 가장자리 손잡이는 **그려진** 크기에서 두 변을 모두 쓴다 — 셀이 줄여
  그린 그림에 높이만 쓰면 선언 너비 400이 남아 셀이 다시 줄여 가장자리가 포인터의 일부만 움직인다. 뷰어는 손잡이를 그리지 않음
  (이전엔 그려졌지만 `ChoosePointerTarget`이 무시 — 거짓 표시). 테스트 `ControlImageResizeTests` 8.
- **반증 5종 전부 의도한 테스트만 실패**: 오른쪽도 비율 유지(2) · 셀에서 선언 너비(1) · 가장자리 우선(1) · 뷰어 게이트 제거(1) · 아래가 dy 무시(3).
- **상류 백포트 완료(같은 날, 상류 PR #41, 라운드29)**: 흐림은 상류에도 있었다(400×100을 200×124에서, 루프는 없음 — 목표 크기 비교).
  덮기로 바꾸자 상류에서도 앨리어싱이 드러나 `PushRenderOptions` HighQuality. 손잡이는 실입력(`InteractionHost`) 테스트로. 실기 확인 완료.
- **손잡이 vs 표 경계 우선순위 — 상류로 수렴(사용자 결정 2026-09-19)**: 셀을 꽉 채운 그림의 오른쪽·모서리 손잡이는 열 경계 위에 있다.
  포트는 열·행 경계를 먼저 봐서 그 손잡이를 **잡을 수 없었고**(모서리는 전부터), 상류는 선택된 그림 손잡이를 먼저 봤다. 포트를 상류
  순서로: `BeginResizeDragAt`(손잡이 → 열 → 행, 누르기 처리기가 캡처만 더함 — 순서를 테스트로 부를 수 있게 분리), 호버 커서도 같은 순서.
  테스트 `OnAColumnBoundary_ASelectedPicturesHandleWins_AndOnlyThere`(겹침 지점 = 경계 띠 가운데 × 손잡이 높이 — 셀 여백 때문에 손잡이
  **중심**은 띠 밖이라 첫 판은 공허 가드에 걸렸다) · 경계의 다른 곳 · 선택 안 된 그림. 반증: 옛 순서 → 이 테스트만 빨강. 772 통과.
  실기 확인 완료(2026-09-19, PR #40 머지 후): 셀을 채운 그림의 오른쪽 손잡이 · 경계 끝에서 열 끌기 · 선택 해제 후 열 끌기 모두 정상.
- **실기 확인 ✅(2026-09-19)**: 손잡이 셋의 위치·커서·끌기(블록·셀·인라인), 작은 그림의 모서리, 테스트 HTML의 줄무늬·글자 — 전부 정상.

### 감사: 9/16 그림 변경 세 건 (2026-09-19) — 테스트 760 → 762, 결함 1건(포트 전용), 퍼즈 캐시 검사 신설, 반증 포트 2종·퍼즈 4종
심층조사 후보 2순위 — CLAUDE.md "자기 변경분이 가장 위험"(디코드 축소 · 되돌리기 그림 예산 · 복사 할당).
- **결함: 비율이 다른 그림의 디코드 루프**(정독 → 테스트로 재현). `FitWithin`이 원본 비율로 사각형 **안**에 맞췄는데 그림은 사각형에
  **늘려** 그려진다 → 400×100(4:3 원본)이 200×125로 디코드 → 매 그리기 `NeedsMore` 참 → 같은 크기 재디코드 → `OnReady` → 다시
  그리기. 화면에 있는 동안 무한 루프 + 흐림. 인쇄는 페이지마다 동기 재디코드. 수정: `CoverBox`(사각형을 **덮는** 균일 배율, 원본 상한,
  올림 − 1e-9). 축별 배율은 기각 — 내용 키를 공유하는 두 그림이 다른 비율이면 서로 번갈아 재디코드(균일 배율은 전순서라 수렴).
  테스트 `AStretchedPicture_IsDecodedOnce_AndSharpOnBothAxes`(가로·세로). 반증: 안에 맞추기(3 실패) · 내림(1 실패).
- **명령 퍼즈가 그림 캐시를 한 번도 돌리지 않았다** — 그리지 않으니 캐시가 비어 스윕이 `IsEmpty`에서 반환. `ImageCacheWatch`를 추가:
  가지치기 직후마다 "그리기"(`Seed`) + 불변식(해제된 비트맵 없음 · 은퇴 ⊆ 디코드 · 은퇴 바이트 합 · 문서에 남은 그림은 안 쫓겨남 · 은퇴 ∩
  문서 = ∅ · 예산). 그림 5종(서로 다른 내용), 예산 400B. 400시드 통과. 반증 4종 전부 빨강(살아 있는 그림 은퇴 유지 · 예산 무시는
  메시지로, Evict가 은퇴 안 풂 · 은퇴 중복은 은퇴 루프 무한 → 시간 초과).
- **정독으로 결함 없음(근거)**: 장치 손실 — `CreateResources(NewDevice)`가 `Prune(빈 집합)`으로 진행 중 디코드까지 폐기. 문서 교체 중 디코드 —
  `_inflight` 제거로 완료 시 버려짐. 되돌리기 `Trim` — 9/16 반증 4종이 고정. 복사 할당 — HTML·RTF 왕복 바이트 일치 테스트.
- 상류는 삽입 시 1920×1080 축소라 표시 크기 디코드가 없음 → 해당 없음.
- **실기 확인 ✅(2026-09-19)**: 고DPI 선명도 · 인쇄 미리보기 그림 품질 정상. 늘린 그림의 선명도는 HTML 테스트 파일로 확인(모아레는 위 절에서 수정).

### 감사: AOT 줄 메트릭 대체 경로 (2026-09-18) — 테스트 753 → 760, 결함 2건(포트 전용), 반증 3종
심층조사 후보 1순위. `LineMetricsFromRegions`는 **AOT에서만 도는** 코드라 JIT 테스트가 한 번도 실행하지 않았고(8/14 임시 자체
점검은 지웠다), 그 뒤 9/15 줄 간격 변경(기본 160% Uniform)이 전제를 바꿨다. 오라클 = 같은 레이아웃의 네이티브 `LineMetrics`.
- **측정(수정 전)**: 가설 ① "줄 간격에서 높이가 어긋난다"는 **반증** — 100~300%·고정 높이·섞인 크기·그림 모두 높이·글자 수 일치.
  가설 ② 변형 **확인** — `\n`으로 끝나는 문단의 끝 빈 줄(0글자)을 모든 간격에서 누락. 판독으로 하나 더: baseline이 늘 NaN이라
  캐럿이 "줄 상자" 분기로 가서 **AOT에서 모든 줄의 캐럿이 160% 줄 상자 높이** — 8/14에 "허용된 저하"로 둔 것이 기본 간격 변경으로
  모든 문서에 번졌다.
- **수정**: Uniform이면 baseline = `LineSpacingBaseline`(네이티브와 일치 측정, 빈 문단 분기 포함). 끝 빈 줄 = `LayoutBounds.Height` −
  줄 높이 합(>0.5px). ⚠ 첫 시도 `GetCaretPosition(len)` 영역 Y 비교는 **틀렸다** — 그 Y는 줄 위가 아니라 글리프 위(2.55px)라
  모든 문단에 빈 줄을 붙였다. 오라클 테스트가 즉시 잡았다.
- **테스트**: `LineMetricsFallbackTests`(20종 × 간격 5 × 폭 2, 네이티브와 줄 수·글자 수·높이·baseline 비교, 공허 방지 카운트) +
  `ControlCaretTests`에 래치(`_lineMetricsUnsupported`)를 직접 켠 캐럿 높이 4 · 끝 빈 줄 세로 이동 2(JIT 대조군 포함).
- **반증 3종 — 전부 의도한 테스트만 실패**: baseline NaN(4) · 끝 빈 줄 제거(2) · 빈 문단 baseline NaN(1).
- **실기 확인 ✅(2026-09-18, AOT 게시본, PR #36 머지 후)**: 캐럿 높이 · Shift+Enter 뒤 방향키 · 목록 번호 셋 다 정상.
- **남은 것**: 비균일(키 큰 인라인 그림) 줄의 baseline은
  여전히 NaN(그 줄은 `tallInlineObject` 분기라 무관, 같은 문단의 다른 줄만 줄 상자 캐럿). 상류는 Avalonia라 해당 없음.

### 측정·수정: 그림 복사의 일시 할당 (2026-09-16) — 테스트 +4, 반증 5종
이미지 메모리 조사의 마지막 후보. 추정은 "~100MB 문자열"이었는데 **측정하니 할당은 352MB**(10MB 사진 1장, 35배)였다 — 추정한 건
클립보드에 넘길 때 살아 있는 양(93MB)이었고, 도중에 버려지는 복사본이 그 네 배였다. 프로브 `CopyAllocationProbeTests`
(`RICHEDITOR_PERF=1`, 결과는 `%TEMP%\richeditor_copy_probe.txt`에도 기록 — xUnit v3 출력 캡처가 로거마다 달라서).
- HTML 166MB: base64 문자열 → `<img>` 보간 → `<p>` 보간 → 빌더 → ToString → 클립보드 `<div>` 보간. RTF 160MB: 16진수 문자열 →
  본문 빌더 → 헤더 빌더에 본문 Append → ToString.
- 수정: `AppendBase64`/`AppendHexLower`(ArrayPool 조각, base64 조각은 3의 배수라 중간 패딩 없음) + 빌더 선할당
  (`BlockWalk.PictureBytes`로 그림 크기 합산) + `AppendHtml`로 `<div>`를 같은 빌더에 + RTF 최종 문자열을 `string.Create`로
  헤더·본문 청크에서 직접. **352 → 160MB**(HTML 54 = 빌더+결과, 이 방식의 하한). 복사는 HTML을 패키지에 넘긴 뒤 RTF를 만든다.
- 테스트: 정확성(여러 조각에 걸치고 3의 배수가 아닌 길이의 블록·인라인·셀 그림이 정확한 base64/hex로, HTML·RTF 왕복 바이트 일치)
  + 할당 가드(페이로드의 2.5배 미만). 반증: base64 한 문자열 · 조각 3배수 아님 · hex 한 문자열 · 본문 Append 후 ToString · 조각
  경계 1바이트 누락 — 전부 빨강.
- ⚠ 로컬 전체 스위트에서 클립보드 테스트 5개가 "클립보드에 10회 시도해도 못 씀"으로 실패 — **변경 전 코드에서도 동일**(이 세션의
  데스크톱에서 다른 프로세스가 클립보드 점유). 복사 순서 변경은 그 테스트들이 덮으므로 CI에서 확인할 것.
- 상류 백포트 완료: 상류 PR #40(복사 205 → 67MB, RTF 120 → 80MB — 상류는 CF_HTML을 바로 UTF-8 바이트로 만드는 것까지).

### 측정: 이미지 메모리 하네스 (2026-09-16) — 결함 2건 확인(미수정), 코드 변경 없음(하네스만)
이전 메모리 조사(`editorbig`/`editorfrag`, 8/15 전수조사)는 **전부 텍스트**였다. `samples/MemBaseline`에 `MEMTEST_MODE=images`
(`ImageScenario.cs`) + 프로세스 GPU 메모리(`GpuMemory.cs`, DXGI `QueryVideoMemoryInfo`)를 추가했다. 사진 N장 인라인 삽입 →
**편집으로** 전체 삭제(선택+삭제, 리플렉션) → 반복 → `Clear()`. 사이클마다 픽셀이 달라 내용 해시 캐시가 중복 제거하지 못한다.
- **측정 환경 주의**: 이 노트북은 에디터가 **Intel UHD(UMA)** 에서 그린다 → 텍스처가 Priv에 잡힌다. 외장 GPU에서 그리는
  환경이면 Priv로는 안 보이므로 `gpu[...]` 열을 볼 것. 그 열은 *상주* 메모리라 안 그리는 텍스처가 축출되면 떨어진다(해제 아님).
- **결함 A — 원본 해상도 디코드**: 화면 표시 크기는 같고(240px) 원본만 바꿔 사이클당 Priv 증가가 4000×3000 ≈ **+280MB**,
  1000×750 ≈ **+22MB**(픽셀 16배 → 13배). 비용이 **원본 픽셀**을 따른다. 12MP 사진 6장 = 275MB(표시 크기라면 ~1MB).
- **결함 B — 편집으로 지운 그림의 비트맵이 문서 교체까지 남는다**: `inDoc=0`인데 `decoded` 6→12→18, Priv
  112 → 887 → 1078 → **1404MB**. `Clear()`(문서 교체 → `Prune`)에서야 풀린다(→160MB). 8/15의 "교체 사이클은 편집을 못 본다" 재발.
- **결함 B' — 되돌리기 기록이 지운 그림의 JPEG 바이트를 예산 밖에서 붙잡는다**: managed 67.5MB(JPEG 18장 전부)가 삭제 후에도
  유지. `UndoManager` 64MB 예산은 이미지 바이트를 "살아 있는 문서와 공유"라며 빼는데, 지워진 그림은 스냅샷만 소유한다.
- **B 수정 완료(같은 날)** — 편집의 `TextChanged` 플러시에서 `ImageCache.Prune(live, 64MB)`: 빠진 그림은 "은퇴" 목록에 픽셀
  바이트 예산만큼 남고(되돌리기·다시 실행 워밍) 오래된 것부터 해제. 되돌리기 교체도 같은 예산, 일반 교체·장치 손실은 0.
  하네스 재측정: 편집 삭제 후 Priv **842/1075/1404 → 527/527/481MB**, `decoded` 6/12/18 → 1/1/1(예산 안의 1장).
  테스트 734 → 738(`ControlImageReleaseTests`), 반증 4종(편집 스윕 제거 2 · 기록 교체 예산 0 1 · 부활 시 은퇴 해제 제거 2 ·
  최신부터 해제 1) 전부 빨강. B'(되돌리기 기록의 JPEG 바이트)는 미수정.
- **A 수정 완료(같은 날)** — `ImageDecoder`(WIC vtable, 동기·스레드 무관)로 그려질 장치 픽셀(rect × transform 배율 ×
  `ds.Dpi`/96, 여유 1.25배)까지 축소 디코드, 더 큰 요청은 비동기 재디코드(그동안 기존 비트맵), 원본 크기면 재요청 없음.
  **인쇄에서 기존 결함 발견·수정**: 비동기 디코드라 화면에 안 그려진 그림이 인쇄·PDF에 자리표시로 찍혔다(테스트로 재현:
  빨간 픽셀 0). 인쇄는 `GetForPrint`로 300 DPI까지 동기 디코드, `WithPrintLayout` 종료 시 해제. 하네스: 4000×3000 6장 삽입 후
  Priv **887 → 287MB**, 1000×750과 차이 없음. 테스트 738 → 744, 반증 6종 전부 빨강. JPEG은 스케일러 먼저(DCT 축소 경로),
  그 외는 PBGRA 변환 먼저(알파 가장자리). 인쇄 미리보기는 페이지 그릴 때마다 동기 디코드한다(그림 많은 문서면 느릴 수 있음).
  실기 확인 필요: 고DPI 선명도(`ds.Dpi`가 물리 DPI인지), 확대 시 재선명화, 인쇄 미리보기/PDF 그림 품질.
- **B' 수정 완료(같은 날)** — `UndoState.Images`(스냅샷의 서로 다른 이미지 배열, 체크포인트 walk 1회에 요소 수와 함께 수집).
  `Trim`이 살아 있는 문서가 참조하지 않는 배열을 **참조 동일성으로 스택 안에서 한 번씩**, 그것을 쥔 가장 새 상태에 청구.
  live = push 시 새 스냅샷 자신(지운 그림은 한 단계 늦게 청구), undo/redo 시 복원되는 상태. 커진 쪽 스택만 트림.
  하네스(6사이클, 36장): managed가 133MB로 유지되던 구간에서 67MB로 수렴. 테스트 744 → 748, 반증 4종(청구 제거 2 · live도
  청구 2 · 상태마다 중복 청구 1 · undo 시 live 오지정 1) 전부 빨강. 전체 스위트 1회 `ControlContextMenuTests.TheMenus_HaveNoRemoveList_AndNoCopyCell`
  실패(1분44초로 느린 회차) — 단독·전체 재실행 통과, 원인 미확인. **→ 2026-09-19 추적**: 병렬 클래스(`ModelHelperTests`)의 지역화
  테스트가 전역 `RichEditorLocalization.Language`를 바꾸고(끝엔 `en`으로 고정) `LanguageChanged`로 **로드된 툴바를 통째로 재빌드**시켰다 —
  UI 컬렉션 테스트가 읽는 유일한 전역 상태(기계 검사: 병렬 클래스의 정적 쓰기는 이것과 진단 채널뿐, 진단은 UI 테스트가 안 씀). 두 클래스
  20회 동시 실행에서 **재현 0** — 원인으로 입증되진 않았고 구멍만 막았다: `LocalizationTests`로 옮겨 UI 컬렉션에 직렬화, 원래 언어 복원,
  가드(`OnlySerializedTestClasses_SetTheLanguage`, 반증 빨강). 상류는 어셈블리 전체 병렬 끔이라 해당 없음. 재발하면 메시지부터 남길 것. **상류도 같은 주석·같은 구멍**(모델이 디코드 비트맵까지 보유) → 백포트 완료: 상류 PR #38(바이트 + 캐시된 비트맵 청구).
- 이하는 A 착수 전 메모: (표시 크기×DPI 상한 디코드, 인쇄 경로
  `DrawContentWalk`가 같은 캐시를 씀에 주의; 상류는 삽입 시 1920×1080 축소로 **데이터를** 바꾼다 — 포트는 원본 보존 유지).
  재현: `MEMTEST_MODE=images MEMTEST_IMGPX=4000x3000 MEMTEST_COUNT=6 MEMTEST_CYCLES=3`, Release, 로그 `%TEMP%\membaseline_images.txt`.

### 기능: 표·그림 끌어 옮기기 (2026-09-15) — 테스트 720 → 733, 명령 퍼즈 +1(400시드 통과), 반증 6종
표는 왼쪽·위 테두리에서 이미 `SizeAll`(이동) 커서를 보이면서 누르면 선택만 했다 — 커서가 약속만 하던 상태. 이제 테두리·그림
본체 누르기 → 슬롭 → 회색 드롭 캐럿 → 떼기로 옮긴다(Ctrl=복사, 캐럿 옆 "+"; 글자 끌기도). `RichEditor.DragBlock.cs`.
상류는 내부 끌기가 없어 해당 없음(백포트 여부는 별도 결정).
- **드롭 규칙**: 문단 맨 앞=그 앞, 맨 끝=그 뒤, 중간=쪼개서 사이. `InsertBlockAtCaret`처럼 항상 쪼개면 맨 앞 드롭마다 빈 머리
  문단이 남아 **왕복마다 문서가 자란다**(구분자 쌓임 계열) — 첫 왕복의 닫는 문단(규칙 #5) 뒤로는 모양이 반복됨을 고정.
  제자리 드롭은 편집 아님(되돌리기·"수정됨" 없음). 인라인 객체는 1글자로 직접 빼서 넣음(같은 문단 뒤쪽이면 오프셋 −1).
- **가드**: 이동은 자기 자손 셀로 금지(`CanDropObject`), 복사는 허용. 뷰어는 선택만. 캡처 상실·문서 교체는 **취소**(드롭 아님).
- **반증**(스크립트, 요약 줄의 실패 수로 판정): 항상 쪼개기 5 · 제자리 판정 제거 1 · 자기 셀 허용 12(**순환 → UI 스레드
  정지, 60s 타임아웃**) · 교체 시 취소 제거 1 · 인라인 보정 제거 1 · 뷰어 차단 제거 1. 인라인 보정은 처음에 **헛돌았다** —
  문단 맨 끝에 떨궈서 보정 없는 오프셋도 같은 끝으로 클램프됐다. 중간 드롭으로 고침.
- **남은 것**: 처리기 배선·커서·"+"는 실기 확인 필요. 끌기 중 뷰포트 가장자리 **자동 스크롤 없음**(글자 끌기도 동일) — 긴
  문서에서 화면 밖으로 옮기려면 필요. 그림 위 호버 커서는 I-beam 그대로(끌 수 있다는 표시 없음; 매 이동 그림 rect 순회 비용 때문에 보류).

### 수정: Ctrl 복사 끌기 (2026-09-15) — 테스트 716 → 720, 결함 1건(포트 전용), 반증 1종
"표·그림을 끌어 옮기기(Ctrl=복사)" 기능을 설계하다가 기존 글자 끌기에서 찾았다. 누르기 처리에서 Ctrl+클릭 분기(링크 열기)가
끌기 준비보다 **앞**에 있어 선택을 먼저 접었다 — Ctrl을 누른 채 선택을 끌면 새 선택이 시작됐고, 복사는 끌기 도중 Ctrl을 누를
때만 됐다. 판정을 `ChooseTextPress`로 떼어내 순서를 고정(`ExtractedGateTests`); 선택 안쪽 링크의 Ctrl+클릭은 끌지 않은 떼기에서
연다(누를 때의 Ctrl 기준). 상류는 내부 글자 끌기가 없어 해당 없음.
- **반증**: 판정 순서를 옛것으로 되돌리면 `CtrlHeld_InsideTheSelection_StillArmsTheDrag`만 빨개진다.
- **남은 것**: 처리기 배선(판정 결과를 실제로 쓰는지)은 포인터 주입이 없어 실기 확인 필요. 끌기 중 복사/이동 표시("+")는 없다 —
  아래 다음 작업에서 블록 끌기와 함께.
- **다음 작업: 표·그림 끌어 옮기기** — 표는 이미 왼쪽·위 테두리에서 `SizeAll`(이동) 커서를 보여 주면서 누르면 선택만 한다
  (커서가 약속만 하는 상태). 테두리/선택된 그림 본체 누르기 → 슬롭 → 블록 사이 놓기 표시 → 빼서 넣기, 놓을 때 Ctrl=복사,
  이동은 자기 자손 셀로 금지(복사는 허용), 되돌리기 1단계. 인라인 그림·표는 1글자 선택으로 `PerformTextDrop` 재사용.

### 감사: 표 크기 끌기 (2026-09-15) — 테스트 702 → 716, 결함 4건(1건 상류 공통 추정), 반증 10종
전수조사 후보를 "테스트 참조 0"으로 골랐다 — `RichEditor.TableResize.cs` 303줄을 `tests/` 어디서도 부르지 않았다.
- **하네스**: 끌기 손잡이는 표가 **그려질 때** 기록되므로 화면 그리기 경로(`DrawDocument`)를 오프스크린 `CanvasRenderTarget`에
  그려 실제 띠를 기록시켰다(사각형 심기 없음). 누르기/놓기는 `PointerRoutedEventArgs` 없이 부를 수 있게 좌표만 받는
  `BeginColumnResizeAt`·`FinishColumnResize`(행·그림도)로 떼어 냈다 — 동작 불변 분리.
- **측정(일회용 프로브 8종, 수정 전)** — 결함 4, 대조군 4(끌기 = 편집 1회·되돌리기 1단계 · 인라인 표 호스트 줄이 끌기 중 재배치 ·
  행 끌기 · 뷰어 무손잡이).
  - **끌기 중 문서 열기/되돌리기**: 다음 이동이 옛 표에 쓰고 **새 문서에 되돌리기 단계** — 방금 연 파일이 "수정됨". `OnDocumentAssigned`가
    그림 끌기만 풀고 열·행 끌기는 안 풀었다(상류 `ResetInteractionState`는 전부 푼다 — 포트만).
  - **셀 안 표가 셀 밖으로**: 190px 셀의 중첩 표 → 480px, 셀 문단의 인라인 표 → 420px, 이웃 셀 위로 그려짐. 상류는 중첩 표만 막는다
    (`EnclosingCellInnerWidth` — 부모가 셀인 표만) → 인라인 쪽은 **상류 공통 추정**(코드 판독, 미측정). 수정: `EnclosingContentWidth`
    (중첩 = 셀 내용 폭, 인라인 = 호스트 문단 폭). ⚠ 상류식 상한(`max(minW, 남은 폭)`)은 이미 넘친 표(파일)를 **잡자마자 20px로**
    줄인다 → 상한을 시작 폭 아래로 내리지 않는다. 최상위 표는 여백을 넘을 수 있다(상류·Word와 같음).
  - **누르기만 해도 모델 변경**: 비어 있던 `ColumnWidths`(1 → 3)·`RowHeights`를 누를 때 채움 — 되돌리기·"수정됨" 없이. 이동의 체크포인트
    뒤로 옮김(상류는 원래 그랬다).
  - **포인터 캡처 상실**: 처리기가 없어 떼기가 안 오면 끌기(열·행·그림)와 선택이 버튼 없이 계속된다(구조상 — 실기 재현 미확인). `PointerCaptureLost`
    → `EndPointerDrags`. 정상 떼기는 캡처를 놓기 **전에** 끌기를 끝내 처리기가 아무것도 못 찾게 했다. 글자 끌어다 놓기는 제외(끝내면 떨군다).
    상류에도 처리기가 없다.
- **테스트** `ControlTableResizeTests` 14.
- **반증 10종 — 전부 의도한 테스트만 실패**: 문서 교체 무해제(열기·되돌리기 둘 다 잡음) · 상한 없음 · 인라인 상한 없음 · 상류식 상한(스냅) ·
  누를 때 열 채움 · 누를 때 행 채움 · 캡처 처리기 빈 몸 · 선택 무해제 · 그림 끌기 무해제 · 행 끌기 무해제.
  - ⚠️ 반증 스크립트 함정 셋: PS 5.1 `$ErrorActionPreference='Stop'`은 dotnet의 stderr 한 줄을 종료 오류로 만든다(첫 사례에서 중단) ·
    10분 도구 제한에 **강제 종료되면 `finally` 복원이 안 돈다** — F9 교란 한 줄이 소스에 남았다(발견·복구; 사례를 쪼개 돌릴 것) ·
    `Where-Object` 블록 안의 `$args`는 스크립트 인수가 아니다(필터가 0건을 골라 "done"만 찍었다).
- **자동 검증 밖**: 포인터 이벤트 → 이 메서드들의 배선, 특히 `PointerCaptureLost`가 실제로 오는 상황. 실기 확인 거리: 셀 안 표 마지막 열
  끌기(셀 경계에서 멈춤) · 끌기 중 Ctrl+Z.
- **상류 백포트 (같은 날, 상류 브랜치 `fix/table-resize`)**: 실입력(`InteractionHost`) 테스트 8개를 먼저 써서 측정 — **6개 빨강**,
  대조군 2 초록. 셋은 예상대로(캡처 상실: 열 120 → 160·행·선택 계속 · 셀 문단 인라인 표 420px · 넘친 중첩 표 150 → 40 스냅), 그리고
  **상류만의 크래시 하나**: 좁은 두 열(15+15) 사이 경계를 끌면 `Math.Clamp` 경계가 뒤집혀 `ArgumentException` — 포트는 외부 감사 때
  `ClampColumnDelta`로 고쳤는데 상류로 가지 않았었다. 상류 캡처 상실은 **실제로** 재현된다(시험에서 `IPointer.Capture(null)`) — 포트는
  구조 판단뿐인 것과 대조. 새 공개 표면: `override RichEditor.OnPointerCaptureLost`(Unshipped). 상류 1030 → 1038, 반증 7종 전부 의도한
  테스트만 실패(스크립트 함정 하나 더: 위치 매개변수 `[string]$Eol`이 첫 사례 번호를 삼켜 한 배치가 무효였다 — 교란 없음).
  (문서 교체 해제·누르기 무변경은 상류가 이미 맞다.)

### 감사: 공개 멤버 잔여 ②③④ (2026-09-14) — 테스트 666 → 702, 결함 9건(5건 상류 공통), 반증 포트 13종·상류 11종
호스트 이벤트(①, 바로 아래 절) 다음으로 남은 세 덩어리를 끝냈다. 순서는 ④ 모델 → ③ 툴바/뷰 → ② 외관.
- **④ 모델 잔여 — 측정(일회용 프로브) 후 수정, 상류 공통**
  - 파일의 병합값을 그대로 믿었다(역직렬화가 `ColSpans`/`RowSpans`를 복사만): 음수 = 편집기 크래시(`IndexOutOfRange`), `0,0`
    전부·`0,1` 짝 = 셀 글자가 편집기·HTML·RTF에서 사라짐(4개 중 0개·3개), 넘침·겹침 = 크래시는 없지만 격자 불일치. 수정:
    `EnsureSpanConsistency`가 **값까지** 정규화(규칙 넷, 한 번 훑기라 적대적 표에도 선형), 로더와 `Document` 대입에서 호출.
    일관된 표는 그대로(대조군 테스트).
  - `"ColSpans":[null]`·이미지 풀 `null` 항목(JSON·`.flow`) → `NullReferenceException`. 쓰레기 입력 11종을 더 훑어 이 둘만 나왔다
    (`Columns` 10억은 설계대로 1000에서 멈춤).
  - **연속 용지 손실**: 호스트 기본 A4에서 고른 연속 용지가 "기본값"이라 저장에서 빠져 A4로 다시 열렸다(같은 편집기·다른 A4
    호스트 둘 다). 문서가 가진 설정은 쓰고, 문서·호스트가 모두 평범할 때만 생략. ⚠️ 상류 `PageSetupTests.PlainDocument_OmitsPageSetup`의
    후반("기본값 설정도 생략")은 이 결정과 정면으로 부딪혀 **뒤집었다** — 호스트 기본값 규칙(09-12) 뒤로 "생략"은 연속 용지를
    표현할 수 없다. 편집기가 만든 평범한 문서의 바이트는 그대로다(대조군 테스트). 되돌리고 싶으면 이 결정이다.
  - 기각(측정): `ParseHtml(Async)`의 정적 상태는 `[ThreadStatic]`이고 비동기판도 await 뒤 동기 구간에서만 설정 — 경합 없음.
    `TextPointer` 동등성·해시·`IsListItem`·`GetRichRuns/Inlines`는 계약대로 — 테스트로 고정만.
- **③ 툴바/뷰 호스트 표면**: 이미지 버튼이 `ImagePicker`·`WindowHandle` 없이 **활성인 채 무동작**(포트만 — 상류는 자기 선택기로
  폴백) → `WindowHandle`만 있으면 편집기의 `InsertImageFromFileAsync`, 둘 다 없으면 비활성. 나머지(호스트 항목의 모든 재빌드 통과·
  페이지/파일 구역·인쇄 버튼 표시·뷰 전달·줌 클램프·찾기 막대 게이트)는 계약대로 — 고정.
- **② 외관**: `FontFamilyChoices`에 **변경 신호가 없어** 툴바 글꼴 목록이 그대로(포트만 — 상류 툴바는 속성 변경을 듣는다) →
  내부 이벤트로 툴바 재빌드(ComboBox Items 제자리 교체는 폭주 크래시 전례). `TextForeground`는 그릴 때 적용돼 캐시 문제 없음(기각).
  기본 검정 글자·투명 캔버스는 상류와 같은 설계 — 유지.
- **스레드 친화(② 조사 중 발견, 포트만)**: 편집기 기본 브러시 셋과 툴바 캐시 브러시 여섯이 프로세스 공용 → **두 번째 XAML
  스레드**에서 편집기·툴바가 `RPC_E_WRONG_THREAD`(실측). 편집기는 `PropertyMetadata.Create` 팩터리로 인스턴스별, 툴바는
  `[ThreadStatic]`. 상류 `a66b472`의 모양 그대로 "정적 브러시 필드"·"브러시 기본값 공유"를 훑는 테스트 + 두 번째 스레드 실측 테스트.
- **테스트**: `ControlModelContractTests` 18 · `ControlHostSurfaceTests` 13 · `ControlThreadAffinityTests` 5. 상류
  `ModelContractTests` 14(1016 → 1030).
- **반증**: 포트 모델 11종 · 스레드 2종, 상류 모델 10종 + V11 — 전부 의도한 테스트만 실패, **둘을 빼고**:
  - ⚠️ **M4/V4(앞선 병합 되돌리기 제거)가 살아남았다** — 따져 보니 **도달 불가**였다(병합은 덮인 칸만 차지하므로 앵커 칸이 먼저
    점유되는 일이 없다). 제 코드의 죽은 경로라 지웠다. 그리고 **M11(병합 안 앵커 충돌 검사 제거)도 살아남았는데**, 두 경로가 서로를
    대신하고 있었기 때문이다 — 되돌리기를 지운 뒤 M11을 다시 돌리니 테스트 4개가 잡는다. 반증이 "공허한 테스트"가 아니라 "중복된
    방어"를 드러낸 경우다.
  - ⚠️ 자기 변경 감사: `Document` 대입 정규화를 처음엔 `BlockWalk.DocumentOrder`로 걸었는데, 그 걸음은 인라인 표의 **안쪽 블록**만
    내놓고 인라인 표 격자 자체는 안 내놓는다 — 새 테스트(호스트가 만든 인라인 표의 음수 병합)가 크래시로 잡았다. 전용 걷기로.
  - 반증 스크립트 결과 이름이 빈 줄: 이론 테스트 이름(`(name: "…")`)은 공백이 있어 정규식이 이름만 못 뽑았다 — 실패 수는 맞다.
- **끝에 OS 클립보드가 막혔다** — PowerShell `Set-Clipboard`도 실패, 스레드 테스트 없이도 클립보드 13개가 빨갛다(환경). 막히기 전
  마지막 전체 실행은 697/697. 클립보드가 풀리면 전체 스위트를 다시 돌려 702 초록을 확인할 것.
- **실기 확인 거리**: 이미지 버튼의 기본 선택기 폴백(`WindowHandle`만 준 호스트) · 여러 스레드 창을 쓰는 호스트(데모는 단일 스레드).
- 병렬 실행 주의: 두 리포의 반증을 동시에 돌리면서 이 세션의 편집이 반증 빌드에 섞였다 — 교란하지 않는 파일만 건드려 결과는
  유효했지만, 반증 도중엔 같은 리포를 편집하지 말 것(복원이 `git checkout`이면 미커밋 편집을 덮는다).

### 감사: 호스트 이벤트 (2026-09-14) — 테스트 655 → 666, 결함 4건(상류 공통), 반증 포트 9종·상류 5종
"공개 멤버 참조 0" 스캔을 지금 표면에 **다시 돌렸다**(`PublicAPI.*.txt` 멤버 이름 × `tests/` 전문 — 일회용 스크립트). 431개 중 158개가
0이고 대부분 잡음(열거값·DP 필드·아이콘 번호)이다. 동작 계약이 걸린 덩어리는 넷:
① **호스트가 듣는 이벤트·상태** — `SelectionChanged`·`IsModifiedChanged`·`HasBlockSelection`·`LastFindMatchCase` (이번)
② **외관 속성** — `CanvasBackground`·`CaretBrush`·`SelectionBrush`·`TextForeground`·`DefaultFontFamily`·`FontFamilyChoices`·`SetFontFamily`·
  `ShowCaretWhenReadOnly`(편집기·뷰)
③ **툴바/뷰 호스트 표면** — `LeadingItems`·`TrailingItems`·`ShowFileActions`·`ShowPageControls`·`WindowHandle`·`ImagePicker`·`PrintRequested`·
  `ShowBuiltInFindBar`·`ZoomFactor`
④ **모델 잔여** — `PageSetup.IsDefault`·`Paragraph.IsListItem`·`TableBlock.EnsureSpanConsistency`·`TextRange.GetRichRuns/GetRichInlines`·
  `HtmlDocumentFormatter.ParseHtmlAsync`·`TextPointer` 동등성 연산자
①을 먼저 — 실패해도 편집기 안에는 증상이 없는 축이다(호스트의 "*" 표시·복사 버튼 활성이 조용히 틀어진다).
- **측정(일회용 프로브, 수정 전)**: 그림 개체 선택 · 빈 셀 F5 · 셀 글자가 선택된 채 F5 → `SelectionChanged` 0 · 표 테두리 우클릭 →
  `StatusChanged`까지 0 · 깨끗한 편집기에 `LoadHtml` → `IsModifiedChanged` 2회(참→거짓) · `InsertText` 중 처리기가 편집 전 글자("ab")를 봄.
  원인: 스냅숏이 **끝점만** 비교(개체 선택은 캐럿을 두고 `CollapseSelectionToCaret`, 빈 셀 F5는 캐럿 자체) · 우클릭 경로에 flush 없음 ·
  `SetModified`가 `PushUndo`(변경 **전**)에서 바로 발화.
- **수정(포트)**: 스냅숏 = 끝점 + 선택한 개체 + 셀 블록 표지(`MarkedCell`) · `BuildContextMenuAt`이 끝에 `RaiseStatusChanged` ·
  `IsModifiedChanged`는 `ReportModified`(마지막으로 알린 값과 다를 때만)로 `TextChanged`와 같은 flush에서, `MarkSaved`는 즉시 ·
  `LoadDocument` 동안 보고 보류(`_loadingDocument`). `Document` 직접 대입 = 편집(상류 주석과 같은 결정) — 테스트로 고정만.
- **수정(상류, 브랜치 `fix/host-events`)**: 같은 테스트를 먼저 써서 측정(6개 빨강, 대조군 3 초록) 후 수정. 상류 flush는 렌더에서
  **게시**라 경로가 다르다: `IsModifiedChanged`를 `Dispatcher.Post`로(명령 뒤) — 열기 깜빡임은 게시된 보고가 돌 때 이미 저장 상태라
  **가드 없이** 사라진다. 스냅숏엔 블록 캐럿(`_caretBlock`·`_caretBlockAfter` — 테두리로 잡은 표, 포트엔 없는 상태)과 셀 표지의 `whole`도.
  우클릭은 `ResetCaretBlink`가 이미 알린다(우클릭 무알림은 포트만의 결함). 기존 Round2 `MarkSaved` 테스트에 `RunJobs` — 게시된 "수정됨"을
  받기 전의 `MarkSaved`는 알릴 변화가 아니다. 상류 1007 → 1016.
- **명령 퍼즈(포트)에 오라클 둘 + 단계 하나**: 문서를 바꾼 단계는 `IsModifiedChanged`도 올렸는가 · 선택 서명(끝점·개체·셀 블록 —
  제품 스냅숏이 아니라 편집기 상태에서 읽는다)이 바뀐 단계는 `SelectionChanged`를 올렸는가(키·클릭 처리기의 끝 flush를 대신 불러서) ·
  개체(그림·표·중첩·인라인 표) 선택 단계. **600시드 클린**.
- **반증 — 포트 9종·상류 5종, 전부 의도한 테스트만 실패**: 포트 = 스냅숏 개체 누락(퍼즈도 잡음) · 셀 표지 누락(퍼즈도) · 우클릭 flush
  제거 · 로드 가드 끔 · 옛 동기 보고 · `MarkSaved` 지연(퍼즈도) · flush 보고 제거(퍼즈도) · 가드 안 풀림(대조군이 잡음) · `FindAgain` 대소문자
  무시. 상류 = 개체 누락 · 블록 캐럿 누락 · 셀 표지 누락 · 옛 동기 보고(열기 깜빡임까지 같이 빨갛다) · `MarkSaved` 무보고.
  - P5(옛 동기 보고) 실행에서 붙여넣기 테스트 `PastingHtml_WithBothOff…`가 **3회 중 2회** 함께 빨갰다. 구독자가 없어 P5를 관찰할 수 없는
    테스트이고, 단독·깨끗한 코드·P5 3회차에서 통과, `Set-Clipboard` 정상 — 클립보드 경합 계열로 판단(상류 반증 빌드가 동시에 돌았다).
- ⚠️ **함정 셋 — 전부 하네스·스크립트였다**: ① PowerShell 5.1은 BOM 없는 `.ps1`을 **ANSI로 읽는다** — 한글 리터럴("실패")이 깨진 정규식이
  되어 반증이 결과 없이 **두 번** 돌았다(교란은 적용·복원됐다). 스크립트는 ASCII만(`\uXXXX`). ② 상류 `InteractionHost.Render`는 칠하기
  **전에** 펌프한다 — 게시된 이벤트가 **다음 단계**의 수로 잡혀, 첫 측정에서 선택 테스트 넷이 준비 단계의 캐럿 이벤트로 "통과"하고
  대조군만 빨갰다. 칠한 뒤 펌프(`Settle`). **대조군이 없었다면 결함 넷을 "상류는 괜찮다"로 기록했을 것이다.** ③ `replace_all`
  (`host.Render()` → `Settle(host)`)이 `Settle` 자신의 본문까지 바꿔 무한 재귀 — 테스트 호스트가 CPU 0으로 조용히 멈췄고
  `--blame-hang-timeout`이 스택 오버플로를 보여 줬다.
- **남은 것**: 덩어리 ②③④ — ✅ 같은 날 완료(위 절). 우클릭 배선(`OnCanvasRightTapped` → `BuildContextMenuAt`)과 실제 키·포인터가
  flush에 닿는지는 여전히 자동 검증 밖(퍼즈는 처리기의 끝 flush를 대신 부른다). 실기 확인 거리 없음 — 데모는 이 이벤트들을 구독하지 않는다.

### 제목 재적용 · 뷰어 표 경계 (2026-09-13) — 실기 후속, 테스트 623 → 625, 반증 8종
실기 확인 뒤 두 가지. 뷰어 표 우클릭 → 한글에 표로 붙여넣기는 **실기 확인 완료**.
- **제목을 다시 적용하면 제목 서식으로**(사용자 결정): `HeadingStyle.Retype`이 적용 때마다 **모든 run에 프리셋** — 같은 수준
  재적용 포함(바꿔 둔 굵기·크기를 되돌리는 방법). 본문 복귀는 모든 run을 보통·본문 크기로. 09-12의 "직접 고른 크기 유지"와
  "수준 전환 시 굵기 유지"는 폐기. 툴바 제목 목록은 **이미 선택된 수준을 다시 골라도** 적용 — `SelectionChanged`는 같은 항목
  재선택을 못 봐서, 항목의 누름(이미 선택이었나 기록)·뗌(그때만 적용)을 `handledEventsToo`로 받는다. 자동 검증 없음(실기 대기),
  키보드로 같은 항목을 다시 고르는 경로는 없다.
- **뷰어 표 경계**: 커서 SizeAll, 경계 클릭 = 표 선택(Ctrl+C로 표 복사), 표 안 우클릭 = 표를 **선택 표시**(무엇이 복사되는지
  보이게). 경계 띠는 격자 밖으로 걸쳐 있어 우클릭 대상 판정도 경계를 먼저 본다. 셀 안 중첩 표는 선택 표시 없음.
  - ⚠️ 자기 변경 감사: 우클릭 선택 표시가 **표 밖 우클릭 뒤에도 남았다** — 테스트를 쓰다 발견, 표 밖이면 개체 선택을 지운다.
- **테스트**: 제목 재적용(다른 수준·같은 수준) · 본문 복귀가 직접 고른 크기도 뗌 · 뷰어 경계 커서/클릭/우클릭(경계 사각형은
  렌더러가 채우는 목록에 문서 아래 멀리 심어 — 경계로만 찾히게) · 우클릭 선택 표시와 해제. `SetHeading_…KeepsAnExplicitSize`는
  `SetHeading_WritesTheLevelsSizeOnEveryRun_EachTime`로 바꿔 씀.
- **반증 8종 — 전부 의도한 테스트만 실패**: 같은 수준 재적용 무시 · 수준 전환 굵기 유지 · 본문 복귀 크기 유지 · 우클릭 선택
  표시 없음 · 이전 선택 잔존 · 경계 커서 편집 전용 · 경계 클릭 편집 전용 · 우클릭이 경계 무시.
  - ⚠️ 반증 스크립트 함정: PowerShell `@( @('a','b') )`는 **한 겹으로 풀린다** — 쌍 하나짜리가 글자 단위로 읽혀 7종이 "여러 번
    일치 — 건너뜀"이 됐다(유일 일치 가드가 잡음). `@(,@('a','b'))`로.
- ✅ 실기 확인 완료(2026-09-13): 제목 재적용(툴바 목록에서 같은 수준 다시 고르기 포함) · 뷰어 표 경계 커서·클릭·우클릭 선택 표시.
- **편집 모드 표 경계 우클릭**(상류 실기에서 같은 틈이 나와 대조): 글자 메뉴가 떠 복사가 흐렸다 — 같은 띠를 클릭하면 표가
  선택되는데도. 경계 띠를 **개체**로: `ChooseContextMenu`에 `BlockTable`(인라인 표 다음 순위) → 표를 개체 선택, 표 전용 메뉴
  (복사·잘라내기·글자처럼 취급·표 삭제; 뷰어는 복사만). 인라인 표 메뉴에도 잘라내기. 뷰어 분기의 경계 판정은 이 경로로 옮겼다.
  테스트 625 → 627, 반증 3종(경계 판정 제거 · 개체 선택 제거 · 게이트 무시) 전부 의도한 테스트만 실패. 실기 확인 대기.
- **셀 안 표 경계**(사용자 지적 — 상류와 같이): `_cellTableRects`(`DrawNestedTable`에서 셀 속 표만 기록) → `OnTableSelectBorder`가
  셀 안 표를 **먼저**, 뒤에서부터 본다(띠가 겹치면 안쪽 표). 개체 선택 테두리도 그린다. 새로 닿게 된 경로 둘을 함께 고침:
  셀 안 블록을 지우면 캐럿이 그 셀로(지워진 표 안을 가리키던 것) · 선택한 채 방향키는 그 블록의 컨테이너에서 이웃 문단으로
  (`Document.Blocks`만 봐서 캐럿이 움직이지 않았다). 셀 안 표 메뉴엔 "글자처럼 취급" 없음(최상위 표만 바뀐다).
  테스트 627 → 628, 반증 5종(셀 표 경계 없음 · 바깥 우선 · 삭제 후 캐럿 · 토글 제공 · 방향키 Document 한정) 전부 의도한 테스트만
  실패. ⚠️ 그릴 때의 기록 자체는 자동 검증 밖이다(테스트 호스트는 그리지 않아 사각형을 심는다) — 실기 확인 대기.
- **인라인 표 복사 → 인라인 붙여넣기**(사용자 결정): `CopyTableToClipboard` — 인라인 표는 그것 하나가 든 문단으로 담아
  `InsertDocumentAtCaret`의 한 문단 경로(`InsertInlinesAtCaret`)로 캐럿 위치에 붙는다. 블록 표로 담겨 문단을 가르던 것.
  개체 선택 · 뷰어 우클릭 · Ctrl+A 전체 선택(셀 블록이 인라인 표 전체일 때) 세 복사 경로가 쓴다. 테스트 628 → 629.
- **표를 셀 안에 붙여넣기**(사용자 질문): 포트는 **이미 된다** — `InsertDocumentAtCaret`가 셀의 블록 목록에 잇는다(규칙 #3·#4).
  테스트가 없어 고정만: 내부 스냅샷·외부 형식(RTF/HTML) 두 경로. 테스트 629 → 631, 반증(셀이면 평문 폴백) 2종 모두 실패.
  **상류는 안 됐다** — "중첩 표가 아직 안 그려진다(P4-2b)" 시절의 폴백이 남아 바깥 표 **뒤**에 붙었다. 상류에서 수정.

### 컨텍스트 메뉴·셀 선택 통일 (2026-09-13 결정) — 진행 중
대조에서 미뤄 둔 결정 3건을 사용자가 정했다. ① 선택+링크 우클릭 = 텍스트 메뉴(포트), 링크는 **포인터 아래 글자**로(상류)
② 서식 토글·링크 삽입은 항상 활성(포트) ③ **셀 선택 통일** — 끝점 파생 블록 + 한 셀 블록(F5·메뉴 "셀 선택"), Shift+방향키는
셀 단위로 넓힘, 드래그 뒤 클릭 = 캐럿(상류의 붙박이 셀 모드 폐기). 결정 전 측정 두 건: 포트 우클릭 링크 판정 반 글자 어긋남,
상류 Shift+방향키로 셀을 넘으면 칠한 블록과 Delete 범위 불일치.
- **1단계 — 우클릭 링크 판정(포트)**: `BuildContextMenuAt`가 캐럿 앞 글자(`CurrentLinkUri`)로 링크를 봤다 — 첫 글자 왼쪽 반은
  텍스트 메뉴, 끝 1.5px 밖은 링크 메뉴(측정). 선택이 없으면 포인터 아래 글자(`LinkHitAtPoint`)로 판정하고, 링크 위면 캐럿을 그
  글자 **바로 뒤**(`CaretJustPast`, 줄바꿈 지점이면 `AtLineEnd`)에 둬 캐럿 기준 동작(열기·편집·제거)이 같은 링크를 본다. 선택이
  있으면 그대로(선택·캐럿 기준). 테스트 631 → 633, 반증 3종(캐럿 배치 · 판정 · `AtLineEnd`) 전부 의도한 테스트만 실패.
- **2단계 — 셀 블록 통일(포트)**: 여러 셀 블록은 원래대로 끝점 파생(`CellBlockSelection` 하나를 렌더·명령이 공유). **한 셀
  블록** = 표지 `_cellBlockMark`(셀 + 그때의 `_selStart`/`_selEnd` **객체**) — 그 객체가 그대로 선택이고 셀 내용 전체를 덮을 때만
  유효(`MarkedCell`). 선택이 바뀌면 새 포인터라 저절로 풀리고, 같은 범위를 나중에 잡아도 되살아나지 않는다 — 끄는 코드가 없다.
  진입 F5(`TryCellBlockKey`, 단축키 표엔 힌트용 `SelectCell`)·표 메뉴 "셀 선택". Shift+방향키는 블록이면 셀 단위(`ExtendCellBlock`
  — 앵커 고정, 활성 모서리가 병합 폭 너머로 한 칸, 앵커로 돌아오면 한 셀 블록, 가장자리에서 정지). `SelectedCellRange`에는 표지
  분기를 넣지 않았다 — 호출부(병합·셀 복사·셀 배경)가 한 셀이면 캐럿 셀로 대신해 결과가 같다(관찰 불가 코드).
  테스트 633 → 644(`ControlCellBlockTests` 11), 명령 퍼즈에 F5·Shift+방향키 동작 추가 → **600시드 클린**. 반증 6종(동일성 검사 ·
  표지 무시 · 병합 폭 · 앵커 복귀 · 가장자리 · F5) 전부 테스트에 걸림. ⚠️ `OnEditorKeyDown` → `TryCellBlockKey` 배선은 자동
  검증 밖(키 이벤트를 만들 수 없다) — 실기 확인 대상.
- **2단계 — 셀 블록 통일(상류)**: 상류의 모드 플래그를 같은 표지 모델로 교체(측정한 Shift+→ 불일치 수정 포함), F5·Shift+방향키,
  끌기 뒤 클릭 = 캐럿. 상류는 렌더러가 `SelectedCellRange`를 읽으므로 표지 분기를 거기 둔다(포트는 `CellBlockSelection`) — 경로는
  다르고 규칙은 같다. 1×1 표 "전체"는 표지의 `whole`로 구분(상류의 표 통째 삭제 규칙 유지). 상류 테스트 977 → 984, 반증 11종.
  상류는 키 이벤트를 실제로 보낼 수 있어 `OnKeyDown` 배선까지 테스트가 지킨다.
- **3단계 — 메뉴 항목 수렴**: 상류가 포트 쪽으로 — 토글·서식 지우기·링크 삽입 항상 활성(상류 `SetHyperlink`가 선택 없으면 빈
  되돌리기만 쌓던 결함 수정 포함), 열 수 없는 링크의 "링크 열기" 비활성, "목록 제거", Ctrl+Shift+7(상류 994, 반증 8종). 포트는
  세로 가운데 영어 표기 "Center" → "Middle".
  - **미룬 것**: 상류 셀 배경색(편집 UI가 없다 — 모델·직렬화는 있다) · 상류 "셀 복사" 메뉴(F5 + Ctrl+C로 대신됨) · 포트 메뉴
    "이미지 삽입"(편집기에 창 핸들이 없다 — 툴바 `WindowHandle`을 빌려야). 상류 `ShortcutId`엔 `Find`·`FindReplace`·`InsertLink`도
    없다(상류 찾기 UI가 다르다 — 별도 대조 거리).
- **실기 후속 (2026-09-14)** — 실기에서 나온 셋, 전부 실기 확인 완료.
  - **링크 삽입 대화상자(양쪽)**: 입력칸에 포커스가 없었다 → 열리면 `https://` 뒤 캐럿, 닫히면 편집기로. 선택도 캐럿 단어도 없는
    곳에서 확인하면 링크가 "다음 입력"에 대기만 해 보이지 않았다 → `ApplyHyperlinkFromDialog`가 주소 자체를 링크 글자로 삽입
    (워드 방식). ⚠️ 상류 `InsertText`는 되돌리기 체크포인트를 쌓지 않아(타이핑 경로가 묶는다) 상류만 `PushUndo`가 필요했다 —
    테스트가 잡았다. 포트 646, 상류 998, 반증 5종.
  - **상류 셀 블록 복사**: F5 한 셀은 글자로, 여러 셀 블록은 **표 전체**로 복사됐다 → 칠한 사각형을 표로(`CellBlockAsTable`,
    포트 `Extract`와 같은 결과, 상류는 공개 API를 늘리지 않게 private).
  - **메뉴 밀도(포트)**: 첫 수정(여백 4/5)은 실기에서 "변화 없음" — **측정**하니 적용은 됐고(37 → 27px) 너무 적게 줄였을 뿐.
    행 높이는 글자 줄(16px)과 여백이 정하고 아이콘(15px)은 무관. 상류를 같은 방식으로 재니 10,2,10,2·18px(헤드리스) → 같은
    여백으로 22px. 모든 항목에 `Compact`로 한 번에(빌더가 기억할 필요 없게). 사용자는 아직 만족하지 않음 — 아이콘과 함께 재조정 후보.
  - **보류(사용자 결정)**: 공용 벡터 아이콘(권장안: MIT Fluent UI System Icons, 포트 `PathMarkup`에 소문자·C 곡선 추가 필요),
    표를 통째로 잡았을 때의 메뉴 통일, "목록 제거"·"셀 복사" 존폐.
- **의심 결함 둘 — 측정 후 수정 (2026-09-14)** (대조 때 코드만 읽고 적어 둔 것)
  - **포트: 인라인 표 셀의 Ctrl+A**가 셀 → 인라인 표 → **문서**로 바깥 표를 건너뛰었다(측정). 올라가기가 `TableCell` 부모만
    따랐다 → `EnclosingTableOf`(인라인 표 → 호스트 문단 → 셀 → 표, 상류와 같은 함수). 테스트 647, 반증(옛 올라가기) 실패.
  - **상류: 선택을 둔 채 표 우클릭**하면 캐럿만 누른 셀로 갔다(선택은 제자리 — 캐럿이 다른 셀에 그려지고 Shift+방향키가 거기서
    늘어났다). 선택이 있으면 캐럿을 두게(포트 방식) 고치고, 텍스트 메뉴의 "표" 하위 메뉴도 캐럿의 표로(`MenuCellTable`) — 행·열이
    캐럿 셀의 번호를 쓰므로 포인터 아래 표로 만들면 다른 표를 그 번호로 건드린다. ⚠️ 이 둘째 규칙은 첫 반증에서 테스트가 없어
    살아남았고, 두 표 사이 우클릭 테스트를 더해 잡혔다. 상류 999 → 1000.
- **메뉴 통일 결정 반영 (2026-09-14)** — 원칙: 누른 대상(문단·표·그림)에 맞는 메뉴(사용자 결정).
  - **표를 통째로 잡았거나 셀 블록**이면 한 층 표 메뉴(상류 방식) — 포트의 짧은 개체 메뉴·셀 블록의 글자 메뉴를 대체.
    `BuildTableMenu` = 클립보드 + `AddTableStructureItems`(하위 메뉴와 공유). 셀 안 글자 편집 중이면 글자 메뉴 + "표" 하위 메뉴(유지).
  - 맞지 않는 항목은 **흐리게**(숨기지 않음) — 셀이 없으면 세로 정렬·셀 배경도 흐린 채 자리를 지킨다.
  - **"셀 복사"·"목록 제거" 제거** — F5 + 복사, 목록 토글로 대신.
  - 두 리포 테스트에 **같은 항목 순서**를 기대값으로(`TableMenuLabels`) — 메뉴가 갈라지면 한쪽이 빨개진다.
  - 결함 둘(이 작업 중 발견): 한 셀 블록의 셀 배경이 우클릭한 셀에 칠해졌다(`SelectedCellRange`는 한 셀 블록을 모른다 →
    `CellBackgroundTargets`가 `CellBlockSelection`으로). **빈 셀** F5는 길이 0이라 `HasSelection`이 거짓 → 우클릭이 블록을 풀었다
    (한 셀 블록을 선택으로 친다). 상류도 같은 뿌리(위치 비교 세 곳)라 같이 고침.
  - 포트 653(클립보드 13개는 OS 클립보드가 막혀 빨갛다 — `Set-Clipboard`도 실패, 환경), 상류 1005. 반증 8종.
  - **실기 후 조정(사용자)**: 테두리로 통째로 잡은 표는 셀을 정하지 않으므로 셀 항목을 흐리게(포트가 맞았다 — 상류는 테두리 옆 셀을
    잡았다; 포트도 띠가 격자 안으로 들어가 가장자리 셀이 잡힐 수 있어 셀 없음으로 고정). 셀 안 글자 메뉴에 "셀 선택"을 "표" 하위
    메뉴 바로 위로 꺼냄(`SelectCellItem`, 하위 메뉴는 행부터). 포트 655·상류 1007 — 클립보드가 풀려 전부 초록. 반증 4종 —
    포트의 "포인터 셀" 교란은 처음에 살아남았다(기존 테두리 테스트는 사각형을 문서 아래 멀리 심어 포인터 아래에 셀이 없었다) →
    띠를 실제 셀 위에 겹친 테스트를 더해 잡혔다.

### 줄 간격 HWP 기준 (2026-09-15, 상류 a599af9와 같은 변경) — 테스트 733 → 734
툴바는 HWP %를 보이고 주석은 "HWP % ÷ 100"이라 했지만 계산은 `비율 × 글자 크기 × 1.2`(Word 배수)라 160%가 ≈192%였다.
사용자 결정: HWP 기준으로 통일, 필드·API 유지, 기존 문서 모양 변화 감수, RTF 미설정은 160% 명시.
- `ResolveLineHeight` = 글자 크기 × 비율, 미설정은 `DefaultLineSpacing`(1.6). ≤1.0 무시 규칙 삭제.
- **DirectWrite Uniform은 인라인 개체 크기를 무시**(문서 확인) → 줄 상자보다 큰 그림·표가 든 비율 문단은 Uniform을 켜지 않는다
  (상류 Avalonia와 같은 함정·같은 해법). 캐럿의 "큰 인라인 개체" 판단은 필드 대신 `layout.LineSpacingMode`로 —
  `ParagraphHasCustomSpacing` 삭제(미설정도 이제 균일 간격이라 필드로는 판단 불가).
- RTF: `\sl` = 비율 × 200(Word 배수 ≈ HWP ÷ 1.2), 읽기 ÷200. 미설정 = `\sl320\slmult1` + `{\*\arsl}`.
- 테스트: 캐럿 이론 두 개의 1.0 → 1.2(HWP 100%는 글자보다 작은 상자라 "캐럿은 상자 안" 전제가 성립 안 함),
  RTF 기대값 `\sl320`, 새 `LineSpacing_IsHwpPercentOfFontSize_AndDefaultsTo160`.
- ⚠️ **하네스 함정**: 솔루션 빌드는 `bin\x64\Debug`에, `dotnet test <csproj> --no-build`는 `bin\Debug`를 읽는다 — 첫 실행은
  옛 dll로 "733 통과"를 냈다. 테스트는 `--no-build` 없이 돌릴 것.
- 클립보드 테스트(`ControlFeatureFlagTests`)가 간헐적으로 하나씩 빨갛다 — `AllowRemoteImagesOnPaste`를 이 브랜치에서 단독 3회
  돌리니 통과·실패·통과(같은 코드), main 2회는 통과. 줄 간격에 의존하지 않는 테스트라 OS 클립보드 환경으로 본다(확증은 아님).
- 실기(2026-09-16, 사용자): 큰 문제 없음, 단 "목록이 100%보다 넓다" — 목록 항목은 각각 문단이라 `Block.MarginBottom` 기본
  10px가 더해졌다. 사용자 결정으로 **문단만** 기본 아래 여백 0(`Paragraph` 생성자), 그림·표 10 유지, JSON `?? 0`·HTML
  `DefaultMarginBottom` 0. 기존 HTML 여백 테스트의 외부 문단 기대값 10 → 0.
- 실기 확인 대기(여백 변경 후): 목록·문단 사이 간격, 그림·표 앞뒤 간격, Word/한글로 RTF 붙여넣기 간격.

### 제목 서식을 글자 속성으로 · 뷰어 표 우클릭 (2026-09-12) — 테스트 608 → 623, 반증 14종
실기에서 나온 둘. ① 데모 H1에서 툴바가 "반응 없음": 굵게는 렌더러 강제(84cfbf9 결정의 대가), 10pt는 "서식 없음"으로 읽혀
제목 크기로 그려졌다(프로브로 측정 — 기울임·색·24pt는 모델에 들어갔다). 사용자 결정: **제목 설정 시 한 번 적용, 이후 변경은
그대로**. ② 뷰어에서 표 우클릭의 복사가 선택 없음으로 흐렸다 → 선택이 없으면 표 전체를 복사.
- **`HeadingStyle`**(Documents): 크기표 하나, `Retype`(본문↔제목·제목↔제목), 프리셋, 옛 문서 `Materialize`. 렌더러·보고·
  캐럿 크기·목록 기호에서 제목 강제를 걷어냈다. 서식 지우기는 제목 프리셋으로, 빈 제목 타이핑·Enter 분할도 규칙을 따른다.
- **옛 문서 호환은 표지로**: `FlowDocument.HeadingFormatsApplied`(internal, `Clone`이 옮김) + JSON `"HeadingFormat": 1`.
  변환은 **편집기가 받을 때만**. ⚠️ 첫 판은 `FromDto`에서 변환했고 `DocumentFuzzTests`의 자체 형식 무손실 검사가 첫 실행에
  478건으로 잡았다 — 직렬화기는 저장한 그대로 읽어야 한다. 쓰기 쪽 변환도 넣지 않은 이유: 복사 때 편집기가 새로 만드는 선택
  문서(표지 없음)가 클립보드 HTML/RTF에서 푼 굵게를 되살렸을 것이다.
- **HTML**: 제목 안 굵지 않은 글자는 `font-weight:normal`, 제목 크기와 다른 크기는 명시. 읽기가 `font-weight:normal`을 무시하고
  있었다 — Google Docs 붙여넣기(`<b style="font-weight:normal">`)가 전부 굵게 들어오던 뿌리. RTF는 제목 `\b` 강제 제거.
- **우클릭**: `BuildContextMenuAt(Point)`로 메뉴 만들기를 처리기에서 떼어 창에 올린 편집기로 좌표 시험(이미지 메뉴도 빌더로).
- **테스트** `ControlHeadingStyleTests` 14(보고 사례 · 수준 전환 · 본문 복귀 · 언두/리두 · JSON 2회 · 옛 파일 · HTML 2회 · RTF ·
  `font-weight:normal` · Enter 끝/중간/처음 · 빈 제목) + 뷰어 표 우클릭 1. 기존 3개는 새 동작으로 고쳐 씀. 퍼즈 **20000시드 통과**.
- **반증 14종 — 전부 의도한 테스트만 실패**: 편집기 변환 제거 · `Clone` 표지 누락 · JSON 표지 안 씀 · HTML normal 누락 · HTML
  크기 기준 10 · 읽기 normal 무시 · `SetHeading` 무서식 · 수준 전환 재굵게 · 빈 제목 평문 · Enter 꼬리 제목 서식 · 비운 제목 평문 run ·
  RTF 전부 굵게 · 뷰어 표 복사 선택 요구 · 서식 지우기 굵게 해제.
- 남은 한계: 모델이 "직접 고른 10pt"와 기본 10pt를 구분 못 한다(수준 전환 시 10pt 글자는 새 제목 크기로) · 제목으로 끌어오는
  병합(Backspace)·붙여넣기는 들어온 글자 서식 그대로 · 편집기 없이 옛 파일을 HTML/RTF로 바꾸면 제목이 글자 속성 그대로.
- 뷰어 표 우클릭이 **아예 안 떴다**는 보고의 원인은 코드에서 못 찾았다 — 좌표 시험은 메뉴를 만든다. 이 변경 뒤 실기에서
  메뉴가 뜨고 복사가 한글에 표로 붙여넣어졌다(2026-09-13).
- ✅ 실기 확인 완료(2026-09-13): 제목 굵게 해제·10pt·수준 전환 · 뷰어 표 우클릭 복사/모두 선택.

### 대조: 컨텍스트 메뉴 · 셀 선택 (2026-09-12) — WinUI 결함 3건 수정, 테스트 603 → 608, 반증 4종
상류 `RichEditor.ContextMenu.cs`와 줄 단위 대조. 현지화 표는 **기계적으로** diff(키 차이: 우리만 `CellBackground`·
`CopyCell`·`RemoveList`, 상류만 `SelectCell`; `VAlignCenter` 영문이 Center↔Middle).
- **수정(WinUI)**: 전체 서식 메뉴의 굵게·기울임·밑줄·취소선이 일반 항목이라 체크를 못 보였다 → 체크 항목 + 아이콘 유지
  (`BulletToggle`에 아이콘 인자) · "표" 하위 메뉴 제목만 14px · 읽기 전용 인라인 표 우클릭 = 빈 플라이아웃 → "복사"가 맨 위.
  - ⚠️ 첫 수정이 전체 모드의 네 아이콘을 **지웠다**(`BulletToggle`에 아이콘 슬롯이 없었다) — 자기 변경 감사에서 발견.
- **테스트** `ControlContextMenuTests` 5 — 빌더를 표시와 분리(`BuildInlineTableMenu`, `BuildTextMenu`/`BuildTableSubmenu`
  internal). 글자 크기는 상수 대신 **메뉴 첫 항목과 같은지**를 재귀로 — 다음에 빠뜨리는 항목도 잡는다.
- **반증 4종 — 전부 의도한 테스트만 실패**: 표 제목 FontSize 제거 · 굵게 체크를 false로 · 굵게 아이콘 제거 · 인라인 표 복사
  제거. 첫 판의 굵게 반증은 슬림 모드 줄과 **두 곳에서 일치**해 스크립트 가드가 건너뛰었다(유일 일치 검사가 제 몫을 함).
- **남긴 차이(결정 필요)**: 선택 영역이 있을 때 링크 위 우클릭(우리=텍스트 메뉴, 상류=링크 메뉴) · 서식 토글/링크 삽입의 활성
  조건(우리=항상, 상류=선택 필요) · 셀 선택 모델(우리=끝점 파생, 상류=명시적 셀 모드 + "셀 선택"). 상류 의심 결함:
  Shift+방향키로 셀을 넘으면 `ApplyCaretSelection`이 셀 모드를 끄는데 렌더러는 블록으로 칠한다 → Delete·서식은 선형
  (코드 판독, 미재현).
- 실기: 표 하위 메뉴 글자 크기 ✅ 확인(2026-09-12). 전체 서식 모드 체크 표시·읽기 전용 인라인 표 복사는 미확인(데모 샘플에
  인라인 표가 없다).

### 벡터 PDF 내보내기 — Microsoft Print to PDF (2026-09-12) — 구현, 테스트 598 → 603, 반증 3종
벡터 인쇄 뒤 남은 것: `SavePdf`는 여전히 비트맵 PDF였다. 선택지 셋(투명 글자 층 · 자체 벡터 PDF 작성기 · Windows PDF
프린터) 중 **Windows PDF 프린터**로 — 새 의존성이 없고 벡터 인쇄의 페이지 그리기를 그대로 쓴다. 폐기(삭제)안은 사용자가
철회했고, 상류는 크로스플랫폼이라 Skia PDF로 따로 간다(상류 PR #29).
- **프로브 먼저**: XPS 인쇄 API(`IPrintDocumentPackageTargetFactory`)로 "Microsoft Print to PDF" 작업을 만들고 작업 출력을
  HGLOBAL 스트림으로, Win2D 공유 장치 뒤의 `ID2D1Device`로 인쇄 컨트롤을 만들어 페이지를 넣었다. 대화상자 없음, 작업 인쇄
  티켓 불필요. 첫 시도는 `AddPage`가 `D2DERR_WRONG_STATE` — **Win2D는 D2D 명령 목록을 게으르게 닫는다**(이미지로 처음 쓸
  때) → 직접 `Close` 후 `AddPage`. 결과 PDF 1.7, 98.7KB, `FontFile2` 2개 + ToUnicode, 그림 0, `MediaBox` = 넘긴 페이지 크기.
  **`Close` 시점에 스트림에 전 바이트가 있었다** — 폴링·스풀러 대기 불필요.
- **구현** `WindowsPdfPrinter`: 같은 파이프라인을 함수 포인터 COM 호출로(AOT). 페이지는 `WithPrintPages`/`DrawPrintPage`.
  프린터·스풀러가 없으면 null → `SavePdf`는 비트맵 PDF.
- **테스트** `VectorPdfExportTests` 5 — 검색 가능한 글자(라틴·한글) · 용지 = 페이지 · 쪽 수 · `SavePdf`가 벡터 경로 · 없는
  프린터는 null. 프린터가 없는 기계에선 건너뛴다.
  - ⚠️ 첫 판의 건너뛰기는 **결과가 null이면** 건너뛰었다 — 벡터 경로가 깨져도 초록 "건너뜀"이 됐을 것이다. 프린터 존재를
    제품 코드와 따로(winspool `OpenPrinter`) 확인하고, 있는데 null이면 실패로. 반증 P2(명령 목록 안 닫기)가 이제 실패한다.
  - ⚠️ 테스트 파서가 틀렸던 것 하나: Flate 스트림만 읽었는데 이 프린터는 ToUnicode를 **압축하지 않는다** — 한 글자도 못 읽었다.
- **반증 3종 — 전부 의도한 테스트만 실패**: `SavePdf`가 벡터 경로 건너뜀 · 명령 목록 안 닫기 · 폭·높이 뒤바꿈.
- ✅ 실기 확인 완료(2026-09-14): AOT 게시본(경고 0, 15.1MB, 관리 DLL 없음)의 툴바 내보내기 → PDF — 글자 선택·한글·용지.

### AOT 인쇄 대화상자 · 벡터 인쇄 · 툴바 벡터 아이콘 (2026-09-12) — 구현, 테스트 593 → 598, 반증 6종
빌드 0/0, **598/598**(작업 중 OS 클립보드가 막혀 클립보드 경로 11개가 한때 빨갰다 — 풀린 뒤 전부 통과).
`ToolbarVectorIconAndPrintTests` 5. 벡터 인쇄 결과물(글자 선택 가능 여부)과 아이콘 모양은 실기 확인 대기.
- **실기 (2026-09-12, 사용자)**: JIT 데모와 **AOT 게시본**(프로세스 경로로 확인) 둘 다 인쇄 대화상자가 열리고 미리보기가
  문서를 그렸다. 실제 출력(스풀러까지)은 아직 미확인.
- **AOT 인쇄**: `ShowPrintUIAsync`가 AOT에서 `false`로 물러나던 원인은 인쇄 시스템이 아니라 CsWinRT 투영이었다 —
  `ShowPrintUIForWindowAsync`의 결과 `IAsyncOperation<bool>` 변환이 리플렉션을 요구하고, 예외가 대화상자가 뜬 **뒤에**
  났다. `IPrintManagerInterop`을 COM vtable로 직접 부르고 반환 작업도 vtable로 읽는다(`IAsyncInfo.Status` 폴링 →
  `GetResults`). JIT·AOT 한 경로. 라이브러리에 `AllowUnsafeBlocks`(함수 포인터용). 빌드 0/0, 593/593, 데모 AOT 게시
  성공(IL2xxx/IL3xxx 경고 0, 15.5MB).
  - ⚠️ **실기 미확인**: 대화상자·미리보기·실제 인쇄는 자동 검증이 없다. JIT 데모와 AOT 게시본
  (`samples/WinUIRichEditor.Demo/bin/win-x64/publish/WinUIRichEditor.Demo.exe`) 둘 다 사람이 봐야 한다 — AOT는
  "렌더되지만 동등하지 않다"(`LineMetrics` 전례).
  - 데모 툴바 페이지 인쇄: PDF 직행 → "대화상자 먼저, 안 되면 PDF"(보기 페이지와 같게).
- **벡터 인쇄**: 실기에서 드러난 한계 — 대화상자는 뜨지만 결과가 **150DPI 그림**이었다(PDF 프린터 출력에 글자 없음).
  Win2D `CanvasPrintDocument`로 바꿔 렌더러가 프린터 세션에 직접 그린다. 페이지 그리기를 `DrawPrintPage`로 떼어 호출자의
  변환 **위에 합성**하게 했다(용지 맞춤 축소가 그 위에 올라간다) — `ThePrintPageDrawer_…` 테스트가 고정. 인쇄 이벤트가
  UI 스레드 밖에서 오면 지연(deferral)을 쥐고 UI 스레드로 옮긴다. `SavePdf`는 여전히 이미지 PDF(글꼴 내장 PDF 작성은 별도 큰 일).
- **아이콘**: 처음엔 Segoe `E898`/`E896`으로 바꿨으나 실기에서 상류 그림과 **다른 모양**(막대 화살표)이었다 → 툴바 17개를
  상류의 경로 그림으로 직접 그린다(`ToolbarIcons.CreateVector`, 파서 `PathMarkup`). B/I/U/S는 모양 준 글자. 메뉴는 Segoe 유지.
  - ⚠️ 첫 판의 비활성 흐림은 `IsEnabledChanged`에 걸었다가 테스트가 잡았다 — 로컬 값 설정에 동기로 오지 않는다(트리 밖에선
    아예 안 온다). `RegisterPropertyChangedCallback(IsEnabledProperty)`로.

### 감사: 캐럿 서식 보고 (2026-09-12) — 완료, 테스트 571 → 593, 결함 4건 + 같은 뿌리 2 + 동작 결정 3
"관찰이 0인 공개 멤버" 스캔의 다섯 덩어리 중 하나. `CaretFormat`의 `Align`·`Heading`·`Quote`·`Strike`와 `SetFontFamily`
등이 테스트 참조 0이었다. 검사 기준 — **오라클**: 캐럿 보고는 툴바가 "다음 타이핑이 쓸 서식"과 "화면"에 대해 하는
주장이다. 그러니 캐럿 위치마다 보고 = 거기서 친 글자의 서식이어야 한다.
- **실측(일회용 프로브)**: 이미지 옆 4개 위치에서 보고 ≠ 타이핑(보고는 문단 **마지막** run, 타이핑은 서식 없는 새 run) ·
  굵은 제목이 "굵게 아님" · 링크의 Ctrl+U가 화면 변화 없이 숨은 플래그만 뒤집음 · 링크 끝 타이핑이 링크를 늘림 ·
  호스트 기본 크기 14에서 제목 속 `ClearFormatting`이 H1을 20 → 14로.
- **수정**: `TypingSource` 한 규칙을 삽입·보고·캐럿 높이·서식 복사가 공유한다. `RunAtOffset`의 "마지막 run" 폴백을
  없앴다 — 이것이 `CurrentLinkUri`(이미지 옆에서 먼 링크 반환)와 이미지 앞 캐럿 높이의 뿌리이기도 했다. 강제 서식은
  `DrawnBold`/`DrawnUnderline`/`DrawnForeground`로 렌더러와 보고가 공유한다(`DrawnRunSize`와 같은 짝, 규칙 1).
- **테스트**: `ControlCaretFormatTests` 21(12개 레이아웃 × 모든 캐럿 위치 스윕 · 이미지 옆 규칙 · 링크 경계·이음매 ·
  `CurrentLinkUri` · 강제 서식 토글 · `ClearFormatting` · 보류 서식 미리보기) + `ControlCaretHeadingTests`에 이미지 앞 캐럿 높이 1.
- **반증 15종 — 전부 의도한 테스트만 실패**: (15번째는 상류 백포트 PR #28에서 되돌려 받은 것 — 캐럿 단어를 타이핑
  서식으로 판단하는 교란을 잡는 테스트가 양쪽에 없었다. `CtrlU_AtALinksEnd_LeavesTheLinkAlone`가 잡는다.) 삽입·보고 각각 `TypingSource` 무시 · `RunAtOffset` 마지막 run 폴백 복원 ·
  캐럿 높이 폴백 제거 · 제목 굵게 run 보고 · 굵게/밑줄 강제 판정 제거(각각) · 링크 항상 연장 · 링크 시작에서 합류 ·
  `ClearFormatting`이 `DefaultFontSize` · 미리보기 복제본 부모 없음 · 링크 색 미보고 · 쪼개진 링크 이음매 무시 ·
  "하나라도 강제면 멈춤"(`All`→`Any`).
  ⚠️ 첫 12종으로는 **섞인 선택 테스트 둘**(제목+본문 Ctrl+B, 링크+본문 Ctrl+U)과 링크 시작 경로가 어느 교란에도 죽지
  않았다 — 그 둘이 지키는 것은 "섞여 있으면 멈추지 않는다"이므로 `All`→`Any` 교란을 더해 확인했다.
- ~~⚠️ **상류도 같은 뿌리일 가능성**(정독, 미측정)~~ → **상류는 2026-09-12에 이미 측정·수정**했다(`TypingSource` 한 규칙,
  제목 굵게를 그려진 대로 보고, 링크 끝 타이핑 = 평문 — 상류 `CaretFormatReportTests`, 이 포트의 테스트를 이식). 이 메모가
  오래됐던 것. **2026-09-14 재측정**: 상류 스윕에 없는 배치 13개(맨 앞 이미지 둘 · 줄 안 `\n` · 빈 run 사이 · 링크-이미지-링크 ·
  이미지만 · 제목 둘) 57개 위치에서 "보고 = 그 자리에 친 글자" **불일치 0**. 측정이 공허하지 않은지는 굵게 보고를 `false`로
  깨서 확인(22곳 불일치로 잡힘). 측정 파일은 지웠다.

### 감사: 제목 속 캐럿 크기 (2026-09-12) — 완료, 테스트 568 → 571, 결함 1건
제목 적용 시 직접 지정한 크기를 유지하기로 한 결정(결정 사항 절)의 뒷면이다. 렌더러는 그런 run을 **자기 크기로**
그리는데(`DrawnRunSize`), 캐럿 높이·baseline이 쓰는 `RunFontSizeAt`만 제목 안의 모든 run에 **제목 크기**를 돌려줬다.
- **실측(수정 전, H1)**: 직접 지정한 36pt run의 캐럿 32.0 — 본문의 같은 run은 57.6. 12pt run의 캐럿도 32.0으로, 자기
  줄 상자(21.3)보다 컸다. 무서식 run(→20pt)은 원래 맞았다.
- **수정**: `RunFontSizeAt`이 렌더러의 규칙 `DrawnRunSize`를 쓴다 — 캐럿 서식이 이미 공유하던 그 헬퍼(규칙 1).
- **테스트** `ControlCaretHeadingTests` 3 — 공식이 아니라 **기준과 비교**: 제목 속 run의 캐럿 = 본문 속 같은 run의
  캐럿, 그리고 캐럿 ≤ 줄 상자. 무서식 run이 제목 크기를 받는 경우도 고정.
- **반증 2종**: 옛 동작(제목 크기 우선) → 36/12pt 두 케이스만 옛 측정값 32.0으로 실패. run 크기만 보기(제목 무시) →
  무서식 케이스만 실패(16.0 vs 32.0).
- ⚠️ **상류는 반대 방향이었다 — 측정 후 수정, 상류 PR #27**(#26 위): 상류 `CaretTextHeight`는 제목을 보지 않고
  저장된 run 크기만 써서 무서식 제목에 10pt 캐럿이 섰다(실측 H1 19.0 vs 본문 20pt 29.1). 본문에선 캐럿이 줄
  상자로 잘려 안 보였다. 같은 클램프 때문에 제목보다 **작은** 명시 크기로는 판별이 안 되어(12pt 케이스가 공허했다)
  상류 테스트는 28pt를 쓴다. 포트의 12pt 케이스는 포트 캐럿에 그런 클램프가 없어 판별된다(반증에서 실패 확인).

### 상류 백포트 묶음 (2026-09-12) — 완료, 상류 PR #26 (`890849d`)
아래 네 라운드(편집 명령 · 기능 플래그 · 문서 API 래퍼 · 하이퍼링크)의 "상류 백포트 후보"를 상류에 옮겼다.
상류 테스트 **889 → 915**, 반증 18종 전부 의도한 테스트만 실패. 각 절의 후보 표시는 완료로 바꿨다.
- **옮긴 것(#26)**: 캐럿 서식의 크기 보고(`DrawnRunSize`) · 로드 시 서식 복사 해제 · Tab 자동 링크 · 괄호 짝
  (`TrimUrlTail`) · JSON/패키지 형태 검사 · `document.json` 없는 zip 거부 · 페이지 설정 호스트 기본값 ·
  붙여넣기·`InsertHtml`의 `AllowImages`/`AllowTables` 적응.
- **이미 상류에 있던 것**: Word 방식 토글 · 병합 셀 행/열 삽입 위치 — 상류 `c90cda5`(PR #25)가 먼저 옮겼다.
- ⚠️ **두 리포가 갈라진 곳**: 제목 적용 시 run 크기 — 상류는 **본문 기본값으로 초기화**(`c90cda5`), 포트는 사용자
  결정으로 **직접 지정한 크기를 유지**(결정 사항 절). 묶음은 이 차이를 건드리지 않았다.
- 상류 쪽 알려진 공백: 상류 스위트엔 실제 클립보드가 없어 붙여넣기 세 지점의 배선은 검증 밖(적응 로직은 `InsertHtml`로).

### 감사: 하이퍼링크 (2026-09-12) — 완료, 테스트 530 → 568, 결함 4건
빌드 0/0, **568/568**(작업 중 OS 클립보드가 다시 막혀 클립보드 경로 11개가 한때 빨갰다 — 풀린 뒤 전부 통과). 상세는 CHANGELOG.

같은 기준의 네 번째 축. `AutoLinkOnType`·`OpenLinkAtCaretAsync`·`EditHyperlinkAsync`와 클릭 경로가 테스트 참조 0이었다.

- [x] `ControlHyperlinkTests` 38 — 상류 `Round2BackportTests`의 자동 링크 3 이식 + 자동 링크 경계 · 실행 허용 판정
      (`ms-msdt:`·`search-ms:`·`ms-settings:`·`file:`·경로·`javascript:`·`mailto:` 거부) · 메뉴 "링크 열기" 활성 상태 ·
      **창에 호스팅한 에디터에서 클릭 경계**(링크 양끝 안팎, 문단 끝·시작, 자동 줄바꿈 줄 끝, 링크 자체의 줄바꿈, 문단 사이 틈).
- **런처는 테스트에서 부르지 않는다** — 실행이 걸린 판정(`IsLaunchableLink`)과 클릭 대상 판정(`LinkAtPoint`)을 시험한다.

#### 결함 4건 (전부 상류와 대조)
- **문서 속 링크를 스킴 검사 없이 실행했다(보안, 포트만)** — `OpenUriAsync`가 `Uri.TryCreate`만 보고 **아무 스킴이나**
  Windows 런처에 넘겼다. 링크 주소는 HTML `href`·RTF `HYPERLINK`에서 값 그대로 들어오므로, 붙여넣은 페이지나 받은 파일의
  `ms-msdt:`(Follina 핸들러)·`search-ms:`·`ms-settings:`·앱 전용 프로토콜이 Ctrl+클릭 한 번 — 읽기 전용 뷰어에서는 일반 클릭
  한 번 — 에 확인 없이 실행됐다. **상류는 이미 http/https만 연다**(`OpenUrl`) — 같은 규칙으로 수렴했다(`mailto:`도 열지
  않는다, 상류와 동일). 컨텍스트 메뉴의 "링크 열기"는 열 수 없는 링크에서 비활성.
- **링크 클릭 판정이 반 글자 어긋났다(포트만)** — 호버·Ctrl+클릭·읽기 전용 클릭이 "캐럿 **앞** 글자의 런"을 봤는데,
  클릭이 만드는 캐럿은 **가장 가까운 경계**다. 실측: 링크 첫 글자 1.5px 안 → 링크 아님, 링크 끝 1.5px **밖** → 링크.
  상류는 문자를 히트테스트한다(`IsInside`). `LinkRunAtPoint`가 캐럿이 나온 **같은 레이아웃**에서 포인터 아래 글자를 구한다
  (포인터가 캐럿 왼쪽이면 앞 글자, 오른쪽이면 캐럿의 글자, 그 글자가 다른 줄이면 없음 — 규칙 #1 유지).
- **Tab 키가 자동 링크를 걸지 않았다** — `AutoLinkOnType` 계약은 공백·탭·Enter인데, Tab은 공백 넷을 넣고 `InsertText`는
  한 글자 공백만 자동 링크한다. 같은 언두 그룹 안에서 링크를 건다.
- **괄호로 끝나는 URL이 잘렸다(공유)** — 위키백과 `…/Foo_(bar)`가 `…/Foo_(bar`로 링크됐다(다른 페이지). 닫는 괄호는
  **짝이 모자랄 때만** 뗀다(`TrimUrlTail`) — `(see https://x.com)`의 `)`는 여전히 떨어진다.

**그대로 옳았던 것(실측)**: Enter · 괄호 속 URL · 끝의 마침표/쉼표 · 쿼리·조각. `localhost`(점 없는 호스트)·`mailto`는
의도대로 링크하지 않는다. Undo 한 번에 공백과 링크가 **함께** 사라진다(상류와 같다 — Word는 링크만 먼저 되돌린다. 고정만 함).

#### 반증 — 8종 전부 의도한 테스트만 죽었다
스킴 검사 제거 · 메뉴 항상 활성 · 닫는 괄호 무조건 제거 · Tab 자동 링크 제거 · 옛 offset-1 판정 · 새 판정의 가드 셋(줄 끝 /
세로 위치 / 줄 시작) 각각.
> **H7·H8(세로 위치·줄 시작 가드)은 처음에 못 잡았다** — 가드가 공허해서가 아니라 **테스트가 그 경우에 닿지 못해서**였다:
> 문단 끝·시작에서는 다른 조건이 먼저 답한다. 도달 가능한 경우 — **링크 자체가 줄바꿈될 때 두 번째 줄 왼쪽 여백**,
> **두 문단 사이 틈** — 를 테스트로 만들자 잡혔다. (H6 패턴은 `'\n'` 따옴표 문제로 두 번 미적용 — 스크립트 문제.)

#### 알려진 공백
- 실제 실행 배선(`OpenUriAsync` → 런처)과 Ctrl+클릭 이벤트 경로는 자동 검증 밖이다(런처를 부를 수 없고 포인터를 주입할 수 없다).
- 텍스트 메뉴 쪽 "링크 열기"의 활성 상태는 테스트가 없다 — 링크 메뉴(`BuildLinkMenu`)만 고정했다.

#### 상류 백포트 — ✅ 완료 (상류 PR #26)
- `TrimUrlTail`(괄호 짝)과 **Tab 자동 링크** — 상류 `TryAutoLink`/`HandleTab`가 글자 그대로 같았다. (스킴 허용 목록과
  문자 히트테스트는 **상류가 이미 나았고 포트가 수렴**한 것.)

### 감사: 문서 API 래퍼 (2026-09-12) — 완료, 테스트 506 → 530, 결함 1건 + 동작 결정 3
빌드 0/0, **530/530**. 상세는 CHANGELOG.

같은 기준의 세 번째 축. `LoadJson`·`LoadJsonAsync`·`ToJson`·`ToJsonAsync`·`SavePackageAsync`·`LoadPackageAsync`·
`ToRtf`·`DocumentChanged`가 **테스트 참조 0**이었다. 포매터 자체는 왕복·모델 퍼즈로 두텁게 검증되지만, 그 위의 래퍼 —
**사용자 파일을 지키는 계약**(문서가 아닌 입력은 보고하고, 열린 문서는 그대로 둔다) — 은 `LoadRtf` 하나만 검증돼 있었다.

- [x] `ControlDocumentApiTests` 24 — 상류 `RichEditorControlTests`의 JSON 왕복 4 이식 + 패키지 왕복, 그리고 거부될 때
      열린 문서가 **같은 인스턴스·같은 텍스트·언두·수정 표시까지** 그대로인지(JSON 5 + 비동기 1 + 패키지 5), 로드가
      초기화하는 것(이력·수정 표시·`DocumentChanged` 1회·서식 복사·대기 서식), 페이지 설정의 출처(아래).

#### 실측 (일회용 프로브 — 가설 2개 반증, 3개 확인)
- **계약대로였던 것**: 배열·빈 문자열·잘린 JSON → `JsonException`, 무작위 바이트·**잘린 패키지**·빈 스트림 →
  `InvalidDataException`, 모두 열린 문서 유지. 잘린 zip이 문서화되지 않은 예외를 낼 거라던 가설은 틀렸다.
- **열린 문서를 날린 것**: `{}`·**다른 앱의 JSON**(`package.json` 모양)과 **`document.json` 없는 zip**(`.docx` 모양)은
  예외 없이 **빈 문서로 교체 + 언두 삭제 + "저장됨" 표시** — 다음 저장이 원본을 빈 문서로 덮어쓴다. 상류도 같은 코드다.
- **새는 것**: 서식 복사가 로드 뒤에도 켜진 채였고, 페이지 설정이 **직전 문서에서 다음 문서로** 넘어갔다.

#### 동작 결정 3건 (사용자, 2026-09-12)
- **우리 형식이 아닌 JSON은 거부** — `Blocks`가 없는 객체는 `JsonException`. 우리 직렬화기는 빈 문서에도 `Blocks`를 쓰므로
  이것이 표식이다(DTO 기본값을 null로 바꿔 "없음"과 "비어 있음"을 구분). 리터럴 `null`은 문서화된 대로 빈 문서.
  **에디터 경로(`LoadJson`/`LoadJsonAsync`/`LoadPackageAsync`)만** 엄격하다 — 공개 `DocumentSerializer.Deserialize`는 관대한 채다.
- **`document.json` 없는 zip은 거부** — `DocumentPackage` 수준에서 `InvalidDataException`(선택지대로 "이미지만 든 컨테이너도
  연다"는 주석을 정정). 우리 `Save`는 항상 `document.json`을 쓴다.
- **페이지 설정은 호스트 기본값에서 시작** — 설정 없는 문서와 새 문서(`Clear`)는 호스트가 코드로 정한 값에서 시작하고, 직전
  문서의 값은 넘어오지 않는다. 문서에서 적용된 값(`_syncingPageSetup`)과 **툴바 용지·방향 콤보**(`EditDocumentPageSetup`
  — 열린 문서의 편집)는 호스트 기본값이 아니다.
  > ⚠ **속성 단위로 기록한다.** 페이지 DP의 콜백은 `DefaultFontSize` 같은 무관한 DP와 공유된다 — 거기서 모든 페이지
  > DP를 스냅샷하면 A5 문서를 연 채 호스트가 글꼴 크기만 바꿔도 A5가 호스트 기본값이 된다. 반증 D10이 그 판을 잡는다.

#### 결함 1건
- **서식 복사가 문서 교체를 넘어 켜진 채였다** — 새 문서의 다음 선택에 **이전 문서의 서식**이 칠해진다. 문서 교체
  (`OnDocumentAssigned`)에서 서식 복사와 대기 서식을 함께 지운다(상류 `ResetInteractionState`는 대기 서식을 지운다).
  > 대기 서식은 프로브에서 **넘어오지 않았는데**, 로드가 지운 게 아니라 프로브의 `FocusDocumentEnd`(캐럿 이동)가 지운
  > 것이었다. 테스트는 캐럿을 움직이지 않고 로드 직후 입력한다 — 움직이면 초기화를 가린다.

#### 반증 — 12종 전부 의도한 테스트만 죽었다
형태 검사 우회(`LoadJson`/`LoadJsonAsync`/패키지 각각) · 형태 검사 무력화 · DTO 기본값을 `new()`로(신호 설계 자체) ·
`document.json` 없는 zip 허용 · 서식 복사/대기 서식 초기화 제거 · 현재값 채택으로 되돌림 · 스냅샷 기록 · 툴바의 "문서
편집" 표시 제거 · 호스트 기본값 기록 제거.
> **반증 스크립트의 함정 두 가지(제품이 아니라 스크립트)**: ① 소스가 **CRLF**라 `\n`으로 쓴 perl 패턴 3개가 적용되지
> 않았다(`\r?\n`으로). ② 테스트 이름 추출 정규식이 인자 속 괄호(`(a .docx, say)`)에서 끊겨 "잡혔는데 이름 없음"으로
> 보였다 — 출력 원문에는 의도한 테스트의 실패가 그대로 있었다. **"PATCH DID NOT APPLY"와 "이름 없음"은 결과가 아니다.**

#### 상류 백포트 — ✅ 완료 (상류 PR #26)
- 에디터 로드 경로의 JSON 형태 검사 · `document.json` 없는 zip 거부 · 페이지 설정 호스트 기본값 · 로드 시 서식 복사 해제.
  상류는 비동기 로더가 모델을 UI 스레드에서 만들어(규칙 #8) 형태 검사를 파싱 직후 `FromDto` 전에 넣었다. 상류 테스트
  `FlowPackage_ZipWithoutDocument_ReturnsAnEmptyDocument`는 `_Throws`로 뒤집었다.

#### 다음 (같은 기준)
- 하이퍼링크(`AutoLinkOnType` 경계) — ✅ 완료 · 제목 안 명시 크기 런의 캐럿 크기 · 상류 백포트 묶음 — ✅ 완료(#26).

### 감사: 기능 플래그 게이트 (2026-09-12) — 완료, 테스트 461 → 506, 결함 4건 + 동작 결정 1
빌드 0/0, **506/506**. 상세는 CHANGELOG.

같은 기준(공개 멤버 참조 0)의 두 번째 축. `Allow*` 7종이 코드 약 63곳에서 분기하는데 테스트 참조가 0이었다 —
게이트가 막지 못해도 **증상이 없는** 축이다(기능이 계속 동작할 뿐). 플래그 표면은 상류 `PublicAPI.Shipped.txt`와
기계적으로 동일했다.

- [x] `ControlFeatureFlagTests` 45 — 상류 `FeatureFlagTests` 8 + `ImageLimitTests` 5 이식, 그리고 양쪽 다 0이던 것:
      이미지 삽입 진입점 3(+대조군 3) · 찾기 단축키(+대조군) · **개인정보 게이트를 세어서 판정** · 툴바 반영 · 붙여넣기 적응.
- [x] **개인정보 게이트는 원래 옳았다(측정).** 원격 이미지: 루프백 `TcpListener`로 **접속 수**를 셌다 —
      `LoadHtmlAsync`와 **실제 클립보드 붙여넣기** 모두 플래그를 끄면 0회, 켜면 1회 이상(대조군 — 이게 없으면 "이미지 없음"은
      요청했다가 실패한 것과 구분되지 않는다). 로컬 파일: TEMP 밖 PNG는 막힌다.

#### 결함 4건 (전부 상류와 대조)
- **블록 이미지 삽입이 `AllowImages`를 보지 않았다** — `InsertImageBlock`과 그 별칭 `InsertImageBytes`. 인라인 판만 봤다
  (쌍의 반쪽). 붙여넣기는 **호출부가** 먼저 거르므로 가려져 있었고, 공개 API로는 이미지가 그대로 들어갔다. 상류는 막는다.
- **`AllowLocalFileImages=false`여도 `LoadHtml`/`InsertHtml`이 %TEMP% 파일을 읽었다** — 포트가 Word/HWP 붙여넣기용으로
  넣은 TEMP 예외가 파서의 **모든 호출자**에 적용됐다(다른 앱의 임시 파일 포함). 공개 `ParseHtml`은 예외를 유지하고(기존
  테스트가 고정, 호스트가 의존할 수 있다) 주석에 명시했다. 에디터 경로만 내부 오버로드로 엄격하게 했다. 상류는 예외 자체가 없다.
- **툴바가 플래그 변경을 다음 입력 때까지 반영하지 않았다** — 플래그 DP에 변경 콜백이 없고 툴바는 `StatusChanged`에서만
  다시 읽는다. 이제 세 플래그가 바뀌면 `StatusChanged`를 올린다. 상류 툴바는 속성 변경을 직접 구독한다.
- **구분선 버튼이 플래그를 따르지 않았다** — 표·이미지를 모두 꺼도 보였다(컨텍스트 메뉴·상류 툴바는 숨긴다).

#### 동작 결정 — 붙여넣기와 `InsertHtml`에 섞인 이미지·표 (사용자 결정, 2026-09-12)
**측정**: 이미지·표를 끈 에디터에 HTML을 넣으면 인라인 이미지 · 블록 이미지 · 표 · 셀 속 이미지 **넷 다 그대로 들어왔다** —
리치 붙여넣기는 `AllowRichPaste`만 봤다. 결정: **이미지는 버리고, 표는 셀 순서대로 풀어 문단으로**(빈 셀은 빈 줄을 만들지 않고,
인라인 표는 셀 글자를 공백으로 잇는다).
- `AdaptToCapabilities`를 **네 지점**(앱 내부 스냅샷 · RTF · HTML 붙여넣기 · `InsertHtml`)에서 부른다. 공통 삽입부
  `InsertDocumentAtCaret` 안에 넣지 **않았다** — `DragText`도 거기로 들어오는데, 이미 문서에 있는 그림을 끌어 옮기는 순간
  지우게 된다. 문서 열기(`Load*`)도 적응하지 않는다(플래그는 **추가**를 막지, 기존 문서를 막지 않는다).
- 걸러서 아무것도 안 남으면 삽입하지 않는다 — 빈 언두 단계도 수정 표시도 없다.
- 상류는 앱 내부 **인라인** 붙여넣기에서 인라인 이미지만 버렸다 — ✅ **상류 PR #26으로 수렴 완료**(외부 붙여넣기는
  `InsertParsedDocument` 한 곳에서, 앱 내부 붙여넣기는 보관 목록의 복제본에 적응).

#### 반증
- 클립보드 무관 **9종, 전부 의도한 테스트만 죽었다**: 블록 이미지 게이트 · `InsertHtml` 적응 · 블록 이미지 규칙 · 인라인 이미지
  규칙 · 표 풀기 규칙 · TEMP 조건 · 플래그 알림 · 구분선 · 빈 결과 처리.
  > ⚠ **"빈 결과" 테스트의 첫 판은 공허했다** — 큰 그림(블록으로 파싱)만 넣었는데, 걸러내면 블록 목록 자체가 비어 기존
  > `Blocks.Count == 0` 검사가 먼저 걸린다. `emptied` 검사를 지워도 초록이었다. 빈 문단이 남는 **작은 인라인 그림**
  > 모양을 더하자 잡혔다.
- 클립보드 경로 **4종도 전부 의도한 테스트만 죽었다**: 붙여넣기 세 지점(스냅샷·RTF·HTML)의 적응 제거 — 지점마다
  자기 테스트 하나씩 — · 인라인 표 풀기 규칙(앱 내부 복사 테스트).

#### OS 클립보드가 막혔던 것 (2026-09-12, 해소)
실행 도중 모든 클립보드 쓰기가 실패했다 — 앞서 통과한 **기존 `ControlClipboardTests` 중 쓰는 테스트 6개**(이번 변경과
무관한 복사 전용 포함)가 실패하고 PowerShell `Set-Clipboard`도 실패했다. 사용자가 클립보드를 풀자 14/14로 돌아왔다.
> **다음에 클립보드 테스트가 한꺼번에 빨개지면** 코드보다 먼저 이 순서로 볼 것: ① 무관한 **복사 전용** 테스트도 실패하는가
> ② PowerShell `Set-Clipboard`/`Get-Clipboard`가 되는가(되지 않으면 환경) ③ 클립보드를 쓰는 앱(휴대폰과 연결·클립보드
> 관리자·원격 데스크톱). 시스템 서비스는 건드리지 말고 사용자에게 알린다.

#### 알려진 공백
- `DragText`가 적응을 **거치지 않는다**는 규칙은 테스트가 없다 — 드래그는 포인터 주입 없이 구동할 수 없다(로드맵 "포인터/키 배선").

#### 다음 (같은 기준)
- 문서 API 래퍼(`LoadJson`·`LoadHtml`·패키지)의 손상 입력 계약 · 하이퍼링크(`AutoLinkOnType`) · 제목 안 명시 크기 런의 캐럿 크기.

### 감사: 편집 명령 축 (2026-09-11) — 완료, 테스트 413 → 461, 결함 4건 + 동작 변경 1
빌드 0/0. 명령 퍼즈 **2000시드 클린**(표·크기 수정 후, 10분 35초), 이후 변경(Word 토글·제목 크기)까지
넣고 **400시드 클린**. 상세는 CHANGELOG.

**같은 방법(관찰이 0인 축)을 이번엔 공개 표면 전체에 기계적으로 돌렸다.** `PublicAPI.Shipped.txt`의 멤버
이름을 `tests/` 전체와 대조하니 **`RichEditor` 공개 멤버 107개가 테스트 참조 0**이었다. 가장 큰 덩어리는
서식 명령 약 25개였고, 이유는 구조적이었다 — **모델 퍼즈는 `FlowDocument`를 직접 편집하고 `RichEditor`
명령을 한 번도 거치지 않는다**(런타임을 못 띄우던 시절에 쓰였다). 상류 퍼즈는 명령을 구동한다.

- [x] `ControlCommandFuzzTests` — 명령 약 40종(키 동작·서식·목록·표 구조·삽입·언두/리두)을 `UiThread`
      위에서 랜덤 구동하고 매 단계 오라클 셋을 본다: ① **구조**(모델 불변식 + 정규화 규칙 #5 + Parent 체인 +
      캐럿·선택 도달성) ② **이력** — 문서를 바꾼 단계는 정확히 한 언두 단계다(Undo가 직전 모양, Redo가
      직후 모양) ③ **변경 추적** — `IsModified`와 `TextChanged`. CI 24시드 3초. `RICHEDITOR_CMD_FUZZ_SEEDS`로
      넓히고 `RICHEDITOR_CMD_FUZZ_ONLY=746,1035`로 특정 시드만 돌린다(2000시드 8분 → 1초).
- [x] `ControlFormattingCommandTests` 41 — 상류 `ParagraphCommandScopeTests` 이식 11 + 목록 토글의 인라인
      객체 **동일성** 2(상류 퍼즈의 발견) + 양쪽 다 0이던 것(캐럿 단어 대상 · 대기 서식 · 서식 복사 · 셀
      사각형 · 크기 사다리 · 하이퍼링크 · 읽기 전용이 23개 명령을 전부 거부) + Word 토글 규칙 13(아래).
- [x] `ControlTableCommandTests` 6 — 아래 결함 둘(캐럿이 피복 칸 · 병합 셀의 삽입 위치).
- [x] **반증.** 퍼즈 교란 7개 중 6개를 **24시드 안에** 잡았다: 체크포인트를 변경 뒤로 22/24 ·
      `SetModified` 제거 24/24 · `TextChanged` 제거 24/24 · 블록 삽입이 꼬리 문단 누락 24/24 · 정렬
      체크포인트 제거 21/24 · 인접 비문단 정규화 제거 3/24(**단 시드 문서 대입에서만** — 명령이 인접 상태를
      만든 적은 없다). 결정적 테스트 교란 9개는 **전부 의도한 테스트만** 죽었다.
      > **못 잡은 1개가 결정적 테스트를 낳았다.** 목록 토글이 인라인 객체를 **복제**해도 퍼즈는 초록이다 —
      > 복제본은 모양이 같고, 포트는 캐럿이 셀 안이면 셀 분기로 가서 호스트를 쪼개지 않으므로 분리된
      > 사본을 가리키는 포인터도 생기지 않는다. 이 결함은 **객체 동일성으로만** 보인다(상류가 전용
      > 테스트로 고정한 이유). 동일성 테스트 2개가 잡는다.

#### 결함 3건 (전부 상류와 대조함)
- **표 행/열 명령이 캐럿을 피복 칸에 둔다** — 세로 병합 셀에서 "아래에 행 삽입", 가로 병합 셀에서
  "오른쪽에 열 삽입", 병합 옆 행/열 삭제. 네 명령이 캐럿을 고정 슬롯(행 `at`·열 0 / 행 0·열 `at`)에
  두는데, 병합 안에 삽입하면 병합이 새 칸을 덮고 삭제는 피복 칸으로 clamp될 수 있다. 캐럿이 **그려지지도
  저장되지도 않는 칸**에 들어가고 거기 입력한 글자는 사라진다. **2000시드에서만** 나왔다(3시드, 전부
  CI 24 밖). **상류는 이미 `CellCaretTarget`으로 고쳐 두었다** — 이름·본문 그대로 옮겼다. 퍼즈는 셋을
  찾았고 열 삭제는 같은 모양이라 함께 고정했다(쌍의 반쪽).
  > ⚠ **감사 2.5의 기각 전제가 틀렸었다** — "피복 셀에는 캐럿이 들어갈 수 없다"는 이 네 명령에서
  > 거짓이었다. 수정 후 다시 참이 되어 기각 결론은 유지되지만, 이제는 테스트가 그 전제를 지킨다.
- **미지정 크기(`FontSize ≤ 0`) 텍스트의 캐럿 서식이 `DefaultFontSize`가 아니라 10** — 호스트가
  `DefaultFontSize=14`면 툴바는 10을 표시하고 "크게"가 14pt 글자를 **10.5로 줄였다**. 렌더
  (`CreateLayout`)와 캐럿(`RunFontSizeAt`)은 `DefaultFontSize`, `GetCaretFormat`만 `BodyFontSizePt`였다 —
  `DefaultFontSize`의 문서 계약("툴바의 표시 폴백 크기")을 한 줄이 어겼다. 사다리 테스트를 쓰다 의심해
  **일회용 프로브로 확인한 뒤** 고쳤다(`runFontSize=0 toolbarShows=10 caretBasis=14 afterIncrease=10.5`).
- **제목 안의 서식 없는 런도 같은 모양** — H1(20pt로 그려짐)에서 툴바는 10을 표시하고 "크게"가 제목을
  **10.5로 줄였다**(`H1 drawnBefore=20 toolbarShows=10 → drawnAfter=10.5`). 위 수정 뒤 "보고 크기가 그린
  크기와 다를 수 있는 곳이 또 있나"를 물어 프로브로 찾았다. 땜질 대신 **렌더러의 크기 규칙을
  `DrawnRunSize` 하나로 뽑아** `CreateLayout`과 `GetCaretFormat`이 함께 쓴다 — 툴바가 그려지지 않는
  크기를 보고할 수 없는 구조다(위 `DefaultFontSize` 수정도 여기에 흡수).
  > **반증이 드러낸 것: 렌더러의 제목 크기 규칙은 테스트가 0이었다.** `DrawnRunSize`에서 제목 분기를
  > 끄면(제목이 본문 크기로 그려짐) 458개 중 **새 툴바 테스트 하나만** 실패한다. 공유 헬퍼 덕에 이제
  > 그 테스트가 렌더 규칙까지 지킨다 — 통합하지 않았다면 여전히 무방비였다.

#### 실기 확인 (2026-09-12) — WinUI 데모에서 3개 전부 통과
첫 확인에서 **체크리스트 3개가 전부 "의도대로 안 된다"** 로 돌아왔는데, 사용자가 **AvaloniaRichEditor 앱을
보고 있었다**(혼동). 세 증상은 전부 **상류의 현재 동작**이다 — 상류는 여전히 런마다 뒤집고, 메뉴는
`r + 1`이고, 명시 크기는 제목을 따르지 않는다. 새로 빌드한 WinUI 데모로 다시 보니 셋 다 의도대로 동작했다.
그래도 두 가지는 남는다.
- **WinUI 데모도 옛 라이브러리였다**(출력 DLL이 9/6·9/8 빌드) — 테스트 프로젝트만 빌드하고 **데모를
  재빌드하지 않은 채** 확인을 요청했다. 이번엔 관찰이 상류 앱에서 나왔지만, WinUI 데모를 봤어도 옛 동작을
  봤을 것이다. 로드맵이 이미 경고한 함정("데모 빌드 순서", 재사용 레시피)이다. **실기 확인을 요청하기
  전에 `slnx` → 데모 빌드 후 데모 출력 폴더의 `WinUIRichEditor.dll` 타임스탬프를 볼 것.**
- **3번 증상은 포트에도 있는 진짜 결함이었다**(코드가 같다) — 세로 병합 셀에서 "아래에 행 삽입"이 병합
  **아래가 아니라 안쪽**에 행을 넣었다. 메뉴가 `r + 1`을 넘기는데, 병합 안의 행 삽입은 병합을 늘리므로 새 칸이 병합 **옆 열에만**
  생긴다. Word처럼 병합 전체 뒤(`RowBelowIndex` = `r + 행 병합 수`, `ColumnRightIndex`도 같은 모양)로
  고쳤다. 테스트 2, 반증 확인(`+1`로 되돌리면 각각 실패). 이 감사의 캐럿 수정과는 **다른 결함**이다 —
  그쪽은 "캐럿이 어디로 가는가", 이쪽은 "행이 어디에 들어가는가". 병합 안 삽입은 병합 옆 칸의
  "위에 행 삽입"으로 여전히 도달 가능해서, 캐럿 테스트 둘을 그 경로로 옮겼다.
- **2번(제목 1→2에서 크기 불변)은 설계대로였다** — 체크리스트 2번의 "크게"가 **명시 크기**를 박았고,
  명시 크기는 제목 수준을 따르지 않는다. 서식 없는 글자는 따른다. 둘 다 테스트로 고정했고, **이 설계를
  유지하기로 결정했다**(사용자 — 아래 "결정 사항" 절).
  > ⚠ 그 테스트의 첫 판은 **사다리에서 16 다음을 20으로** 잘못 적었다(실제 18) — 제품이 아니라 테스트가
  > 틀렸고, 메시지를 먼저 읽어 갈랐다.

#### 상류 백포트 — ✅ 완료
- **병합 셀의 "아래에 행 삽입"/"오른쪽에 열 삽입"** — ✅ 상류 `c90cda5`(PR #25)가 먼저 옮겼다.
- **`GetCaretFormat`의 크기 보고** — ✅ 상류 PR #26(`DrawnRunSize` 판). 상류는 제목 적용 시 run 크기를 본문 기본값으로
  초기화하므로 이 경우가 오히려 더 흔했다.
- **Word 방식 토글** — ✅ 상류 `c90cda5`(PR #25)가 먼저 옮겼다(상류 자체 구현).
- ⚠️ 그 `c90cda5`는 **제목 적용 시 run 크기를 본문 기본값으로 초기화**하기로 했다 — 포트는 **직접 지정한 크기를 유지**
  (사용자 결정). 두 리포가 여기서 갈라져 있다.

#### 하네스 함정 (실제로 밟았다)
- **첫 실행 24/24 실패는 전부 하네스였다** — 한 단계에 언두 그룹 둘(URL 입력 뒤 공백), 그리고 undo/redo
  단계에 또 Undo. 오라클이 틀리면 결함과 똑같이 보인다.
- **`UiThread.Run`은 본문당 60초다.** 전 시드를 한 본문에서 돌리면 470시드쯤부터 `TimeoutException`이
  난다(제품과 무관). 시드마다 따로 마샬링한다.
- **`Shape` 덤프는 `LogicalCells`만 그린다.** 캐럿이 피복 칸에 있을 때 덤프는 "명령이 일어나지 않은
  표"처럼 보였다(행 삽입 뒤인데 3행). **검사 지점 이름표**(`[after the step]` / `[after the inverse]`)와
  **칸 진단**(`covered=`, `table in document=`)을 넣고서야 "피복 칸"과 "분리된 표"가 갈렸다.
- 병합 드래그 끝점을 `Cells[][]`에서 뽑으면 피복 칸이 끝점이 된다(사용자는 불가능 — 2000시드 4건 중 1건이
  이것). 앵커로 매핑하되 **`rng` 소비 횟수를 그대로** 둬야 실패 시드가 계속 재현된다.

#### 동작 변경 — 문자 토글을 Word 방식으로 (사용자 결정, 2026-09-12) — 실기 확인 완료
`ToggleBold`/`Italic`/`Underline`/`Strikethrough`는 **런마다 뒤집었다** — "보통 **굵게** 보통"에 Ctrl+B는
반전을 낳았다(상류도 같다). 감사 중 발견해 판단을 물었고 Word 방식으로 결정됐다: **대상 글자가 전부
이미 그 서식이면 끄고, 아니면 모두 켠다.**
- 대상 결정은 `ResolveStyleTarget` 하나(셀 사각형 / 선택 / 캐럿 단어 / 대기)를 명령과 판정이 공유한다 —
  판정과 적용이 다른 텍스트를 볼 수 없다. 판정은 **문서를 건드리지 않고** 읽는다(`GetRichRuns`의 복제본.
  `ApplyPropertyValue`로 판정하면 체크포인트 전에 런이 쪼개진다).
- 대상 글자가 없는 대기 서식은 캐럿 서식(`CaretFormatRun` — 툴바가 보는 바로 그 런)이 결정한다. 두 번
  누르면 취소된다.
- 테스트 13: 4 토글 × 섞인 선택 · 4 × **서식으로 시작하는** 선택 · 반만 굵은 캐럿 단어 · 굵은 셀이 섞인 사각형 ·
  문단을 넘는 전부 굵음 → 끔 · 빈 셀이 섞인 전부 굵음 → 끔 · 대기 서식 가드.
  > **반증 4종, 전부 의도한 테스트만 죽었다**: 런별 뒤집기 10개 · 첫 글자가 결정 4개 · `"\n"` 문단 구분자를
  > 글자로 셈 1개 · 빈 셀 런을 셈 1개. ⚠ **처음 쓴 테스트는 "첫 글자가 결정" 규칙과 구분하지 못했다** —
  > 전부 서식 없는 글자로 시작했기 때문이다. 구분자·빈 셀 필터도 무방비였다. 셋 다 반증을 설계하다가
  > 보였고, 테스트를 더한 뒤에 교란이 잡혔다.

#### 다음 (같은 기준 — 공개 멤버 참조 0)
- **기능 플래그 게이트**(`Allow*` 7종, 약 63곳 분기, 참조 0) — 상류 `FeatureFlagTests` 8 이식 +
  `AllowLocalFileImages`(양쪽 0). `AllowRemoteImagesOnPaste`·`AllowLocalFileImages`는 개인정보 게이트다.
- **문서 API 래퍼**(`LoadJson`·`LoadHtml`·`InsertHtml`·패키지) — "손상 입력이 열린 문서를 지킨다"가
  `LoadRtf`에만 검증돼 있다.
- 하이퍼링크(`AutoLinkOnType`의 경계 규칙).
- **캐럿 크기가 제목 안의 명시 크기 런을 무시할 가능성** — `RunFontSizeAt`은 제목이면 무조건 제목 크기를
  돌려주지만, 렌더(`DrawnRunSize`)는 명시 크기를 존중한다(제목 안 36pt 런 → 20pt 캐럿?). **미측정.**
  캐럿 계열은 수정 하나가 결함 셋을 파생시킨 전력이 있어 이번에 함께 건드리지 않았다 — 프로브·반증과 따로.

### 감사: 줌 축 (2026-09-08) — 완료, 테스트 397 → 413
빌드 0/0. 상세는 CHANGELOG.

**상류와 줌 아키텍처를 대조하다 나왔다.** 어느 쪽이 나은가를 따지려고 양쪽 구현을 읽었더니 답은
"각자 자기 백엔드가 강제한 것"이었고(위 결정 사항), 진짜 문제는 따로 있었다 — **포트의 줌 수학은
테스트가 0이었다.** `Zoom`을 언급하는 테스트 파일조차 없었다. 언두/찾기와 **같은 방법으로 고른 축**이다.

- [x] `ControlZoomTests` 16개 — 좌표 왕복(연속·페이지 모드 × 배율 4종) · **그린 자리를 클릭하면 그
      글자에 떨어지는가**(포인터 경로 전체: view → `ViewToDoc` → `GetPositionFromPoint`) · 캐럿의 문서
      좌표는 배율에 불변이고 캔버스 좌표만 2배가 되는가 · `SetZoom` 클램프 · fit-to-width가 **모드**이고
      명시 줌이 그것을 빠져나가는가.
- [x] **반증 확인**: `ViewToDoc`의 `/z` 제거 + `SetZoom`의 클램프·fit 해제 제거 → **10개 실패**,
      그리고 **배율 1.0 케이스만 통과**한다(1.0에서는 누락된 나눗셈이 무연산이다) — 테스트가 줌 인수
      자체를 판별한다는 증거다.
> ⚠ `ControlCaretTests`의 100/200/300%는 **줄간격**이지 줌이 아니다. 줌 배율 커버리지는 이번이 처음이다.

### 감사: 언두/찾기 축 (2026-09-06) — 완료, 테스트 347 → 391
빌드 0/0, 퍼즈 4000시드 클린. 상세는 CHANGELOG.

**감사 대상을 정독이 아니라 grep으로 골랐다.** 이 리포에서 "어디를 볼까"의 답은 코드 냄새가 아니라
**관찰이 0인 축**이고, 그건 기계적으로 찾을 수 있다: `tests/` 전체에서 `Undo()`·`Redo()`·`FindNext`·
`FindPrev`·`ReplaceAll`·`ReplaceNext`·`GetFindMatchPosition` **호출 0건**, 퍼즈에 `PushState`/`Undo`
**0건**이었다. 전부 공개 API고, 언두는 스택 둘 + 바이트 예산 + 문서 순서 번호로 복원하는 상태 기계다.

- [x] `UndoHistoryTests` 16(헤드리스) · `ControlUndoTests` 10 · `ControlFindReplaceTests` 17.
- [x] **퍼즈에 이력 축** — 랜덤 편집열을 되감아 매 단계의 이전 형태를 복원하는지 본다. 언두가 복원하는
      것은 `Clone`이므로 **Clone 충실도 축이기도 하다**(`Background` 한 줄을 빼자 400시드 중 81건).
- [x] **반증 6회, 전부 의도한 테스트만 죽었다** — wrap 건너뛰기(감사 2.11이 기각한 그 "최적화") 2개 ·
      앵커 `_selEnd`→`_selStart` 1개 · 타이핑 합치기 제거 2개 · `UndoManager` 얕은 걷기 5개 ·
      `ReplaceAll` 체크포인트를 루프 안으로 1개 · `Paragraph.Clone` 필드 누락 81건.

> ⚠️ **공허한 테스트를 하나 썼고 반증이 잡았다.** 바이트 예산 판의 첫 버전은 스냅샷을 **4회** 푸시했는데,
> `Trim`이 스택 ≤ `MinSteps`에서 조기 반환하므로 예산 루프의 바닥 조건을 **지워도 답이 같았다**.
> 6회여야 루프가 유일한 근거가 된다. **"가드가 공허한가"를 반드시 되돌려 확인할 것**(R1·R2와 같은 계열).

- [x] **문단 서식 목록의 두 번째 사본 제거** — `Paragraph.Clone`이 `CopyFormatFrom`의 필드 13개를 손으로
      복제하고 있었다(목록이 글자 단위로 동일). 이제 `Clone`은 그걸 부른다. 동작·표면 불변.
      실패 모양이 무게다: `Clone` 쪽을 잊은 새 속성은 **편집 중엔 멀쩡하고 첫 언두에서 사라진다.**
      > **합친 뒤 반증했다.** 합친 목록에서 `Background`를 지우자 **391개 중 실패는 새 퍼즈 축 하나뿐**
      > — 즉 **오늘 이전에는 이 목록 전체가 무방비였다**(포매터 왕복은 `Clone`을 지나지 않는다).
      > 통합이 지금 안전한 이유가 그 축이 먼저 생겼다는 것이고, 반증 없이 합쳤다면 "초록이니 됐다"로
      > 끝났을 것이다. **상류도 글자 그대로 동일 → 백포트 후보.**

#### 다음 (같은 기준으로 고른 것)
- **포인터/키 배선**(`RichEditor.Input.cs` 2246줄) — "합성 불가"라는 전제의 절반은 이미 반증됐다:
  `tools/uia-probe/drive-demo.ps1`이 실입력 `SendInput`으로 데모를 타이핑시킨다. 없는 것은
  **`MOUSEINPUT`과 상태 되읽기**뿐이고, 되읽기는 같은 프로브가 이미 `TextPattern`으로 하고 있다.
- **상류 대조 재실행** — 마지막 수렴 이후 상류에 커밋이 쌓였다(`a66b472` 툴바 공유 브러시 스레드 친화,
  `ad08d51` hot path 할당, `d1d86a8` 감사 반영). `33ee7b5`(이미지 핸들을 선택 시에만)는 **대조 완료·해당
  없음** — 포트가 이미 `_selectedBlock` 동일성으로 게이트한다(상류가 이쪽으로 수렴한 건).

### 컨트롤 레벨 자동 검증 (2026-08-06) — 1단계 완료
빌드 0/0, 테스트 **160 → 181**. 상세는 CHANGELOG.

**핵심 사실**: 테스트 프로젝트는 이미 `UseWinUI` + `WindowsAppSDKSelfContained`라 Windows App SDK
바이너리가 테스트 어셈블리 옆에 있고 **부트스트래퍼가 필요 없다**. 없던 것은 **디스패처가 달린 스레드**
하나뿐이었다. 전용 STA 스레드에서 `Application.Start`를 부르면 `RichEditor`·`RichEditorToolbar`·
`RichEditorView`가 전부 생성되고, 편집 명령·문서 API·트리 워크가 다 된다.

- [x] **`UiThread`** — 런타임을 프로세스당 한 번 띄우고 테스트 본문을 마샬링(예외는 원래 스택으로 재던짐).
- [x] **`ControlLevelTests` 13개** — 그동안 사람만 확인하던 것들을 고정: 손상 RTF가 열린 문서를 지킴 ·
      **툴바 버튼 전부가 밀도 3종에서 포커스 거부**(트랙 C의 회귀 가드) · `GetPlainText` 셀 재귀 ·
      `RichEditorView` 구성/찾기 바 · 실제 `Window` 호스팅 후 `FocusEditor()` 성공.
- [x] **첫 사용에서 결함 1건 적발** — 잘린 RTF가 열린 문서를 조용히 덮어썼다(아래).

> ⚠️ **비주얼 트리 밖 `Measure`/`Arrange`는 스택 오버플로로 프로세스를 죽인다**(0xC00000FD).
> 레이아웃이 필요한 테스트는 실제 `Window`에 넣을 것.
> ⚠️ Application은 **프로세스당 하나**라 전 테스트가 공유한다. static 상태를 바꾸면 되돌릴 것.

#### 2단계 — 캐럿 기하와 세로 이동 (완료, 테스트 181 → 198)
결함 이력이 가장 나쁜 두 영역이다. `ControlCaretTests` 17개가 100/200/300%를 모두 돈다.
캐럿 높이 = 글자 높이 · 커스텀 간격의 baseline 식(`LineTop + 줄상자×0.8 − 높이×0.8`) · 빈 줄 동일 규칙 ·
세로 이동이 세 배율에서 문단을 넘음 · 줄바꿈 문단 안에서 문단 이탈 안 함 · **셀 안 줄 사이 이동**.

> ⚠ **자연 간격에는 위 baseline 식이 적용되지 않는다**(폰트 자체 baseline을 쓴다, 약 0.3px 차이).
> 0.8 비율은 **커스텀(Uniform) 간격에서 DirectWrite에 지정하는 값**이고 역산도 같은 상수를 쓴다.

> **반증에 세 번 실패했다.** probe를 당시의 캐럿 기준으로 되돌려도 ① 최상위 문단 사이 ② 셀 안 두 문단
> 사이는 통과한다 — `AdjacentTopLevelParagraph` 폴백과 문단 경계 넘기가 결함을 가린다. **셀 안 줄바꿈된
> 한 문단의 줄 사이**에만 폴백이 없고 거기서 300%에서 캐럿이 전혀 안 움직인다(100%는 정상).
> **회귀 테스트는 고친 코드를 되돌려 실패시켜 보기 전까지 그 결함을 잡는다고 말할 수 없다.**

#### 3단계 — 클립보드 경로 (완료, 테스트 198 → 212)
Word·HWP 상호운용이 전적으로 여기 달렸는데 검증이 없었다. `ControlClipboardTests` 14개가 **실제 시스템
클립보드**로 돈다(가짜를 쓰면 가짜를 시험하게 된다 — Windows의 LF→CRLF 정규화에 내부 스냅샷 가드가 의존).
세 플레이버 존재 · CRLF · 외부/내부 붙여넣기 경로 · Ctrl+Shift+V · 이미지 복사가 낡은 스냅샷 제거 ·
`LooksTabular`.
> ⚠ **이 스위트는 실제 클립보드를 덮어쓴다.** `ClipboardGuard`가 텍스트는 복원하지만 더 풍부한 내용은
> 잃는다(임의 `DataPackage`를 스냅샷할 수단이 Windows에 없다).

**하네스 결함 3건을 함께 고쳤고 셋 다 처음엔 제품 결함처럼 보였다.**
- `SynchronizationContext` 미설치 → `await` 후 continuation이 스레드풀로 가고 DP 읽기가 `COMException`.
  동기 완료 시엔 안 나서 **간헐적**이었다.
- **UI 테스트 클래스 병렬 실행** → UI 스레드·호스트 창이 하나뿐이라 서로를 밀어냈다. 캐럿 17개가
  결정적으로 실패했는데 단독 실행은 전부 통과. `UiTests.Collection`으로 직렬화 → 전체 **1분 → 7초**.
- 창 `Content` 교체 → 안정적인 루트 패널의 자식 교체.
> **교훈**: 하네스가 미숙하면 증상이 정확히 제품 결함처럼 보인다. "붙여넣기가 조용히 아무것도 안 한다"는
> 테스트가 `Document.Blocks.Add()`로 문서를 만들어 `Parent`가 비었던 탓이었다(제품은 `Document` 대입으로
> 배선한다). **문서는 제품이 만드는 방식대로 만들 것.**

#### 4단계 — 컨텍스트 메뉴와 IME (완료, 테스트 212 → 223)
둘 다 **끝까지 구동할 수 없다**(게이트가 합성 불가능한 WinRT 이벤트 args 뒤에 있다). 도달 가능한 것은
메뉴 빌더와 IME가 시스템에 노출하는 상태이고, 사용자에게 도달하는 실패는 거기 산다.
메뉴: 클립보드 동사가 선택을 따르는가 · `ShowFormattingMenu`가 그룹을 더하는가 · 링크 동사 배타성 ·
**모든 항목에 보이는 라벨이 있는가**(현지화 키 누락 = 빈 라벨). IME: **인라인 오브젝트 = U+FFFC 한 글자** ·
버퍼가 캐럿 문단을 따라감 · 같은 길이 편집 보고 · 포커스 상실 시 조합 종료 · 선택 범위 일치.

> **반증에서 또 걸렀다**: 같은 길이 편집 테스트의 첫 판은 `_imeBufferText`를 봤는데 그 필드는 **분기와
> 무관하게 매번 대입**된다. 길이만 비교하도록 되돌려도 통과했다. 두 분기를 바깥에서 구분하는 신호는
> 보고 분기만 초기화하는 `_imeRangeDelta`뿐이었다.
> **클립보드 경쟁**: `SetContent` 직후 읽기가 이전 내용을 볼 수 있다. "텍스트가 있는가"로는 부족하고
> (이전 테스트가 남긴 것에 즉시 만족한다) **방금 복사한 텍스트**를 기다려야 한다. 10회 연속 그린.

#### 5단계 — 페이지네이션 (완료, 테스트 223 → 241)
`ComputePageBreaks`가 페이지 상자를 매개변수로 받아 임의 크기로 돌릴 수 있다. 용지 치수 6종 · 가로 방향 ·
연속의 A4 폴백 · **페이지 시작이 엄격히 증가**(빈 페이지도 무한 루프도 없음) · **어느 페이지도 상자보다
크지 않음** · 쪽수가 내용/페이지 크기에 양방향으로 반응 · 재계산 안정성 · 빈 문서 1쪽.

> ⚠ **덮지 못한 것**: `PlaceAtom`의 `y > pageStart` 전진 가드는 이 18개가 **판별하지 못한다.** 가드를 빼고
> 페이지보다 큰 첫 문단·이미지·큰 표·**1픽셀 페이지**까지 시도했지만 넷 다 그린이었다 — 첫 원자가 놓일 때
> `y`는 이미 페이지 시작을 지나 있다. 쪽수로 세는 판은 **정상 코드에서도 실패**했다(정규화가 넣는 앞뒤
> 문단 때문에 페이지 시작 셋이 정상). 다음에 이 가드를 건드린다면 이 사실을 먼저 볼 것.

> **클립보드 플레이키**: Windows 클립보드는 **다른 프로세스와 공유되는 잠금 자원**이라(기록·동기화 기본
> 켜짐) 어떤 호출이든 실패하거나 경쟁에서 질 수 있다. 복사 전체와 모든 읽기를 재시도한다. 20회 중 19회
> 클린 — 완전한 결정성은 살아 있는 데스크톱에서 보장되지 않는다.

#### 6단계 — 이벤트 args 뒤의 게이트를 순수 함수로 (완료, 테스트 241 → 265)
외부 리뷰가 제안하고 이 로드맵이 "테스트 인프라에 흡수"로 미뤄 둔 추출. **결정과 실행을 갈랐다** —
핸들러는 히트테스트와 상태 변경을 계속 맡고, 우선순위 순서와 오프셋 산술만 나온다.
- `ChooseContextMenu` — 객체 > 읽기 전용 > (선택 없을 때만) 링크 > 전체.
- `ChoosePointerTarget` — **모든 리사이즈 핸들이 모든 선택 클릭보다 먼저**(그랩 밴드가 rect 밖으로 나가
  이웃이 삼킨 전력이 있다), 그다음 안쪽 우선.
- `MapImeRange`/`MapImeCaret` — 문단 안으로 클램프, **끝이 시작보다 앞서지 않음**.

`ExtractedGateTests` 24개는 **런타임 없이 0.1초**에 돈다. **반증 확인**: 우선순위를 뒤집으면 4개가 실패한다.
공개 표면 불변(전부 `internal`).
> ⚠ xunit은 테스트 클래스가 public이어야 해서 **internal enum을 테스트 시그니처에 쓸 수 없다**(본문에서만).
> ⚠ 소스를 PowerShell `Set-Content`로 고치지 말 것 — 인코딩 지정 없이 쓰면 **비ASCII가 깨진다**(이번에
> 실제로 깨뜨렸고 백업에서 복원했다). 그리고 `Copy-Item` 복원은 **타임스탬프까지 되돌려** MSBuild 증분
> 빌드가 건너뛴다 — 복원 후 `LastWriteTime`을 갱신할 것.

**다음 단계**: **포인터/키 주입은 여전히 없다**(합성 불가). 남은 것은 핸들러 자체의 배선(히트테스트 결과가
실제로 맞는가, 상태 변경이 실제로 일어나는가)이고, 그건 주입 없이는 닿지 않는다. 실기 확인이 계속 필요한
영역이 바로 거기다.

#### 잘린 RTF가 열린 문서를 덮어쓰던 것 (하네스 첫 사용에서 발견)
`TryParse`의 XML 문서는 "중간에 중단된 파싱은 실패를 보고한다"고 약속했지만 **사실이 아니었다.** 잘림은
예외를 던지지 않는다 — 리더가 입력을 다 쓰고 읽은 것을 마무리하므로 **더 짧은 문서를 깨끗이 읽은 것과
구별되지 않았다.** 검출하던 것은 숫자 오버플로처럼 **던지는** 입력뿐이었고, 상류의 damaged 픽스처도
그 한 종류다.
- RTF는 중괄호 균형 형식이므로 **끝났을 때 열린 채 남은 그룹**이 곧 잘림이다(`UnclosedGroups`).
- **`Parse`는 관대함을 유지**한다(붙여넣기 경로 — 잘린 조각도 읽을 만큼은 살린다). 엄격함은 `TryParse`
  몫이라는 것이 두 진입점을 나눈 원래 이유다.
> **상류에도 같은 구멍이 있다** — 백포트 후보.

✅ **2026-08-05 리뷰 대응분은 실기 확인까지 끝났다**: 손상 RTF가 문서를 지우지 않는 것(`2cef3de`),
캐럿 깜빡임이 OS 설정을 따르고 끄면 정지하되 보이는 것(`11379da`), 툴바 Import/Export가 정상 경로에서
그대로 동작하는 것(`fd4d849`) 모두 확인. 깜빡임은 `tools/measure-caret-blink.ps1`로 **측정**했다 —
항목 1(컨트롤 레벨 자동 검증)의 첫 조각이다. 툴바 `FontSizes`/`Palette` 세터 가드도
검증된다 — static 브러시 6개를 지연 생성으로 바꿔 헤드리스로 만질 수 있게 했다(덤으로
`Application.Start` 이전 할당도 열렸다). 테스트 118 → 131.

#### 상류(AvaloniaRichEditor) 백포트 ✅ 완료 (2026-08-05, `fd850ad` + `95e2d36`)
아래 3건 전부 상류에 이식했다. 이름은 **양쪽 동일**하게 맞춰 표면 수렴을 유지했다
(`RtfDocumentFormatter.TryParse`, `RichEditorDiagnostics`/`RichEditorFaultEventArgs`).
상류 테스트 **618 → 631**, 경고 0.
- 상류에서는 **컨트롤 계층 테스트가 가능**해서(`[AvaloniaFact]` + headless) 이쪽에서 못 한 검증을 붙였다:
  `LoadRtf_DamagedInput_KeepsTheOpenDocument`가 문서 인스턴스가 **교체조차 되지 않음**을 단정한다.
  같은 검증이 WinUI 쪽에는 여전히 없다 — 1.1 항목 1이 필요한 이유가 여기서도 확인된다.
- 삼킴 지점은 상류도 **38곳 전부** 배선했다(부분 배선은 "구독했는데 안 보이니 문제없음" 함정).
- ⚠️ 상류 작업 트리에 사용자 README 작업분이 있었다 — 스테이징에서 제외했다.

<details><summary>대조 근거 (당시 기록)</summary>


이번 수정 3건은 **포팅이 만든 결함이 아니라 양쪽이 공유하는 결함**이다. 상류 코드를 직접 대조해 확인했다.

1. **손상 RTF가 문서를 지운다** — 상류 `LoadRtf`는 수정 전과 **글자 그대로 동일**하고
   `RtfDocumentFormatter.Parse`도 `catch { return new FlowDocument(); }` 그대로다. 결정적으로 상류
   `LoadJson`에는 *"손상된 파일은 빈 문서로 읽지 않고 보고한다 — 안 그러면 빈 페이지가 뜨고 저장이
   원본을 덮는다"* 는 주석이 **이미 있다**. 양쪽 다 그 계약을 세우고 양쪽 다 RTF만 빠뜨렸다 →
   설계가 아니라 공통 누락. (우리 쪽 해법: `TryParse` + `LoadRtf`가 실패 시 문서 유지, `2cef3de`.)
2. **툴바 파일 액션의 fire-and-forget 구멍** — 상류도 `() => _ = ImportAsync()`이고
   `OpenFilePickerAsync`가 `try` **밖**(`PageFile.cs:290` vs try `:296`), `ExportAsync`는 try/catch가
   **아예 없다**. 피커가 던지면 관측되지 않은 Task로 소멸하는 것까지 동일. (`fd4d849`.)
3. (판단 필요) **진단 훅** — 상류에는 `RichEditorDiagnostics` 상당물이 없다. 1·2와 달리 공개 표면이
   커지는 결정이라 그쪽에서 별도 판단할 일. 다만 2번을 추적 가능하게 만든 것이 이 훅이었다.

표면 수렴 상태: `TryParse`, `RichEditorDiagnostics`, `RichEditorToolbar.FontSizes`/`Palette` **전부 양쪽
동일**하다. 기본값은 각자 것을 유지했다(상류 폰트 크기 집합이 원래 다르다 — 36 있고 32·40·60 없음).

</details>

#### 상류 포팅이 되돌려준 것 (2026-08-05, `7190e15`)
툴바 커스터마이즈를 상류에 이식하면서 **양쪽에 대한 사실이 두 개 드러났다**. 눈으로 옮겼으면 놓쳤을
것들이고, 둘 다 테스트가 잡았다.
- **`Palette` 오타 내성은 우연히 얻은 것이었다.** WinUI의 `ParseHex`는 실패 시 검정으로 대체하지만,
  상류 `Color.Parse`는 **던진다** — 팔레트가 private 상수일 땐 무해했지만 호스트가 넣는 순간 오타 하나가
  툴바 빌드를 통째로 죽인다. 상류를 WinUI 쪽 동작에 맞췄다. **우리가 이 속성을 문서화할 때 "던지지
  않는다"고 쓸 수 있었던 건 설계가 아니라 `ParseHex`의 부수 효과였다**는 뜻이다.
- **상류엔 잠복 결함이 있었다** — 크기 콤보가 항목 텍스트로 선택을 매칭하는데 항목은 int로 쓰고 캐럿
  반영은 `(int)` 캐스트라, 10.5pt 같은 값은 영영 선택 표시가 안 됐다. 같은 포매터로 통일해 고쳤다.
  WinUI는 `PtText()`로 이미 한 곳을 통과시키고 있어 해당 없음.

**가드 검증**: 양쪽 다 헤드리스로 된다. 상류는 원래 가능했고(631 → 644), WinUI는 static 브러시 6개를
지연 생성으로 바꿔 열었다(118 → 131). 다만 상류가 한 걸음 더 간다 — **"커스텀 배열이 실제로 콤보에
반영되는가"** 까지 단정한다. WinUI는 툴바 인스턴스 생성 자체가 런타임을 요구해 여전히 세터까지만이다.


#### 외부 코드 리뷰 분류 (2026-08-05)
받은 리뷰 5개 항목을 코드와 대조했다. **사실 관계는 대체로 맞았고 진단은 절반이 빗나갔다** —
리뷰가 `tests/`·퍼즈·상류 `AvaloniaRichEditor`·1.0 API 동결을 하나도 언급하지 않았는데, 이 코드베이스를
어떻게 평가할지는 정확히 그 넷이 정한다("단위 테스트가 거의 불가능"은 테스트 110개로 반증).

- **수용·완료 ①**: RTF 파싱 실패가 관측 불가 → CHANGELOG `[Unreleased]`. 리뷰에서 **유일하게
  데이터 손실로 이어지던** 항목이다.
- **수용·완료 ②**: 캐럿 깜빡임·더블클릭 간격의 하드코딩 → `SystemInputSettings`로 OS에서 읽는다.
  리뷰는 이걸 "매직 넘버" 카테고리로 묶었지만 실제 무게는 **접근성**이다(깜빡임 끄기 설정 무시).
- **수용·완료 ③**: 삼킨 예외가 관측 불가 → `RichEditorDiagnostics.Fault`. 리뷰의 "예외 묵살은 최악의
  안티패턴" 프레임은 기각했다(대부분 주석 달린 의도적 네이티브 폴백이고, 동작은 옳다). 유효한 것은
  **관측 수단 부재**뿐이었고 그것만 고쳤다 — 폴백 동작은 한 곳도 바꾸지 않았다.
- **수용·대기**: 히트테스트/세로이동을 순수 함수로 분리(**단, 1.1 항목 1의
  테스트 인프라에 흡수** — "God Object 해체"가 목적이 아니다. 캐럿 계열은 수정 하나가 결함 셋을
  파생시킨 전력이 있어 단독 리팩토링으로 먼저 하지 않는다).
- **기각**: ① XAML 도입 — 제약이 곧 대안이다(`x:Bind`가 AOT 함정이고, 라이브러리가 XAML을 쓰면 `.pri`가
  필요해져 code-only로 검증된 NuGet 소비 경로가 깨진다). ② 히트테스트를 레이아웃에서 분리 — **비자명
  규칙 #1(단일 TextLayout이 진실의 원천)의 정반대**다. 분리하면 레이아웃이 둘이 되고 그게 클릭 위치와
  글자가 어긋나는 계열 버그의 원인이다. 게다가 "성능 최적화가 어렵다"고 지목된
  `GetPositionFromPoint`는 이미 이진 검색 O(log blocks)에 레이아웃 지연 실체화가 들어가 있다.

### 전수조사 (2026-08-06) — 완료, 결함 4건
빌드 0/0, 테스트 **142/142**(131 → 142), 퍼즈 CI 기본값 **24 → 400시드**. 상세는 CHANGELOG.

**한 문장 요약: 시드 24가 이 퍼즈가 볼 수 있는 것의 상한이었다.** 이번에 찾은 4건은 전부 시드 24 밖에
있었고(53 · 1559 · 482 · 26계열), 그래서 전수조사 7회와 CI를 통과해 왔다. 400시드는 3초다.

- [x] **중첩 글머리표가 HTML 왕복에서 순서 역전** — `ParseList`가 하위 리스트와 `<li>`를 두 번 나눠
      순회해 문서 순서를 버렸다. **이 두 번 순회 자체가 다른 결함의 수정이 넣은 것**이다(로드맵의
      "들여쓴 목록만 있는 문서가 마크업 텍스트로 변질" 수정). 한 번 순회로 합치고 두 형태를 각각 고정.
- [x] **`MergeCells`가 고아 셀을 만든다** — 기존 병합을 가로지르면 앵커를 덮어쓰면서 그 앵커가 소유하던
      셀을 해제하지 않아, 피복 표시만 남은 셀이 `LogicalCells()`에서 영영 사라졌다(표에 논리 셀이 하나도
      안 남는 상태까지 갔다). 범위를 **닿는 병합 전체로 확장 → 해제 → 재스탬프**.
      > **핵심 계약**: 병합 격자를 건드리는 연산은 피복 표시를 **반드시 짝으로** 남긴다 — 모든 피복 셀은
      > 자기를 실제로 덮는 앵커를 가져야 한다. span을 줄이거나 앵커를 덮어쓰는 코드는 그 차집합을 해제할 것.
- [x] **빈 문서를 HTML로 저장→열기가 에디터 태그를 본문으로** — 원문 폴백이 "마크업이 아니었다"용인데
      내용 없는 마크업에도 발동했다. 요소 노드 유무로 분기.
- [x] **병합 셀이 2회째 HTML 왕복에서 단어 경계 상실**(1.0부터 알려진 미수정) — 인라인 형제 사이의 공백은
      구분자, 닫는 태그 앞은 여백. **미뤘다가 뒤에 인라인이 올 때만** 넣는다(즉시 넣는 판은 문단 끝에
      공백을 쌓아 실패를 4 → 12건으로 늘렸다).
- [x] **퍼즈 자체 보강** — 불변식이 피복 셀의 앵커를 검증하지 않고 `continue`하던 구멍을 메꿨다(메꾸자마자
      60시드에서 9건, 전부 `MergeCells`로 수렴). 왕복 테스트는 첫 실패에서 멈추지 않고 모아서 보고한다.
      시드는 `RICHEDITOR_FUZZ_SEEDS`로 넓힌다.

#### 상류 백포트 후보 (전부 대조로 확인 — 상류에 그대로 있음)
- **`MergeCells` 고아 셀**: 상류 `TableBlock.cs` 세 줄(`ColSpans[r0][c0]=` / `RowSpans[r0][c0]=` /
  `StampCovered`)이 **글자 그대로 동일**하고 해제 단계가 없다.
- **빈 문서 원문 폴백**: 상류 `BuildDocument`도 동일. 상류는 **셀** 경로만 올바르다(`cell.Blocks.Count == 0`
  → 빈 문단). 문서 경로에 같은 처리를 넣으면 된다.
- **들여쓴 항목만 있는 리스트가 사라지는 것**: 상류엔 그 수정 **자체가 없다** — 즉 원래 결함이 남아 있다.
  백포트할 때 두 번 순회가 아니라 **이번의 한 번 순회 판**을 옮길 것(두 번 순회는 순서 역전을 낳는다).
- **하이퍼링크의 명시 색이 링크 파랑으로 덮이는 것**은 상류와 주석까지 동일한 **의도적 트레이드오프**라
  백포트 대상이 아니다(아래 "알려진 한계" 참조).

### HTML 왕복 손실 3건 (2026-08-06) — 완료
전수조사에서 "나가는 HTML이 바뀌어 보류"로 뒀던 것들을 이어서 처리했다. 셋 다 **자체 문서만 복원하고
외부 HTML 동작은 유지**하는 방향(인라인 표에 이미 쓰던 `data-are-*` 마커 idiom). 퍼즈 **20000시드 통과**.

- [x] **연속 공백이 접힘** — 공백 뒤 공백을 `&nbsp;`로(Word 방식), 런의 첫 공백은 일반 공백으로 남겨
      줄바꿈 지점을 보존. reader의 `\s`가 **U+00A0도 매치**해서 살아남으라고 넣은 문자를 접고 있었다.
      > **핵심 계약**: HTML 공백 판정에 `\s`나 `IsNullOrWhiteSpace`를 쓰지 말 것 — 둘 다 nbsp를
      > 공백으로 센다. 접히는 공백은 ASCII 5종뿐이고 **nbsp는 내용**이다.
      > **버려지는 자리 3종만** 인코딩한다: 문단 끝 · 소프트 개행 앞 · **공백만으로 된 Run**.
      > 셋째가 핵심이다 — 공백-only Run은 정의상 저작된 내용인데 나가고 나면 들여쓰기와 구분이 안 돼
      > 파서의 구분자 로직이 버렸다. `MergeCells`의 결합 구분자가 정확히 이 모양이다.
      > ⚠️ "여는 Run의 앞 공백 전부"로 넓히면 3000시드 중 **71건에서 2개로 늘어난다**(실측 후 되돌림).
      > 조건은 "공백으로 시작"이 아니라 **"전부 공백"**이어야 한다.
- [x] **하이퍼링크의 명시 색이 링크 파랑으로 덮임** — `data-are-fg` 마커로 문서의 색과 사이트의 색을
      구분. 외부 앵커는 종전대로 파랑(양방향 테스트로 고정). 마커는 span에, 색이 칠해지는 텍스트는 그
      자식이라 파서에 플래그를 **상속**시킨다.
- [x] **목록 항목의 제목 레벨 소실** — `data-are-h`로 함께 보낸다(태그는 `li`가 이긴다).

### 퍼즈 커버리지 구멍 — 이미지·구분선·빈 문단 (2026-08-06) — 완료, 결함 5건
**퍼즈가 `ImageBlock`·`InlineImage`·`DividerBlock`·빈 문단을 한 번도 만들지 않았다.** `Shape()`는 넷 다
출력할 줄 아는데 `ApplyRandomOp`가 생성하지 않아 축 전체가 미검증이었다. 손으로 28조합(4포맷 × 7형태)을
찌른 뒤 **퍼즈에 축을 추가**했고, 추가하자마자 400시드에서 16건이 더 나왔다. 5000시드 클린, 테스트 160.

- [x] RTF 블록 이미지 밑에 **빈 문단이 왕복마다 증식**(`\pard <pict>\par`의 `\par`는 구조).
- [x] RTF **표 뒤 이미지가 표 앞으로 이동**(`FinalizeTable` 전에 추가돼 순서 역전).
- [x] RTF **구분선이 빈 문단이 됨** — 쓰는 쪽만 있고 `\brdrb`를 **읽는 쪽이 없었다**.
- [x] HTML **이미지 하나만 든 문단이 앞 문단에 흡수** — 인라인 표와 같은 `data-are-opens`로 해결.
- [x] HTML **빈 문단 소실** — `data-are-empty` 마커(외부 HTML의 빈 요소는 계속 버려야 한다).

> **교훈**: `Shape()`가 출력할 줄 아는 형태를 `ApplyRandomOp`가 만들지 않으면 그 축은 **조용히 0% 커버**다.
> 퍼즈에 모델 형태를 추가할 때는 생성과 관찰을 **짝으로** 볼 것.

### 외부 감사 보고서 전수 검증 (2026-08-26) — 완료, 수정 13건
외부 도구가 만든 31개 항목 감사 보고서(2026-08-17)를 코드와 1:1 대조했다.
**확인 11 / 반증 4 / 기각 7 / 부분사실·미수정 3 / 성능 보류 6**, 그리고 검증 중 **보고서가 놓친 2건**을
더 찾아 코드 수정은 13건. 빌드 0/0, 테스트 **324 → 345**, 퍼즈 2000시드 클린.

> **원본 보고서는 리포에 두지 않기로 했다.** 항목별 판정을 달아 `docs/`에 남겼다가 지웠다 —
> 남겨 두는 것 자체가 위험하기 때문이다: 31개 중 신뢰할 수 있는 것이 11개인데 원문은 전부 확정처럼
> 쓰여 있고 Before/After "수정 코드"까지 붙어 있어, 배너를 지나쳐 한 항목을 집어 적용하면 **회귀가 난다**
> (2.11이 정확히 그렇다). 검증에서 나온 값은 전부 여기와 CHANGELOG에 있으므로 원문은 중복이다.
> **다음에 같은 종류의 보고서를 받으면 이 절부터 볼 것** — 아래 기각 목록이 그대로 재사용된다.

**한 문장 요약: 사실 관계는 3분의 1만 맞았고, 맞은 것은 진짜였다** — 2026-08-05 외부 리뷰와 같은 양상.
결정적인 것은 **읽어서는 갈리지 않는 5건을 프로브로 돌려 본 것**이고, 그 다섯 중 셋이 보고서를 반증했다.

> **커버리지 주장은 진짜였고 진단이 틀렸다.** 보고서가 실은 파일 인벤토리는 **73개 전부, 디렉터리별
> 24/5/42/2까지 실제 트리와 완전히 일치**한다(기계적으로 대조함). "전부 읽었다"는 사실이고, 그 위에
> 얹힌 결론이 3분의 2가 틀린 것이다 — **커버리지와 진단 신뢰도는 별개로 평가할 것.**

#### 확인 → 수정 (보고서 11건 + 보고서가 놓친 2건). 상세는 CHANGELOG
표 열 리사이즈 `Math.Clamp` 크래시 · `Extract` 빈 격자 크래시 · RTF `-` 오토큰화로 문서 전멸 ·
RTF가 비트맵-only 이미지 폐기 · Backspace/Delete/화살표가 서로게이트 페어 분할 · 디바이스 재생성 때
이미지 캐시 잔존 · 셀 이미지 우클릭 미인식 · 셀 안 블록↔인라인 변환 무동작(**양방향**) · CSS 퍼센트
색상 · UIA 텍스트/선택 알림 부재 · 대화상자 중복 시 fire-and-forget으로 사라지던 예외(**2곳**).

> **읽기로 확정된 것과 프로브로 뒤집힌 것.** 다섯 항목은 정독으로 갈리지 않아 일회용 테스트를 심었다.
> **확인 3**: ① `Extract(0,0,0,0)` → **던진다** ② `"a😀"` Backspace → **`[0061 D83D]`**
> ③ `{\rtf1\ansi\fs-x hello}` → **빈 문서**(보고서보다 나쁨 — 예외가 아니라 데이터 손실이 본질)
> ④ `rgb(100%,0%,0%)` → **null**.
> **반증 3**: 인쇄 디바이스(1.4) · 혼합 글꼴 줄 메트릭(2.7) · 페이지 상단 갭 클릭(2.8, 캐럿은
> **문단 0 오프셋 0**으로 정상 착지).

#### 기각 — 근거와 함께 (재조사 방지)
- **1.4 "이미지 든 문서 인쇄는 100% 크래시"(P0) — 반증.** 인쇄 타깃은 `GetSharedDevice()`, `ImageCache`는
  `_canvas`로 디코드하는데 **Win2D의 XAML 컨트롤은 기본이 공유 디바이스**(`UseSharedDevice=true`)라 같은
  디바이스다. 이미지가 든 문서로 `RenderPrintPage`를 **두 번**(1회차가 디코드를 띄우고 2회차가 그린다)
  돌려 예외 없음을 실측했다.
- **2.7 "AOT 줄 메트릭 폴백이 글꼴 크기 혼합 줄을 둘로 쪼갠다"(P1) — 반증.** 전제가 틀렸다.
  DirectWrite의 `GetCharacterRegions`는 **서식 런이 아니라 줄 단위**로 돌려준다 — `"small BIG small"`
  (12pt/32pt 혼합)에서 **리전은 하나**(`[0+15 y=0.00 h=42.56]`)였고 native `LineMetrics`도 1줄,
  폴백 재구성도 1줄이었다. `LineMetricsFromRegions`의 `b.Y > lineTop + 0.5` 판정은 옳다.
- **2.8 "페이지 상단 갭 클릭이 음수 좌표를 만들어 캐럿이 튄다"(P1) — 반증.** 좌표가 음수인 것은 **사실**
  이다(A4 페이지 모드에서 view(60,0) → doc(−213, −54); 페이지가 데스크에 가운데 정렬돼 X도 음수다).
  그러나 `GetPositionFromPoint`가 그걸 **문단 0 오프셋 0**으로 돌려준다 — 첫 줄 위를 클릭하면 문서
  첫머리로 가는 것이 맞는 동작이다. 제안된 `Math.Clamp(localY, 0, PaperContentHeight)`는 무의미하다.
  > ⚠️ 이 판정은 **폴백에 속지 않도록** 여러 지점을 함께 찍어 확인했다 — 본문 안쪽(view 60,200)은
  > 문단 2로 정상 분해되므로 "무조건 문단 0" 폴백이 아니다.
- **1.6 `ImageMime.Detect` NRE** — 시그니처가 `byte[]`(nullable 아님)이고 `Nullable enable`이라
  null을 넘기는 호출자가 컴파일되지 않는다. 보고서는 존재하지 않는 `byte[]?`를 인용했다.
- **2.11 "wrap 검색이 전체를 재스캔"** — 제안된 수정(`pi < fromPi`)은 **회귀다**: wrap은 시작 문단의
  `fromOff` *앞쪽* 매치를 반드시 봐야 한다. 정확한 최적화는 `pi <= fromPi`이고 동작은 동일 — 안 한다.
- **4.7 "빈 검색어가 글자 수만큼 루프"** — `SetFindHighlight`가 빈 문자열을 **null로 정규화**하고
  `FindHighlightQuery`는 그 경로로만 설정된다. 도달 불가.
- **3.3 `[ThreadStatic]` 플래그 미해제** — `ParseHtml`과 `ParseHtmlAsync` **둘 다** 진입 시 무조건
  대입한다. 파싱 밖에서 읽는 곳도 없다. "영구 전파"는 사실이 아니다.
- **2.12 TSV 붙여넣기 `InvalidCastException`** — 캐스팅 대상은 **바로 위 줄에서 만든**
  `new TableBlock(...)`이고 `TableCell` 생성자가 `Run`이 든 문단을 넣는다. 외부 입력이 아니다.
- **2.6 `DeleteSelectedBlock` 루프 방향** — 앞으로 스캔하는 것이 의도다(`i >= 0`은 죽은 조건이지만
  무해). `NormalizeBlockList`가 문서 끝에 문단을 보장하므로 "첫 페이지로 튄다"는 결과가 안 나온다.
- **2.1 역직렬화 `Parent` 누락** — 사실이지만 **컨트롤 경로에서는 무해**하다: 문서는 `Document` 대입을
  거치고 그것이 `OnDocumentAssigned` → `UpdateParents`를 부른다(언두 복원도 동일 경로). 모델 API를
  에디터 없이 직접 쓰는 호스트에만 해당 — 로드맵이 이미 기록한 함정("문서는 제품이 만드는 방식대로
  만들 것")과 같은 것. **미수정, 알려진 경계로 남긴다.**
- **2.5 병합 셀 선택 경계 왜곡** — 산술은 맞다(피복 셀의 `SpanOf`는 `(0,0)`이라 사각형이 뒤집힌다).
  다만 **피복 셀에는 캐럿이 들어갈 수 없다**(그리기·히트테스트·내비게이션이 전부 `LogicalCells()`,
  `MergeCells`는 피복 셀 내용을 앵커로 옮긴다). 도달 경로 없이 방어 코드를 넣지 않는다.
  > ⚠ **2026-09-11 정정**: 이 전제는 **표 행/열 명령 네 개에서 거짓이었다** — 캐럿을 고정 슬롯에 두는데
  > 그 슬롯이 피복일 수 있었다(명령 퍼즈가 2000시드에서 발견). `CellCaretTarget`로 고친 뒤 참이 됐고,
  > 이제 `ControlTableCommandTests`와 명령 퍼즈의 캐럿 도달성 검사가 지킨다. 기각 결론은 유지.
- **2.10 인라인 표 안 Ctrl+A 체인 단절** — "단절"이 아니다. 마지막 단계로 **문서 전체에 도달한다**.
  인라인 표가 셀 안에 있을 때 중간 단계(바깥 블록 표)를 건너뛰는 것은 사실이나 경미.
- **3.1 인쇄 비트맵 static 누수** — 설계이고 주석에 있다(인쇄 시스템이 관리 참조를 되잡지 않으므로
  이 필드들이 job의 유일한 강한 참조다). 취소는 `PrintTask.Completed` → `Release()`로 회수되고,
  최악의 경우도 **다음 인쇄까지 한 job분**으로 유계다.
- **3.2 IME/입력 이벤트 미해제 누수** — 전부 인스턴스↔인스턴스이고, `RichEditor`는 **정적 이벤트를
  구독하지 않는다**(그렇게 하는 툴바/뷰는 `Unloaded`에서 해제한다). 메모리 하네스 실측이 "누수 없음"이다.
- **성능 5건(4.2~4.6)** — 로드맵 규칙("성능 가설은 계측으로 먼저")에 따라 **미수정**. 항목별 근거:
  - ~~`4.1`~~ → **계측 후 수정 완료**(아래 절). 규칙대로 재고, 숫자가 나온 뒤에 고쳤다.
  - `4.2` **`TextRange`의 문단 리스트 반복 생성** — 방향은 맞다(`BlockWalk`가 이미 지연 열거자를 소유).
    다만 R2에서 같은 축을 같은 세션 연속 A/B로 재 봤을 때 **1.358ms vs 1.417ms로 측정 한계 이하**였다.
  - `4.3` **HTML 파서의 동적 Regex** — `[GeneratedRegex]`는 AOT와도 맞아 방향은 옳으나, 붙여넣기는
    키 입력 경로가 아니라 사용자 주도의 드문 연산이다.
  - `4.4` **인쇄가 화면 `_layoutCache`를 날림** — 사실이나 인쇄/PDF는 드문 연산이고, 격리를 넣으면
    `WithPrintLayout`의 단순한 저장/복원 구조가 복잡해진다.
  - `4.5` **`PdfWriter.WriteAscii`의 `byte[]` 할당** — 지배적 비용은 토큰 인코딩이 아니라 **페이지
    래스터화**다(A4 150DPI 한 장 ≈ 8MB).
  - `4.6` **`ReplaceAll`의 O(N²)** — 지적은 맞으나 사용자 주도 단발 연산이고 루프 상한
    (`count <= 1_000_000`)이 이미 폭주를 막는다.

> ⚠️ **RTF 수정에서 한 번 틀렸다가 기존 테스트가 잡았다.** 첫 판은 `int.Parse`를 통째로 `TryParse`로
> 바꿨고, 그러자 **기존 6개가 빨개졌다** — `\fs99999999999999999999`가 이 리포의 "손상 RTF" 픽스처이자
> 진단 채널 테스트의 fault 원천이었기 때문이다. 옳은 수정은 파서 전체를 관대하게 만드는 것이 아니라
> **토큰화를 스펙에 맞추는 것**이었다: `-` 뒤에 숫자가 없으면 그건 파라미터가 아니다. 자릿수 초과는
> 그대로 던져 손상 판정을 유지한다. **동작을 바꾸려 할 때 무엇이 그 동작에 의존하는지 먼저 볼 것.**

#### 실기 확인이 잡은 결함 1건 — 쌍의 나머지 반쪽
**셀 이미지 우클릭은 실기에서 통과했고**(사용자 캡처: 이미지 메뉴 + 선택 핸들), 그 다음 클릭이 걸렸다 —
**"글자처럼 취급"이 아무 일도 안 했다.** 컨테이너 일반화를 `ConvertInlineImageToBlock`(inline→block)에만
넣고 `ConvertImageBlockToInline`(block→inline)을 빠뜨렸다. **같은 결함, 반대 방향.**
> 이 리포가 반복해서 밟은 함정이다(2026-08-07 `DrawCellBlockList`의 "같은 계열의 남은 한 쌍",
> R1의 "중첩 표 중복 조립을 최상위와 따로 찾아 따로 고쳤다"). **한 방향을 고치면 반대 방향을 함께 볼 것.**
> 그리고 이번에도 **자동 테스트가 아니라 사람이** 잡았다 — 컨텍스트 메뉴에서 명령까지의 배선은
> 포인터 주입이 없어 여전히 자동 검증 밖이다.

부수로 드러난 것: 셀 안 인라인 이미지의 폭 상한이 **문서 폭**이라 240px 이미지가 100px 열을 넘쳤다.
`ParagraphWrapWidth`(그리기·캐럿이 이미 쓰는 단일 출처)로 바꿨다.

**그리고 같은 함정이 한 번 더 있었다.** 2.14(하이퍼링크 대화상자)를 확인하러 갔더니 `ShowAsync()`가
가드 없이 호출되고 호출부는 전부 `_ = EditHyperlinkAsync()`였다 — 던지면 관측되지 않은 Task로 소멸한다
(2026-08-05에 툴바 파일 액션에서 이미 한 번 메꾼 구멍이다). 보고서는 하이퍼링크만 지적했는데,
**같은 파일 열 줄 아래 `EditImageAltTextAsync`도 똑같이 무방비**였다(그 아래 `SaveImageBytesAsync`는
가드가 있다 — 또 반쪽만 된 쌍). 둘 다 메꿨다.
> **이번 라운드에서 "쌍의 반쪽"이 세 번 나왔다**(셀 변환 방향, 대화상자 가드, 그리고 보고서 자신이
> `ConvertImageBlockToInline`을 못 본 것). 이 코드베이스에서 그건 우연이 아니라 **패턴**이다.

#### 감사 4.1 — 계측하고 고쳤다 (2026-08-26)
보류 목록에서 **1순위 후보**로 적어 둔 항목을 규칙대로 처리한 사례다: 먼저 재고, 숫자가 나온 뒤 고쳤다.

`TableBlock.Clone`/`Extract`가 공개 생성자에게 `rows×cols` 격자를 요구하고 다음 몇 줄에서 전부 버렸다
(슬롯마다 `TableCell`+`Paragraph`+`Run` 셋). `Clone`은 `UndoManager.PushState` 경로라 **언두 체크포인트
마다** 돈다. `Skeleton(rows, cols)`(크기만 선언, 격자 없음)을 두고 둘이 슬롯을 직접 채운다.

- **표가 지배적인 문서에서 clone 할당 −40%**(2000셀: 2606 → 1576KB), **일반 문서는 ~1%**(631 → 623KB).
- 감소분은 따로 값을 매긴 "버려지던 생성"과 1% 안쪽으로 일치. 동작·공개 표면 불변.

> **보고서의 "대량 GC 낭비"는 절반만 맞았다.** 낭비는 셀 수에 선형이라 일반 문서에서는 사실상 없다 —
> `PerfProbeTests`가 "현실적"이라고 부르는 모양이 정확히 그쪽이어서 **기존 프로브가 못 본 것도 그 때문**
> 이다. 그리고 무게는 시간이 아니라 **할당률**에 있었다(2000셀에서 키 입력 그룹마다 약 1MB의 쓰레기).
> ⚠️ **밀리초로 판단하지 말 것 — 이번에도 그 함정이 재현됐다.** 코드가 안 바뀐 대조군(표 없는 문서)이
> 두 실행 사이에 **16% 느려졌다**. 할당 바이트는 결정적이라 실행 간 비교가 성립하므로, 이 항목의
> 판정 근거는 전부 바이트다. **성능 A/B에서 코드가 안 바뀐 대조군 행을 반드시 함께 둘 것** —
> 그 행이 움직이면 시간 열 전체를 버려야 한다는 신호다.

하네스는 `PerfProbeTests`의 `CloneCostReport()`로 남겼다. 반증 확인: `Extract`의 행 구성 순서를
뒤집으면 기존 `Extract` 테스트 2개가 실패한다(즉 이 재작성은 미검증이 아니다). 퍼즈 4000시드 클린.

#### UIA 알림 — 실기 확인 완료 (2026-08-26), 그리고 이 리포 두 번째 컨트롤 계층 계측
"보조기술 클라이언트가 필요해서 자동 검증 불가"로 적었던 항목인데, **내레이터를 켜는 대신 UIA 클라이언트를
직접 붙이면 된다**는 것이 답이었다. 내레이터는 이 검증에 오히려 맞지 않는다 — **말로만 나가고 로그가 없어**
결과를 되읽을 수 없다. 클라이언트를 붙이는 것이 `ListenerExists`를 true로 만드는 조건 그 자체이기도 하다.

`tools/uia-probe`(구독·집계) + `tools/uia-probe/drive-demo.ps1`(실입력 `SendInput` 주입). **반증까지 완료**:

| 입력 | 수정 있음 | 수정 없음 |
|---|---|---|
| 화살표 9회 | Selection 9 / Changed 0 | 0 / 0 |
| 타이핑 3자 | Changed 3 / Selection 3 | 0 / 0 |
| 백스페이스 3회 | Changed 3 / Selection 3 | 0 / 0 |
| **합계** | **Changed 6 / Selection 15** | **0 / 0** |

> **얕은 확인은 고장난 빌드에서도 통과한다.** 수정을 뺀 빌드에서도 에디터는 UIA 트리에 정상으로 잡히고
> (`ControlType.Edit`, 이름 "Rich text editor"), **`TextPattern` 지원도 True고**, `DocumentRange` 텍스트와
> `GetSelection()`까지 다 나온다. "UIA에 노출되는가"를 물으면 **0/0인 빌드가 그 질문에 합격한다** —
> 갈리는 것은 오직 이벤트다. 히트테스트 폴백·`AdjacentTopLevelParagraph`와 같은 계열의 함정이다.
> **화살표가 Selection만 올리고 Changed는 안 올리는 것**도 함께 확인했다(둘을 무조건 올렸다면 여기서 갈린다).

> ⚠️ `SendKeys`가 아니라 **`SendInput`**이어야 한다(WinUI는 저널 방식 주입을 무시한다).
> 스크립트는 데모가 실제로 포그라운드일 때만 키를 보낸다 — 아니면 중단한다(다른 앱에 타이핑 금지).

#### 상류 수렴 — RTF 손상 판정 (2026-08-28)
**이번 감사 라운드에서 상류 대조를 빠뜨렸다가 뒤늦게 돌린 결과다.** CLAUDE.md가 공유 설계 변경 시 필수로
정한 단계인데 13건을 고치는 동안 한 번도 안 했다. 돌려 보니 셋이 나왔다:

- **RTF 파라미터 토큰화** — 상류가 **이미 고쳤고 계약이 달랐다.** 상류는 자릿수 초과를 "없는 파라미터"로
  넘기고 손상 신호를 남기지 않는다. 우리는 던져서 `TryParse`가 손상으로 보고했다.
  → **상류로 수렴**(상세는 CHANGELOG). 결정 근거는 **우리 쪽이 자기 원칙과 어긋났다는 것** —
  `\fs-x` 수정의 근거가 "완전한 문서를 토큰 하나 때문에 버리지 말 것"인데 자릿수 초과는 파일을
  **열지도 못하게** 했다. malformed 토큰 ≠ damaged 문서.
- **홀로 선 `-`** — 우리가 맞고 상류에 결함이 있었다 → **2026-08-28 백포트 완료.**
- **CSS 퍼센트 색상** — 상류 정규식도 `(\d+)`뿐이었고, 게다가 `int.Parse`라 `rgb(99999999999,0,0)`이
  **`OverflowException`을 `ParseHtml` 밖으로 던졌다**(색 하나가 아니라 붙여넣기 전체가 죽는다) →
  **2026-08-28 백포트 완료.**
- ~~**서로게이트 페어**~~ — **오진이었다. 상류는 이미 완전히 처리한다.**
  `PrevCharBoundary`/`NextCharBoundary`가 Backspace·Delete·←·→ **네 자리 전부**에 들어가 있고,
  다만 `IsHighSurrogate`/`IsLowSurrogate`를 쓴다. 내가 `IsSurrogatePair` **한 토큰으로 grep**하고
  "한 곳도 없다 → 미수정"이라고 단정했다.
  > ⚠️ **CLAUDE.md가 경고한 그 실수를 그대로 반복했다** — "공개 표면 대조는 눈대중 말고 기계적으로"는
  > 표면에만 해당하는 규칙이 아니다. **상류에 결함이 있다는 주장은 grep이 아니라 실행으로 확인할 것.**
  > 나머지 둘도 그래서 다시 돌렸고(상류 테스트로 재현), 둘 다 실재했다.

> **수렴이 드러낸 것: 이제 잘못된 RTF 중 던지는 입력이 하나도 없다.** 오버플로·잘못된 hex 이스케이프·
> 절단·범위 밖 색/`cellx`/글꼴 크기·과대 `\pict`를 전부 찔러 봤는데 모두 정상 문서로 읽힌다. 파서가
> 실제로 견고해진 것인데, **그 부작용으로 `RichEditorDiagnostics` 테스트 5개가 관측할 fault를 잃었다**
> (손상 RTF를 fault 원천으로 쓰고 있었다). `ColorUtil.ParseHex`로 옮겼다.
> **교훈: 테스트가 "던지는 입력"에 의존하면, 그 입력을 안 던지게 만드는 개선이 테스트를 무너뜨린다.**
> 진단 계약은 그것을 일으키는 특정 결함과 분리해 둘 것.

#### 실기 확인이 아직 필요한 2건 (자동 검증 불가)
- **디바이스 유실 후 이미지 재디코드** — 디바이스 유실을 합성할 수 없다.
- **대화상자 중복 시 가드** — `XamlRoot`가 null이면 `ShowAsync` 전에 반환하고, 진짜 모달을 띄우면
  테스트가 멈춘다.

### 리팩토링 R1 (2026-08-15) — 셀 걷기 통합, 완료
빌드 0/0, 테스트 **309 → 318**, 퍼즈 2000시드 클린, 실기 확인 완료.

**이 코드베이스의 리팩토링 여지는 "God object 해체"가 아니라 같은 걷기의 사본이었다.** 셀 블록 리스트를
걷는 코드 4개(측정·그리기·히트테스트·캐럿)가 advance 산술을 각자 갖고 있었고, 넷의 주석이 전부
*"draw walk와 일치해야 한다"* 고 적혀 있었다 — 코드가 지킬 수 있는 불변식을 사람에게 부탁하는 상태.
`NextCellSlot` 하나로 합쳤고, 문단 그리기(최상위/셀 2개)는 `DrawParagraphContent`로,
순서 목록 번호(2개)는 `OrderedStartFor`로 합쳤다.

> **가장 중요한 발견은 리팩토링이 아니라 반증이었다.** 공유 advance에 **3px 오차를 주입해도 309개가
> 전부 통과**했다(0으로 만들어야 4개 실패). **블록이 둘 이상인 셀은 그동안 0% 커버였다.**
> `CellWalkTests` 9개 신설.

> ⚠️ **폴백이 또 결함을 가렸다.** 신설 테스트의 첫 판도 주입한 divergence를 놓쳤다 — 히트테스트가
> 모든 블록을 빗나가면 **마지막 문단으로 폴백**하고, 마지막 문단을 겨냥한 probe에는 그 폴백이
> *정답을 틀린 이유로* 돌려준다. **문단 동일성만 단정하면 통과한다.** 오프셋까지 봐야 갈리고
> (진짜 히트=0, 폴백=문단 길이), probe도 캐럿 **중앙이 아니라 상단 +1px**이어야 한다(중앙은 8px 여유가
> 있어 작은 drift를 삼킨다). 2026-08-06 캐럿 라운드의 `AdjacentTopLevelParagraph` 폴백과 **같은 계열**이다.

- ⚠️ **동작 변경(경계 사례)**: 셀 안 순서 목록 사이의 비목록 블록(구분선·이미지·중첩 표)이 이제 번호를
  **1부터 재시작**시킨다. 최상위는 처음부터 그랬고 셀만 계속 셌다 — 규칙이 둘이었고 양쪽 다 테스트가
  없었다. HTML `<ol>` 규칙(=최상위)으로 통일.
- **부수 수정**: 중첩 표 기하가 프레임당 두 번 조립되던 것. 최상위의 똑같은 중복과 **따로 찾아 따로
  고쳐야 했다**.

### 리팩토링 R2 (2026-08-15) — 문서 순서 걷기 통합, 완료
테스트 **318 → 324**. 상세는 CHANGELOG.

문단 순서를 만드는 코드가 **넷**이었고 그중 **셋의 주석이 "저쪽을 미러링한다"** 고 적고 있었다
(`ParagraphsInBlocks` · `TextRange.CollectParagraphs` · `TextPointer.CompareTo` · `UndoManager.WalkParagraphs`).
R1과 정확히 같은 모양 — 코드가 지킬 수 있는 불변식을 사람에게 부탁하는 것 — 이고, **이미 한 번 깨졌다**
(TextPointer 주석: 재귀가 없어 인라인 표 안 포인터가 index −1로 남아 선택 비교가 뒤집혔다).
`Documents/BlockWalk.cs`가 소유한다. `TextRange.BlockHolds`(네 번째 사본)도 흡수. 전부 `internal`.

> **반증이 또 구멍을 열었다**: 인라인 표 하강을 빼면 기존 테스트 **1개**가 잡지만, **피복 셀을 순서에
> 넣어도 318개가 전부 통과했다** — 주석 셋이 load-bearing이라 적어 둔 `LogicalCells()` 규칙이
> 미검증이었다. `BlockWalkTests` 6개 신설(헤드리스).
> ⚠️ **그 신설 테스트의 첫 판은 공허했다** — `MergeCells`는 피복 셀 내용을 앵커로 **옮기고 빈 문단으로
> 교체**하므로, 병합 *전*에 잡은 객체가 순서에 없다는 단정은 문서에 그 객체가 없어서 통과한다.
> 병합 *후* 격자에 남은 문단을 단정해야 한다.

**성능**: `ParagraphsInBlocks`는 키 입력마다 문서 전체를 도는 경로라 iterator 레이어 추가분을
**같은 세션 연속 A/B**로 확인 — 공유 1.358ms vs 지역 사본 1.417ms, 측정 한계 이하.

#### 남은 후보 (근거와 함께 — 다시 파기 전에 이것부터)
- **R2 무리 B는 보류**(`CollectLiveImageKeys`·`CheckImageLimit.Count`·`HasAnyImage`·
  `UndoManager.EstimateBytes`·`NormalizeBlockList`). **차이가 의도적이다**: 무리 A는 전부
  `LogicalCells()`(피복 셀은 내용이 아니다), 무리 B는 전부 `tb.Cells`(**모든 슬롯** — 이미지 수집·바이트
  추산·부모 배선은 피복 셀 것도 봐야 한다). 플래그 하나로 합칠 수는 있으나 얻는 게 적다.
  `CaretParagraphsIn`도 제외 — 인라인 표에 **일부러 안 내려간다**(캐럿은 U+FFFC에서 나간다).
- **R3 — 기각.** "블록 레이아웃 맵을 `ComputePageBreaks`에 먹이자"는 **제안 자체가 틀렸다**:
  맵은 **폭 하나로만 캐시**되는데(`_blockLayoutWidth` 단일 값), 연속 모드의 `GetPrintPageCount()`는
  **용지 폭**으로 페이지를 나눈다(화면 맵은 뷰포트 폭). 맵을 쓰게 하면 **호출마다 맵이 두 폭을 오가며
  전 문서 재측정**된다. 지금 안 쓰는 게 맞다. 페이지 모드에선 폭이 일치하지만, 인쇄 정확성 경로에
  모드 의존 분기를 넣고 얻는 게 **공유되는 y 누산 6줄**이라 남는 장사가 아니다.
  (`PlaceAtom` 커버리지 구멍도 여전히 사실이지만, **더 정확한 기각 사유는 폭 축이다**.)
- **하지 말 것**: 히트테스트를 레이아웃에서 분리(비자명 규칙 #1의 정반대, 기각됨) · `RichEditor`의 클래스
  분해(파일은 이미 partial 27개다. 생산적이었던 방향은 6단계의 **순수 함수 추출**이다).

#### 성능 측정의 함정 (실제로 밟았다)
리팩토링 후 수치가 **2배 나빠 보였다**(assign 72 → 135ms). `git stash`로 **리팩토링 전 코드를 같은
시점에** 재보니 **똑같이 134~162ms** — 그 사이 기계가 느려진 것이었고 회귀는 없었다.
> **살아 있는 데스크톱에서 시점이 다른 성능 수치를 비교하지 말 것.** A/B는 반드시 같은 세션에서,
> 가능하면 연속으로. 그리고 측정 전에 **떠 있는 데모 프로세스를 죽일 것**(Win2D 공유 디바이스를 쓴다).

### 전수조사 (2026-08-15) — 용량·메모리·성능 축, 완료
빌드 0/0, 테스트 **306 → 309**, 퍼즈 2000시드 클린. 상세는 CHANGELOG.

**한 문장 요약: 이 축은 정독으로는 아무것도 안 나왔고, 계측 하나가 넷을 냈다.** 임시로 카운터를 심어
"키 하나에 `ParagraphSig`가 몇 번 도는가"를 세자 구조가 그대로 보였다(2000문단에서 **4017회** =
문서 전체 2패스). 측정 하네스는 `PerfProbeTests`로 남겼다(`RICHEDITOR_PERF=1`).

- [x] **문단별 곁캐시가 문서에서 빠진 문단을 붙잡고 있었다**(메모리, 유일한 실제 결함) —
      `Dictionary<Paragraph, …>`는 sig 검증 덕에 낡을 수는 없어도 **잊을 수는 없다**. `Document.Blocks`
      에서 뺀 문단이 **전체 GC 후에도 도달 가능**함을 측정으로 확인했다. 넷 다 `ConditionalWeakTable`로.
      > **핵심 계약**: 모델 객체를 키로 캐시를 만들면 **그 객체가 문서를 떠나는 경로**를 함께 볼 것.
      > sig 검증은 *정확성*만 지키고 *수명*은 지키지 않는다. 무거운 네이티브 자원을 담은 캐시는 예외 —
      > 명시적 `Dispose`가 필요하므로 강한 참조 + 상한 + 축출로 남긴다(`_layoutCache`).
- [x] **측정 전용 레이아웃이 색·밑줄·취소선을 만들고 있었다** — DirectWrite는 그걸로 *그리지* 배치하지
      않는다. 문서 열기 **84.9 → 72.2ms**(2000문단). 전제는 `MeasureLayoutMatchesDrawLayout`이 고정.
- [x] **프레임당 낭비 2건** — 목록이 없는 문서에서도 보이는 문단마다 `BuildPlain`, 표 기하를 프레임당
      두 번 조립. 페이지 렌더 **1.18 → 0.83ms**.
- [x] **게시 다이어트 3단계** 78.0 → **74.4MB** — 안 쓰는 언어 `.mui` 84종 + 라이브러리 `.xml`/`.pdb`.

#### 측정된 한계 (재조사 방지)
- **AOT 네이티브 exe 14.5MB는 거의 바닥이다.** `IlcOptimizationPreference=Size` +
  `UseSystemResourceKeys` + `IlcFoldIdenticalMethodBodies` + 기능 스위치 4종을 전부 켜도
  **14.54 → 14.11MB(3%)** 뿐이고, `UseSystemResourceKeys`는 예외 메시지를 리소스 ID로 바꿔
  `RichEditorDiagnostics`의 보고를 못 쓰게 만든다. **0.4MB에 팔 물건이 아니다.**
- **`.winmd` ~2.7MB는 지워도 기동·렌더된다** — 그러나 WinRT 메타데이터는 활성화 시점에 지연 해석되므로
  첫 화면은 파일 피커·인쇄 대화상자에 대해 아무 증거가 아니다. **측정된 후보로만** 남긴다.
- **타이핑 지연은 문서 길이에 선형이고 그 기울기는 `ParagraphSig`다**(키당 문서 2패스: 블록 레이아웃
  맵 + `GetStatus`). Release 2000문단에서 **0.73ms**라 지금은 문제가 아니지만 2만 문단이면 체감 영역에
  들어간다. sig를 메모이즈하면 없앨 수 있으나 **모든 곁캐시의 무결성이 그 메모 하나에 걸리고**,
  호스트가 모델을 직접 고쳐도 다음 그리기에서 잡히는 현재 성질을 잃는다 — 실수요 전엔 하지 않는다.
- **문서 열기 비용의 대부분은 네이티브 `CanvasTextLayout` 생성**(2000문단 72ms ≈ 36µs/문단)이고,
  스크롤바를 재려면 전 문단을 재야 한다. 없애려면 화면 밖 문단을 **추정**하고 나중에 보정해야 하는데
  스크롤 썸이 떨리는 UX 트레이드오프라 별도 판단 사항.

### 전수조사 (2026-08-07) — 완료, 결함 **12건** + 커버리지 3건
빌드 0/0, 테스트 **265 → 294**, 퍼즈 20000시드 클린. 상세는 CHANGELOG.

**두 국면이었다.** 앞의 6건은 퍼즈/행렬이 잡았고(아래), 뒤의 6건은 **사용자 실기 검증 3회**가 잡았다 —
RTF 마커 주입 · 셀 문단 속성 누락 · 문단 배경 미기록 · 표 자동 맞춤 · 줄간격 미지정 · 목록 내어쓰기 없음.
> **관측**: 뒤의 6건은 전부 **모델이 아니라 "포맷이 소비자에게 말하는 내용"** 의 문제였다. 우리 왕복
> 테스트는 전부 통과하면서 Word/HWP에서만 틀렸다. 그래서 그 6건의 테스트는 **쓰여진 바이트**를 단정한다.
> 왕복 대칭성만 보는 테스트는 이 계열을 원리적으로 볼 수 없다.

**한 문장 요약: 퍼즈가 서식을 만들기만 하고 보지 않았다.** `case 3`/`4`/`12`가 처음부터 굵기·색·링크·
제목·인용·들여쓰기·목록·줄간격·셀 배경을 넣어 왔는데 `Shape()`가 그중 **아무것도** 기록하지 않았다.
2026-08-06 라운드의 "생성과 관찰은 짝" 규칙이 **반대 방향으로** 깨져 있던 것이고, 짝을 맞추자 결함 5건이
나왔다. 안 만들던 축(이탤릭·밑줄/취소선·글꼴·크기·정렬·마커·여백·대체 텍스트)도 생성에 넣었다.

**두 번째 수단이 더 중요했다 — 왕복 멱등성은 "매 회차가 똑같이 버리는 것"을 원리적으로 못 본다.**
JSON/`.flow`는 자체 저장 형식이라 무손실이어야 하므로 **원본과 대조**하는 판을 새로 뒀다
(`RandomDocuments_SurviveTheNativeFormatsWithoutLoss`). HTML·RTF는 문서화된 손실이 있어 멱등성만 적용한다.
> **핵심 계약**: 멱등 테스트는 *누적*을 잡고 *균일한 손실*은 못 잡는다. 무손실이어야 하는 포맷에는
> 원본 대조를 따로 둘 것 — 셀 문단 배경(결함 1)은 1회차부터 사라져서 멱등 테스트에 완벽히 투명했다.

- [x] **셀 안 문단 배경색이 JSON/`.flow`에서 소실** — 레거시 한-문단 셀 인코딩이 `Background` 하나를
      셀의 채움과 문단의 채움 둘에 공유하고 셀 대입이 나중에 온다. 문단이 채움을 가질 때만 `"Cell"`
      래퍼를 쓴다(형식 불변, 리더 변경 없음).
- [x] **HTML: 셀 문단이 맨 인라인 + `<br>`로 나가 문단 서식 전멸** — 클립보드 HTML도 같은 경로라
      글머리표 셀이 Word에서 그냥 줄이 됐다. **리더는 원래 할 수 있었다**(쓰는 쪽만 못 했다).
- [x] **HTML: `<br>`가 문단 경계가 아니라 두 문단 셀이 한 문단으로 붕괴** — **붕괴가 멱등**이라
      왕복 퍼즈에 투명했다. 문단 둘 이상인 셀은 전부 요소로.
- [x] **HTML: 그림이 든 문단이 문단 서식 전멸**(최상위에서도) — `HasBlockOrMedia`가 `BlockLeaf`보다
      먼저 와서 `<img>` 하나에 `<p style>`이 컨테이너가 됐다. **미디어만** 든 경우로 좁혀 고쳤다.
- [x] **HTML: 문단 여백 3종을 아예 쓰지 않아 저장마다 기본값으로 초기화** — CSS + `data-are-m` 마커,
      읽기는 마커만(외부 여백을 읽으면 웹 붙여넣기가 그 페이지의 세로 리듬을 들고 온다).
- [x] **PDF 내보내기 구조 검증 신설** — `PdfWriter`는 테스트가 0개였다. xref 오프셋·20바이트 고정폭·
      `startxref`·스트림 `/Length`·`/Kids`. 반증 확인 완료(오프셋 +1 심으면 2개 실패). **결함은 없었다.**
- [x] **퍼즈 시그니처를 런 경계에 무관하게** — 같은 서식의 인접 런 병합은 로더가 의도적으로 하는
      정규화(`RunNormalizer`)인데 시그니처가 그걸 차이로 보고했다(20000시드에서 12건). 이런 위양성이
      진짜 발견을 묻는다.

#### 실기 확인이 잡은 결함 1건 + 렌더 픽셀 테스트 신설
위 수정들을 데모에서 보려고 **셀 서식 표를 데모 샘플에 넣자마자** 나왔다: 문단 배경이 모든 포맷을
왕복하고 모델에도 있는데 **화면에 아무것도 안 나왔다.** `DrawCellBlockList`가 런 배경·목록 마커·
하이라이트·선택·텍스트는 그리면서 **문단 배경과 인용 막대는 그리지 않았다**(최상위 루프는 둘 다 그린다).
같은 파일 주석이 목록 마커에 대해 똑같은 누락을 기록해 뒀다 — **같은 계열의 남은 한 쌍**이었다.
> **핵심 계약**: 문단 레벨 속성을 새로 살리면 **최상위 루프와 `DrawCellBlockList` 둘 다** 볼 것.
> 두 경로가 갈라져 있고, 모델·포매터 테스트는 원리적으로 이 차이를 볼 수 없다(모델은 틀린 데가 없다).

그리고 이걸 계기로 **이 리포 최초의 렌더 픽셀 테스트**를 세웠다(로드맵이 꼽아 온 격차: 상류 17개 vs 포트 0개).
길은 `RenderPrintPage`다 — `CanvasDevice.GetSharedDevice()`에 오프스크린으로 그리므로 **UI 스레드는
필요하지만 비주얼 트리는 필요 없다**. `RenderPixelTests` 4개, 반증 확인 완료(그리기 2개를 되돌리면
해당 2개만 실패, 대조군 2개는 통과).
> ⚠ **데모 캡처의 한계(실측)**: 창을 작업 영역보다 크게 만들 수 없다 — `SetWindowPos`/`MoveWindow`로
> 높이 2300, 음수 Y까지 시도했지만 **1084로 클램프**된다. 그리고 WinUI는 blind SendKeys를 막아 스크롤도
> 못 한다. 즉 `--page=` + PrintWindow 레시피는 **첫 화면만** 검증할 수 있다 — 확인이 필요한 내용은
> 데모 샘플의 앞쪽에 둘 것(이번에 그렇게 옮겼다).

#### 사용자 실기 검증이 잡은 결함 — RTF 목록 마커가 내용에 주입되던 것
**Word·HWP·브라우저 붙여넣기를 사람이 확인한 결과가 이걸 열었다.** HWP 캡처에 `■`가 딴 줄에 혼자
떠 있었고, 원인을 따라가니 RTF writer가 마커를 **리터럴 텍스트 + `\tab`** 으로 쓰고 있었다. 그래서
`.rtf`로 저장→열기가 목록 항목을 평문으로 만들면서 **글리프를 사용자 텍스트에 주입**했다
(`P{list=Bullet}[항목]` → `P{list=None}["•\t항목"]`). 손실이 아니라 **내용 주입**이다.

> **퍼즈가 왜 못 봤나**: 결과가 **완벽히 멱등**이다. 2회차가 1회차와 글자 단위로 같다 — 마커는
> `ListType`이 남아 있는 문단에만 쓰이고 그 문단은 이제 `ListType`이 없기 때문이다. 이 세션이 세운
> 원본 대조 판도 JSON/`.flow`만 덮었다(RTF는 "문서화된 손실"로 제외 — 주입일 줄은 몰랐다).
> **교훈**: "문서화된 손실"로 제외한 포맷도 **손실인지 변조인지**는 확인해야 한다.

해법: **마커를 일반 텍스트로 두고 그것이 구조임을 알리는 자체 태그**를 앞에 붙인다 —
`{\*\armkb<code>}`/`{\*\armkn<code>}`. 무시 가능 그룹이라 **다른 모든 리더가 건너뛰고 뒤 텍스트를 그대로
렌더**하며, 태그는 우리 리더에게 "다음 `\tab`까지는 마커"라고 말하고 파라미터가 정확한 스타일을 싣는다.
`{\*\arinline}`과 같은 idiom. `ListType`은 물론 **마커 스타일까지**(▪ vs •, `1)` vs `1.`) 복원된다.

> ⚠️ **실기가 설계를 한 번 되돌렸다.** 처음엔 표준 `{\pntext}{\*\pn}` 쌍을 썼고 Word는 진짜 목록을
> 만들었지만 **HWP는 둘 다 무시해서 마커가 통째로 사라졌다**(사용자 캡처). 한쪽에서 사라지는 것보다
> 양쪽에서 리터럴로 보이는 것이 낫다 — 이 트레이드오프는 의식적으로 택한 것이다.
> **읽는 쪽의 `{\*\pn}` 지원은 유지**했다: Word가 그렇게 쓰므로 들어오는 Word 목록이 `ListType`을
> 얻는다(실측 확인). **HWP는 RTF 목록을 구현하지 않는다** — 중첩 표와 같은 계열의 사실이다.
> 리더의 마커 삼킴 상태는 `\par`/`\pard`에서 반드시 해제된다(손상 입력이 내용을 삼키지 못하게).

#### 측정된 포맷 손실 (속성 × 포맷 × 위치 행렬, 재조사 방지)
런 9종 + 문단 12종을 최상위와 셀 안에서 네 포맷에 통과시켜 **측정**했다. 위 5건을 고친 뒤 남은 것:
- **JSON/`.flow`: 손실 없음**(측정한 전 항목 보존). 무손실 계약이 이제 퍼즈로 지켜진다.
- **HTML**: 문단 속성 전부 보존(최상위·셀 동일). `PageSetup`과 `RowHeights`는 미보존.
- **RTF**: 런 서식 9종 전부 보존. **목록은 종류와 마커까지 보존**(아래 수정 전엔 버렸고, 그보다 나빴다).
  정렬·들여쓰기·줄간격은 **최상위와 셀 양쪽에서** 보존(아래 수정 전엔 셀에서만 버렸다).
  남은 손실: **제목·인용·문단 배경·`ListLevel`** — 이 넷은 최상위·셀 동일하므로 진짜 표현력 한계다.
  이미지 **대체 텍스트**와 `PageSetup`도 RTF에 자리가 없다.
  > ⚠️ **이 줄의 이전 판이 틀렸다.** "RTF의 문단 레벨 손실은 최상위·셀이 동일하므로 일관된 표현력
  > 한계"라고 적었는데, **같은 행렬의 내 데이터가 그걸 반박하고 있었다** — `para.align`/`indent`/
  > `lineSpace`/`lineHeight`는 `top=ok, cell=≠`였다. 제목·인용에서 본 대칭을 문단 속성 전체로
  > 일반화해 버린 것이고, 그 네 줄이 전부 **셀 writer의 하드코딩 `\ql` 하나**였다(아래 수정).
  > **교훈**: 행렬을 요약할 때 요약이 각 줄과 맞는지 다시 볼 것 — 비대칭 한 칸이 곧 누락의 증거다.

#### 상류 백포트 후보 (전부 대조로 확인 — 상류에 그대로 있음)
- **셀 문단 배경 소실**: 상류 `DocumentSerializer.cs:192` `cdto.Background = BrushToString(...)`와 읽는 쪽
  `para.Background = null`이 **글자 그대로 동일**하다. `"Cell"` 래퍼도 상류에 있어 `.flow` 호환 유지된다.
- **HTML 셀 문단 서식/붕괴**: 상류 `firstCellPara` 판은 포트가 이미 고친 개선(“앞 블록이 문단일 때만
  `<br>`”)조차 없어서 **중첩 표·이미지 뒤에도 `<br>`가 붙는다** — 포트보다 한 단계 더 나쁘다.
- **그림이 든 문단의 서식 소실**: 상류 리더도 `HasBlockOrMedia` → `BlockLeaf` 순서가 동일하다.
- **문단 여백**: 상류도 HTML에 쓰지 않는다.
- **RTF 목록 마커 주입**: 상류도 `RtfDocumentFormatter.cs:858`/`1015`에서 마커를 리터럴 텍스트로 쓰고,
  리더가 마커를 구조로 인식할 수단이 없다 — writer의 태그와 리더의 삼킴 상태를 함께 옮겨야 한다
  (상류의 `pntext` 스킵만으로는 HWP에서 마커가 사라지는 쪽이 된다 — 우리가 그 판을 실기로 되돌렸다).
- **셀 문단 속성 누락**: 상류는 더 나쁘다 — 셀을 `\pard\intbl`로만 열고(`:955`/`962`/`991`) 정렬도
  `\itap`도 안 쓴다. 즉 셀 문단의 정렬·들여쓰기·줄간격이 전부 빠진다.

#### 이번 라운드에서 확인만 하고 고치지 않은 것
- **상류의 뷰어 이미지 복사 수정(`ec73920`)은 백포트 대상이 아니다** — 상류가 포트에 맞춰 고친 것이고,
  포트는 `ChooseContextMenu`가 객체를 읽기 전용보다 먼저 두고 이미지 메뉴가 편집 동사를 전부
  `!IsReadOnly`로 게이트한다(대조로 확인). 뷰어에서 저장(`ImageSaveHandler`)만 열려 있는 것은 의도다.
- **`RichEditorToolbar.Target`/`ShowFileActions`, `RichEditorView.ShowStatusBar` 등이 CLR 속성**(상류는 DP).
  XAML 바인딩이 안 되는 실제 격차지만 코드 전용 라이브러리라는 설계와 API 동결 때문에 **추가**로만
  가능하다(`*Property` 신설은 non-breaking) → **1.1 후보**. 기계적 표면 diff로 확인했다.

#### 실기 검증이 남긴 한계 3건 (2026-08-07, 재조사 방지)
사용자 왕복 검증 3회로 결함 6건을 더 잡고 남은 것들. **고칠 수 없거나, 우리 쪽 문제가 아니다.**
- **HWP가 구분선을 렌더하지 않는다** — 우리는 "아래 테두리를 가진 빈 문단"으로 쓰고 **Word는 정상 표시**
  한다(캡처 확인). RTF에 가로선 제어어가 따로 없어 이게 표준 관용이다. **HWP의 RTF 미구현 계열**이고,
  중첩 표(위 절)와 같은 성격이다.
- **HWP 줄간격이 편집기와 다르다** — 미지정 문단을 `\sl240\slmult1`(단일)로 **명시**하도록 바꿨는데도
  다르다. HWP의 100%는 글자 크기 기준이라 자연 행간보다 좁다(HWP 기본은 160%). 어느 값이 편집기와
  맞는지는 HWP를 봐야 정할 수 있어 **현재 값을 유지하고 알려진 차이로 남긴다**(사용자 결정).
- **브라우저의 다열 레이아웃은 한 열로 펼쳐진다** — 결함이 아니라 HTML의 성질이다. 요즘 웹의 여러 열은
  `<table>`이 아니라 CSS grid/flex `<div>`이고, **마크업에 "열"이라는 구조가 없다**(배치는 CSS에만 있다).
  복원하려면 CSS 레이아웃 엔진이 필요하고, Word를 포함한 모든 에디터가 똑같이 펼친다.

> **Word에서 문단 서식이 안 들어오는 건 우리 데이터 문제가 아니다** — 실제 클립보드 바이트를 덤프해
> 정렬(`\pard\qc`)·배경(`\cbpat`)·표 너비(`\trautofit0\trftsWidth3\trwWidth`)가 **모두 들어 있음을
> 확인**했고, HWP는 같은 바이트로 배경을 받는다. 증상이 **문자 서식은 살고 문단 서식만 통째로 죽는**
> 형태인데, 그것이 정확히 Word의 **"서식 병합"** 붙여넣기 동작이다(표가 용지 폭으로 늘어나는 것도 같은
> 원인 — 대상 표 스타일). 다음에 같은 리포트를 받으면 **붙여넣기 옵션부터** 확인할 것.

---

## 1.2 이후 감사·백포트 라운드 (2026-09-20 ~ 2026-12-05, 1.3.0·1.4.0·1.4.1) — 완료

> 2026-12-20 `Project_Roadmap.md`에서 옮김. 원래 순서(최신 항목이 위) 그대로다. 릴리스 체크리스트와 당시의
> "다음 우선순위 (1.3)"도 기록으로 남겼다. 지금 유효한 결정·레시피·한계는 로드맵에 있다.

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

# WinUIRichEditor 문서 형식 명세 (Document Format Specification)

이 문서는 WinUIRichEditor가 문서를 저장/교환하는 두 가지 자체 형식을 정의한다. 이 형식은
AvaloniaRichEditor와 **형식 호환**(동일 DTO·직렬화 규칙)이라 두 에디터 간 문서가 그대로 왕복하고, 2026-10-01부터는 **한 문서를 같은 바이트로 쓴다**(둘 다 로드 시 같은 서식의 run을 합치고, 색은 `#AARRGGBB`, 필드 순서도 같다). 두 레포가 같은 정본 파일 `tests/…/Fixtures/format-1.0-interchange.json`을 두고 "읽고 다시 쓰면 바이트 동일"을 각자 테스트한다 — 어느 쪽이 쓰는 방식을 바꾸면 바꾼 쪽의 시험이 실패한다.

| 형식 | 용도 | 진입점 API |
|---|---|---|
| **JSON 문자열** (포맷 v1.0) | 임베드·DB TEXT 컬럼·diff·이식 | `DocumentSerializer.Serialize()` / `Deserialize()` |
| **`.flow` 패키지** (ZIP 컨테이너) | 파일로 주고받기 (base64 오버헤드 제거) | `DocumentPackage.Save()` / `Load()` |

HTML 입출력(`HtmlDocumentFormatter.ToHtml`/`ParseHtml`)은 **교환용**이며 손실이 있을 수 있다(예: 행 높이, 탭 위치, 일부 여백). 무손실 보존이 필요하면 JSON/`.flow`를 사용한다.

`Run.Tag`(호스트 표식)는 **어느 형식에도 쓰이지 않는** 실행 중 데이터다 — JSON/`.flow`·HTML 출력은 Tag가 있든 없든 같은 바이트다(편집·실행 취소·앱 안 복사는 보존한다). 호스트가 직접 쓴 HTML의 `data-are-tag="…"` 속성만 읽을 때 `Run.Tag`로 복원된다.

> 컨트롤 수준 편의 래퍼는 `RichEditor.ToJson()`/`LoadJson()`/`SavePackageAsync()`/`LoadPackageAsync()`다. 에디터의 로드 경로는 **엄격**하다 — `Blocks` 없는 JSON은 `JsonException`, `document.json` 없는 zip은 `InvalidDataException`으로 거부하고 **열린 문서를 지킨다**. 정적 `DocumentSerializer.Deserialize`는 그보다 관대하다: 유효하지 않은 JSON은 똑같이 `JsonException`이지만, `Blocks` 없는 객체는 빈 문서로 읽고 더 새로운 메이저 버전도 거부하지 않는다.
>
> 구현 소스: [`DocumentSerializer.cs`](../src/WinUIRichEditor/Formatters/DocumentSerializer.cs), [`DocumentPackage.cs`](../src/WinUIRichEditor/Formatters/DocumentPackage.cs). 이 명세와 코드가 다르면 코드가 우선이고, 이 문서를 고친다.

---

## 1. 문서 모델 개요

직렬화 형식을 이해하려면 메모리 모델의 불변식을 알아야 한다.

```
FlowDocument
└─ Blocks: Block[]            ← 최상위 블록은 형제(sibling)로 평탄하게 나열
   ├─ Paragraph               ← 텍스트 문단 (리스트 항목·제목·인용 포함)
   │  └─ Inlines: Inline[]
   │     ├─ Run               ← 단일 서식의 연속 텍스트
   │     ├─ InlineImage       ← 글자처럼 취급되는 작은 이미지 (논리적으로 1글자)
   │     └─ InlineTable       ← 글자처럼 취급되는 표 (HWP식, 논리적으로 1글자) — TableBlock 래핑
   ├─ TableBlock              ← 표. 각 셀(TableCell.Blocks)은 블록 리스트(문단·이미지·구분선·중첩 표)
   ├─ ImageBlock              ← 독립 블록 이미지
   └─ DividerBlock            ← 수평 구분선 (<hr>)
```

핵심 불변식:

- **비-Run 인라인 = 1글자.** 오프셋·길이 계산에서 `InlineImage`·`InlineTable`은 항상 1문자(개념상 U+FFFC)로 센다(원자 객체). 인라인 표는 `TableBlock`을 래핑해 글자처럼 줄 안에 흐르되 셀 편집·네비·리사이즈가 모두 동작한다.
- **하나의 Paragraph가 여러 줄을 가질 수 있다.** `Run.Text` 안의 `\n`은 하드 줄바꿈이다(Shift+Enter 소프트 줄바꿈, 붙여넣기·로드로 유입). 리스트 문단에서는 줄마다 별도의 마커가 그려진다.
- **표 셀은 블록 리스트다(`TableCell.Blocks`).** 셀은 여러 문단·블록이미지·구분선·중첩 표를 담을 수 있다. 셀 안 Enter는 문단을 분할한다(하드 `\n` 아님). 호환을 위해 평범한 1문단 셀은 레거시 단일-문단 형식으로 직렬화되고, 다중 블록/비문단 셀만 `Type="Cell"` 래퍼로 인코딩된다(중첩 표는 블록 DTO 재귀).
- **로드 시 정규화(NormalizeBlocks).** 문서의 처음/끝, 그리고 연속한 비문단 블록 사이에는 문단이 보장되도록 에디터가 빈 Paragraph를 삽입할 수 있다. 따라서 *직렬화 → 역직렬화 → 직렬화*에서 빈 문단이 추가될 수 있다(내용 손실은 없음).

---

## 2. JSON 형식 (포맷 v1.0)

### 2.1 직렬화 일반 규칙

- 인코딩: UTF-8, `System.Text.Json` 소스 생성 컨텍스트(AOT 호환). **들여쓰기 없음**(2026-10-01부터, AvaloniaRichEditor와 같은 날).
- **한글 등 비ASCII 글자는 이스케이프하지 않는다**(`JavaScriptEncoder.Create(UnicodeRanges.All)`). HTML에 민감한 `<`·`>`·`&`·`'`·`"`·`+`와 역따옴표, 그리고 기본 다국어 평면 밖의 글자(이모지 등, `\uD83D\uDE00`처럼)는 여전히 이스케이프한다.
- **판독기가 없을 때 가정하는 값과 같은 필드는 쓰지 않는다**(아래 필드 표의 "읽기 기본값"). `Type`이 `"Paragraph"`/`"Run"`이면 `Type`도 생략한다. 두 에디터의 1.0 이후 모든 판독기가 그대로 읽는다(AvaloniaRichEditor는 구 트리로 직접 확인했고, WinUIRichEditor는 그쪽이 옛 형식과 새 형식으로 쓴 같은 문서를 똑같이 읽는 시험으로 확인한다).
- **판독기는 모르는 필드를 무시해야 한다**(System.Text.Json 기본 동작). 전방 호환의 근거.
- **손상된 입력은 예외다**: 유효하지 않은 JSON은 `JsonException`, `Blocks` 없는 JSON은 로드 경로(`LoadJson`·`LoadJsonAsync`·`LoadPackageAsync`)에서 `JsonException`. 리터럴 `null`은 빈 문서.

### 2.2 루트: `FlowDocumentDto`

```jsonc
{
  "Version": "1.0",              // 포맷 버전(SemVer 문자열). 레거시 정수(1·2)도 읽음, 없으면 "1"
  "Blocks": [ /* BlockDto[] */ ],
  "Images": {                    // 이미지 풀 (이미지가 없으면 생략)
    "<SHA256 hex(대문자)>": { "Data": "<base64>", "MimeType": "image/jpeg" }
  },
  "PageSetup": {                 // 선택 — 연속(Continuous) 문서에는 없다
    "PageSize": "A4", "Orientation": "Portrait", "ShowPageBoundaries": true,
    "Header": "머리글", "Footer": "꼬리말",   // 없으면 생략
    "ShowPageNumbers": false,
    "MarginLeft": 20, "MarginTop": 20, "MarginRight": 20, "MarginBottom": 20 // mm. 기본값 15인 쪽은 생략
  },
  "HeadingFormat": 1,            // 선택 — 1이면 제목의 굵게·크기가 이미 런에 적혀 있다
  "DefaultTabStop": 60           // 선택 — 기본 탭 간격 px. 없으면 48
}
```

- **`PageSetup`**: 열거형은 이름으로 쓴다(모르는 값은 기본값으로 degrade). AvaloniaRichEditor도 같은 객체를 읽고 쓴다(여백 포함).
- **`HeadingFormat`**(1.2.0 도입): `1`은 제목의 굵게·제목 크기가 **런의 글자 속성으로 저장돼 있다**는 표시다.
  이 표식이 없는 파일(옛 버전이 쓴 것)은 렌더러가 제목을 강제하던 시절의 것이라, **에디터가 받을 때 한 번**
  런에 적어 넣는다(`HeadingStyle.Materialize`). **판독기는 변환하지 않는다** — 저장된 모델 그대로 읽는다.
  AvaloniaRichEditor도 2026-10-01부터 같은 모델·같은 표식이다(그 전의 판은 표식을 몰라 저장할 때 버렸고, 굵게를 끈 제목을 다시 굵게 그렸다).
- **`DefaultTabStop`**(1.5.0 도입): 마지막 탭 위치를 지난 탭이 가는 간격(px). **본문 왼쪽 끝**에서 센다(들여쓴 문단에서도 — 문단의 `TabStops`가 글 시작에서 세는 것과 다르다). **탭 위치가 있는 문단에만** 쓰인다. 0 이하는 없는 것으로 읽는다. RTF의 `\deftab`과 같다.

#### 버전 이력

> **버전 표기**: 포맷 버전은 **SemVer 문자열**(`"Version": "1.0"`)이다. **레거시 정수형(`1`·`2`)도 그대로 읽는다**(둘 다 `"1.0"`보다 오래된 형식). 필드가 없으면 `"1"`(레거시)로 간주.
> 판독기가 분기하는 것은 **메이저**뿐이다: 로드 경로는 메이저가 지원 범위(현재 1)보다 큰 문서를 `JsonException`으로 거부한다(§4). 공개 `DocumentSerializer.Deserialize`는 관대하게 읽는다.

| 버전 | 변경 | 읽기 호환 |
|---|---|---|
| (없음)/`1` | 초기 형식. 이미지는 블록마다 인라인 base64(`ImageBase64`) | 항상 지원(레거시 폴백) |
| `2` | 문서 수준 `Images` 풀 도입. 블록은 `ImageRef`(SHA-256 hex 키)로 참조. 동일 이미지 1회 저장 | v1 필드(`ImageBase64`, `IsListItem`)는 읽기 폴백 유지 |
| `"1.0"` (현재) | 안정 기준선. 정수→SemVer 표기 전환 + 이미지 풀 + **글자 크기 pt** + **비례 줄 간격(`LineSpacing`)** | 레거시 정수 버전 문서를 그대로 읽음 |

> 버전 문자열은 `"1.0"`에서 움직이지 않는다. 그 뒤에 더해진 것(`PageSetup`, 1.2.0의 `HeadingFormat`, 1.5.0의 `TabStops`·`DefaultTabStop`, 1.6.0의 `Borders`)은 전부
> **선택 필드**라 모르는 판독기가 무시하면 그만이다.

- 풀 키 = **원본 인코딩 바이트의 SHA-256, 대문자 16진 문자열** (`Convert.ToHexString`).
- 로드 시 풀 항목은 한 번만 디코드되고, 같은 키를 참조하는 모든 블록이 **동일한 `byte[]` 인스턴스를 공유**한다.
- 이미지 바이트는 **원본 인코딩 그대로**(JPEG는 JPEG로) 저장한다 — 재인코딩 금지. `RawBytes` 없이 디코드된 `CanvasBitmap`만 있는 이미지는 PNG로 1회 인코딩 후 풀에 합류한다(`ImageEncoder`). 디코드는 디바이스 바인딩이라 렌더 계층(`ImageCache`)이 담당하고, 자연 픽셀 크기는 인코딩 헤더에서 동기 파싱한다(`ImageInfo`).
- **글자 크기 단위 = pt**: `FontSize`는 **pt**로 저장된다(이전 px). 읽을 때 바꿔 주지는 않으므로, 레거시 정수 버전(px 시절)으로 저장된 구 문서는 같은 숫자를 pt로 읽어 약 33% 크게 보인다. 포맷 버전 `"1.0"`이 pt 기준 형식을 표시한다.

### 2.3 블록: `BlockDto`

블록은 `Type` 판별자를 가진 평면(flat) 객체다. 값: `"Paragraph"`(기본 — 쓰지 않는다), `"Table"`, `"Image"`, `"Divider"`. 알 수 없는 `Type`은 그 텍스트를 가진 Paragraph로 읽히고 `RichEditorDiagnostics`에 `NotSupportedException`으로 보고된다(저장하면 그 블록은 빠진다).

#### 공통 필드 (모든 블록)

아래 모든 표에서 **"읽기 기본값"과 같은 값은 쓰지 않는다**.

| 필드 | 타입 | 읽기 기본값 |
|---|---|---|
| `Indent` | number? | 0 (왼쪽 여백 px) |
| `MarginTop` | number? | 문단 **0**. 표·이미지·구분선은 **자동**(NaN = `Block.AutoTopMargin`) — 자동일 때 생략, 0을 포함한 명시 값은 기록 |
| `MarginBottom` | number? | **문단·Divider는 0**, 이미지·표는 **10**. (1.2.0에서 문단 기본값이 10 → 0으로 바뀌었다 — HWP처럼 줄 간격만으로 문단을 나눈다. 저장된 파일은 값을 적어 두므로 그대로다.) |

#### `Type: "Paragraph"`

| 필드 | 타입 | 의미 / 읽기 규칙 |
|---|---|---|
| `Inlines` | InlineDto[] | 인라인 목록 (아래 §2.4) |
| `TextAlignment` | string | `Microsoft.UI.Xaml.TextAlignment` 이름(`"Left"`/`"Center"`/`"Right"`/`"Justify"` 등). 파싱 실패 시 Left (레거시 Avalonia 이름과 동일해 그대로 호환) |
| `LineHeight` | number? | 절대 줄 높이 px("고정값"). 없으면 NaN(=미설정). `LineSpacing` 설정 시 무시됨 |
| `LineSpacing` | number? | 비례 줄 간격 배수(HWP %÷100 — 줄 높이 = 문단에서 가장 큰 글자 크기 × 값). 없으면 NaN이고 **그리기 기본값은 1.6(160%)** — 1.2.0에서 폰트 고유 높이(≈1.2)에서 바뀌었다. `LineHeight`보다 우선 |
| `MarginRight` | number? | 오른쪽 여백 px(줄바꿈 폭 축소). **문단 전용**. 없으면 0 |
| `ListType` | string | `"None"`/`"Bullet"`/`"Ordered"`. 파싱 실패 시 레거시 `IsListItem` 참조 |
| `ListMarker` | string? | 글머리표/번호 모양: `Disc`/`Circle`/`Square`/`Dash`(글머리표), `Decimal`/`DecimalParen`/`LowerAlpha`/`UpperAlpha`/`LowerRoman`(번호). 없으면 `Default`(•/"1.") |
| `IsListItem` | bool? | **v1 레거시, 읽기 전용 폴백**: `ListType` 없고 true면 Bullet. 쓰지 않는다 |
| `ListLevel` | int? | 중첩 리스트 깊이 (0=최상위). 읽을 때 0~8로 자른다 |
| `HeadingLevel` | int? | 0=본문, 1~6=h1~h6 |
| `Background` | string? | 문단/셀 배경색 (색상 형식은 §2.5) |
| `IsQuote` | bool? | 인용 블록(blockquote) 여부 |
| `TabStops` | TabStopDto[]? | 문단의 탭 위치(1.5.0). 없으면 생략한다 |

`TabStopDto`: `{ "Position": 240.5, "Align": "Right", "Leader": "Dot" }`

| 필드 | 타입 | 의미 / 읽기 규칙 |
|---|---|---|
| `Position` | number | **문단의 글이 시작하는 곳**(`Indent`와 목록 여백 다음)에서 잰 거리 px. RTF의 `\tx`는 여백에서 재므로 `\li`를 빼고 읽는다 |
| `Align` | string? | `"Center"`/`"Right"`/`"Decimal"`. 없거나 모르는 이름이면 Left. Decimal은 탭 뒤의 첫 수에서 소수점을, 소수점이 없으면 수의 끝을 맞춘다 |
| `Leader` | string? | 탭 자리를 채우는 것: `"Dot"`/`"Hyphen"`/`"Underline"`. 없거나 모르는 이름이면 빈칸 |

위치가 작은 것부터 쓴다. 읽을 때 순서를 맞추고, 음수인 것과 같은 위치에 거듭 나온 것(앞의 것이 남는다), 64개를 넘는 것은 버린다. 이 컨트롤은 읽고 쓰기만 하고 아직 탭을 그 위치에 맞춰 그리지 않는다(AvaloniaRichEditor는 그린다).

#### `Type: "Image"` (블록 이미지)

| 필드 | 타입 | 의미 / 읽기 규칙 |
|---|---|---|
| `ImageRef` | string? | `Images` 풀 키 (현행 작성 방식) |
| `ImageBase64` | string? | **v1 레거시 읽기 폴백**: 인라인 base64. `ImageRef`가 풀에서 해석되면 무시 |
| `MimeType` | string? | `ImageBase64` 바이트의 MIME. 없으면 `image/png`(레거시는 항상 PNG였음) |
| `Width`, `Height` | number? | 표시 크기 px. NaN이면 생략하고, 없으면 NaN(자연 크기, 렌더 폴백 200) |
| `Alt` | string? | 대체 텍스트(접근성). 없으면 생략 |

#### `Type: "Table"`

| 필드 | 타입 | 의미 / 읽기 규칙 |
|---|---|---|
| `Rows`, `Columns` | int? | 행/열 수. **쓰지 않는다** — 판독기는 `Cells` 격자에서 재계산한다 |
| `ColumnWidths` | number[] | 열 너비 px (열 수만큼) |
| `RowHeights` | number[]? | 행 최소 높이 px. **없음·빈 배열·0 = 자동**. 비어 있으면 쓰지 않는다 |
| `Cells` | BlockDto[][] | 행 우선(row-major) **밀집 격자**. 평범한 1문단 셀은 Paragraph형 BlockDto(레거시 호환), 다중 블록·비문단 셀은 `Type:"Cell"` 래퍼(아래). 병합으로 가려진 칸도 자리는 유지 |
| `ColSpans`, `RowSpans` | int[][]? | 셀 병합 격자(밀집, `Cells`와 같은 크기). 앵커 셀=병합 칸 수(평범한 셀은 1), **가려진(covered) 셀=0**. 없으면 전부 1×1 — **병합이 없는 표는 쓰지 않는다** |
| `Borders` | object? | 표의 선(1.6.0). 변 여섯 `Top`·`Bottom`·`Left`·`Right`·`InsideH`·`InsideV`를 가진 객체이고, 변 하나는 `{"Style":"None"}`처럼 선 하나다. **선이 있는 표는 쓰지 않는다.** 여섯 변이 모두 선 없음(`Style`이 `"None"`이거나 `Width`가 0 이하)이면 선 없는 표(`HasBorders = false`)로 읽고, 그 밖의 값은 기본 선으로 읽는다 |

가져오기 상한(신뢰할 수 없는 입력): 표는 **1,000열·25만 셀·중첩 32단(`TableNesting.Max`)**까지 읽고 넘는 셀은 버리며 더 깊은 중첩은 평탄화한다(JSON 파서 자체도 `MaxDepth = 320`).
행이 하나도 없는 표(`"Cells": []`)는 표가 아니다 — 블록이든 인라인이든 읽지 않는다(두 에디터 공통).

병합 규약: 병합 영역의 왼쪽-위 셀이 **앵커**이며 `ColSpans[r][c]`/`RowSpans[r][c]`에 병합 크기를 갖는다. 영역 내 나머지 칸은 두 배열 모두 0으로 마킹되고, 그 칸의 `Cells` 내용은 무시된다(빈 문단 권장). 격자는 항상 직사각형이어야 한다.

다중 블록 셀(`Type: "Cell"`): 한 셀이 여러 문단·블록이미지·구분선·중첩 표를 담으면 `Cells[r][c]`를 셀 래퍼로 인코딩한다.

| 필드 | 타입 | 의미 |
|---|---|---|
| `Type` | string | `"Cell"` |
| `Blocks` | BlockDto[] | 셀의 블록 리스트(재귀 — 중첩 `Type:"Table"` 포함 가능) |
| `Background` | string? | 셀 배경색 (§2.5) |
| `VAlign` | string? | 셀 안 세로 맞춤: `"Center"`/`"Bottom"`. `Top`(기본값)은 쓰지 않는다 |

평범한 1문단 셀은 이 래퍼 없이 Paragraph형 BlockDto로 직렬화되어(셀의 배경과 `VAlign`은 그 DTO에) 구 판독기와 호환된다. 문단이 제 배경색을 가지면 한 필드가 두 배경을 뜻하게 되므로 래퍼를 쓴다.

#### `Type: "Divider"`

공통 필드만 사용한다(수평선). `MarginBottom` 기본 0(높이 자체에 간격 포함). `Indent`도 다른 블록처럼 쓰고 읽는다(이전 판은 모델에만 있고 파일에서 빠졌다 — 두 에디터 공통, AvaloniaRichEditor #115에서 맞춤).

### 2.4 인라인: `InlineDto`

`Type` 판별자: `"Run"`(기본 — 쓰지 않는다), `"Image"`, 또는 `"Table"`. 알 수 없는 `Type`은 그 `Text`를 가진 Run으로 읽고 보고한다.

#### `Type: "Run"`

| 필드 | 타입 | 의미 / 읽기 규칙 |
|---|---|---|
| `Text` | string? | 텍스트. `\n` = 하드 줄바꿈 |
| `Bold`, `Italic` | bool? | 굵게/기울임. 없으면 false |
| `FontSize` | number? | 글자 크기 **pt**(이전 px). 없거나 ≤0이면 10. 렌더 시 ×4/3로 px 변환 |
| `FontFamily` | string? | 글꼴 이름. 없으면 에디터 기본 글꼴. **주의: OS가 현지화한 이름(예: "맑은 고딕")이 저장될 수 있어 다른 OS에서 해석되지 않을 수 있음** |
| `Foreground` | string? | 글자색 (§2.5). 없으면 기본(검정) |
| `Background` | string? | 형광펜 배경색 |
| `Underline`, `Strikethrough` | bool? | 밑줄/취소선 (둘 다 가능). 없으면 false |
| `NavigateUri` | string? | 하이퍼링크 URL. 있으면 파랑+밑줄로 렌더. 에디터가 스스로 여는 것은 http/https뿐이고, 호스트가 `HyperlinkClicked` 이벤트를 구독하면 다른 스킴도 직접 처리할 수 있다 |

#### `Type: "Image"` (인라인 이미지)

블록 이미지와 동일한 `ImageRef`/`ImageBase64`/`MimeType`/`Alt` 규칙. `Width`/`Height` 없으면 16. 논리 텍스트에서 1글자를 차지한다.

#### `Type: "Table"` (인라인 표)

| 필드 | 타입 | 의미 / 읽기 규칙 |
|---|---|---|
| `Table` | BlockDto | 래핑된 표를 블록 표(`Type:"Table"`, §2.3)와 동일한 DTO로 직렬화 — 중첩 표·다중 블록 셀·스팬·열폭이 같은 재귀 규칙으로 왕복한다 |

논리 텍스트에서 1글자(U+FFFC)를 차지한다. HTML 내보내기는 `<table>`로(인라인 개념이 없어 베스트에포트), JSON/`.flow`는 위 `Table` DTO로 무손실 보존한다.

### 2.5 색상 문자열

`Windows.UI.Color.ToString()` 출력 = **`#AARRGGBB`** 16진 문자열(예: 불투명 빨강 `#FFFF0000`). 읽기는 `ColorUtil.Parse`(`Documents/ColorUtil.cs`)이므로 `#RGB`/`#RRGGBB`/`#AARRGGBB`, `rgb()/rgba()`, **CSS/X11 명명 색상**(`"red"`·`"blue"`·`"cornflowerblue"` 등 전체 셋)도 허용하지만, **쓰기는 항상 `#AARRGGBB`로 통일**한다(`ColorUtil.ToHexArgb`). 파싱 실패 시 null(기본색) 처리. 모델 색은 단색(`Windows.UI.Color`)만 — 그라데이션 등은 모델에 없다.

> **옛 파일 호환 주의:** 2026-10-01 이전의 AvaloniaRichEditor가 저장한 `.flow`/JSON은 알려진 색을 **명명 색상**(`"Blue"`)으로, 나머지를 소문자 16진으로 기록했다(Avalonia `Color.ToString()`). 그래서 판독기는 CSS/X11 전체 명명 색을 지원해야 하며(WinUIRichEditor는 지원), WinUIRichEditor가 쓴 `#AARRGGBB`는 Avalonia의 `Color.Parse`가 그대로 읽으므로 양방향 무손실이다. 실제로 그쪽이 저장한 파일을 읽어 검증했다. 그 뒤의 AvaloniaRichEditor도 `#AARRGGBB` 대문자로 쓴다.

### 2.6 예제

`DocumentSerializer.Serialize`가 실제로 쓰는 내용이다. 읽기 쉽게 줄을 나누고 들여 썼을 뿐이며, 파일은 한 줄이다(§2.1). 기본값과 같은 필드는 없다.

```json
{
  "Version": "1.0",
  "Blocks": [
    {
      "Inlines": [ { "Text": "제목", "Bold": true, "FontSize": 20 } ],
      "MarginBottom": 10,
      "HeadingLevel": 1
    },
    {
      "Type": "Image",
      "ImageRef": "A4DD28DB6E6D3FC0D43CDBEF1E8EF161B353CE67D27E81D400F796BC77045AE6",
      "Width": 640, "Height": 480
    },
    {
      "Type": "Table",
      "ColumnWidths": [100, 100],
      "Cells": [[
        { "Inlines": [ { "Text": "셀1" } ] },
        { "Inlines": [] }
      ]]
    }
  ],
  "Images": {
    "A4DD28DB6E6D3FC0D43CDBEF1E8EF161B353CE67D27E81D400F796BC77045AE6": {
      "Data": "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAAC0lEQVR42mNk\u002BM9QDwADhgGAWjR9awAAAABJRU5ErkJggg==",
      "MimeType": "image/png"
    }
  }
}
```

---

## 3. `.flow` 패키지 형식

표준 **ZIP 컨테이너**다(`System.IO.Compression`, 외부 의존성 없음). JSON 문자열 계약을 치환하지 않고 그 위에 얹힌 파일 교환 계층이다.

```
*.flow (ZIP)
├─ meta.json            ← 컨테이너 포맷 마커: {"format":"flow","version":"1.0"} (Deflate)
├─ document.json        ← §2의 JSON과 동일 스키마. 단, Images 풀 항목에 Data(base64)가 없고
│                          MimeType만 남는다 (Deflate 압축)
└─ images/<SHA256 hex>  ← 원본 인코딩 바이트. 엔트리 이름 = 풀 키 (무압축 Stored)
```

규칙:

- `document.json`의 `Images[키]`와 `images/키` 엔트리가 1:1 대응한다. base64가 빠지므로 같은 문서의 JSON 대비 약 25% 작다.
- 이미지 엔트리는 이미 압축된 형식(JPEG/PNG)이므로 **무압축(Stored)** 으로 저장한다.
- 로드 시: `images/` 엔트리의 MIME은 풀 메타에서 읽고, 메타가 없거나 평범한 `image/…` 형식이 아니면 **매직 넘버 스니핑**(png/jpeg/gif/bmp/webp)으로 결정한다.
- 로드 시 **문서가 참조하는 `images/` 엔트리만** 읽고, 엔트리 하나가 **256 MB**를 넘거나 전체 그림 합계가 **1 GB**(`MaxPictureTotalBytes`, 넘는 엔트리도 합계에 센다)를 넘으면 읽지 않으며, 같은 `images/<key>` 중복 엔트리는 첫 것만 쓴다(zip 폭탄 방지).
- **손상은 예외다**: ZIP이 아니거나 깨졌거나 `document.json`이 없으면 `InvalidDataException`, `document.json`이 유효한 JSON이 아니면 `JsonException`.
- 파일 식별: 데모는 ZIP 매직 `PK`(0x50 0x4B) 스니핑으로 `.flow`와 일반 JSON을 구분한다.
- `meta.json`은 **컨테이너 포맷** 버전 마커다(`document.json`의 문서 포맷 버전과 같은 값으로 기록). 컨테이너 레이아웃이 독립적으로 진화할 여지를 남기고, 너무 새로운 패키지를 판독기가 구분할 수 있게 한다. 현재 판독기는 로직에서 사용하지 않으며 **없어도 무방**(이전 버전 `.flow`와 하위호환).

---

## 4. 호환성 정책

**판독기(reader) 의무**
- 모르는 JSON 필드는 무시한다.
- `Version`이 없으면 레거시(`"1"`)로 간주하고 폴백(`ImageBase64`, `IsListItem`)을 적용한다. 레거시 정수(`1`·`2`)와 SemVer 문자열(`"1.0"`)을 모두 읽는다.
- `Version`의 **메이저가 더 크면 로드 경로는 거부한다**(`JsonException`). 같은 메이저의 더 새 판은 가능한 만큼 읽고, 모르는 블록·인라인 `Type`은 보고한다. 공개 `Deserialize`는 관대하다.
- 없는 필드는 필드 표의 "읽기 기본값"으로 읽는다. **이 기본값은 작성기가 생략에 쓰는 값과 같아야 한다** — 바꾸면 기존 파일의 의미가 바뀐다.

**작성기(writer) 의무**
- 항상 현재 포맷 버전(`DocumentSerializer.CurrentSchemaVersion` = `"1.0"`)을 기록한다.
- 이미지 바이트를 재인코딩하지 않는다(원본 보존). 풀 키는 반드시 바이트의 SHA-256 hex.
- 레거시 쓰기 필드(`ImageBase64`, `IsListItem`)는 **쓰지 않는다** (읽기 폴백 전용).
- 판독기의 기본값과 같은 필드는 쓰지 않는다(§2.1). 2026-10-01 이전의 작성기는 모든 필드를 들여 써서 기록했다 — 두 형태 모두 같은 스키마다(`tests/WinUIRichEditor.Tests/Fixtures/`에 같은 문서의 두 형태).

**스키마를 바꿀 때**
1. 기존 문서를 깨뜨리는 변경(필드 의미 변경·제거)이면 `CurrentSchemaVersion`을 올리고(SemVer 문자열 — 호환 깨짐은 메이저, 하위호환 추가는 마이너) 읽기 폴백을 추가한다. 필드 *추가*는 버전 증가 없이 가능하다(생략=기본값 규칙 유지).
2. 이 문서의 버전 이력 표(§2.2)와 필드 표를 갱신한다.
3. 왕복 테스트(JSON/flow 라운드트립, 2회)와 레거시 로드 테스트를 `tests/WinUIRichEditor.Tests`에 추가하고, 랜덤 문서 퍼즈(`DocumentFuzzTests`)의 시드를 넓혀 돌린다.

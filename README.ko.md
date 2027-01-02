# WinUIRichEditor

[![NuGet](https://img.shields.io/nuget/v/WinUIRichEditor.svg)](https://www.nuget.org/packages/WinUIRichEditor)
[![Downloads](https://img.shields.io/nuget/dt/WinUIRichEditor.svg)](https://www.nuget.org/packages/WinUIRichEditor)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

**[WinUI 3](https://learn.microsoft.com/windows/apps/winui/winui3/)용 문서 편집 컨트롤**입니다. 문단과 목록, 중첩하거나
글줄 안에 흐르게 할 수 있는 표, 그림, 머리글·바닥글이 있는 쪽 보기, 인쇄와 PDF 내보내기를 갖췄습니다. 문서는
HTML·RTF·JSON으로 저장하고 불러오며, Word·한글(HWP)·브라우저에서 붙여 넣을 수 있습니다.

완성된 편집기(툴바·쪽 보기·확대·상태 표시줄)로 쓰거나, 내 화면 배치 안의 편집 상자로 쓸 수 있습니다.
Win2D로 그리며 Native AOT에서도 돌아갑니다.

*Read this in other languages: [English](README.md)*

![쪽 보기로 연 RichEditorView: 툴바, 작은 그림과 한글이 섞인 서식 있는 글, 머리 행을 합치고 셀에 목록·그림·중첩 표를 넣은 표, 글줄 안의 표, 상태 표시줄](docs/screenshot.png)

> 공개 API는 [SemVer](https://semver.org)를 따르고 `PublicAPI.Shipped.txt`로 추적하므로 모르는 새 바뀌지 않습니다.
> 동작이 바뀌는 변경은 [변경 기록](CHANGELOG.md)에 ⚠로 표시합니다.

## 나에게 맞을까? (Is it for you?)

앱에서 사용자가 **문서**를 쓰거나 고쳐야 한다면 **잘 맞습니다**:

- 앱 안에서 쓰는 메모·보고서·편지 — 제목, 목록, 표, 그림이 들어가는 글
- 인쇄하거나 PDF로 저장하는 문서 — 여백·머리글·쪽 번호가 있는 종이 위의 배치
- Word·한글·웹 페이지와 주고받는 내용 — 붙여 넣기, HTML·RTF로 내보내기
- 한글과 그 밖의 한중일 글자 — 입력 중인 조합 글자를 캐럿 자리에 그대로 보여 주는 IME

다음이 필요하다면 **맞지 않습니다**:

- **WinUI의 `RichEditBox`**: 그것은 시스템의 RichEdit를 감싸 RTF를 편집합니다. 이 컨트롤은 고유한 문서 모델과
  API를 갖고 모든 것을 직접 그립니다
- **코드 편집기**: 구문 강조도 고정폭 격자도 없습니다
- **실시간 공동 편집**: 협업이나 변경 병합 계층이 없습니다
- **한 줄 입력칸이나 폼 필드**: WinUI의 `TextBox`가 더 가볍습니다

## 요구 사항 (Requirements)

| | |
|---|---|
| 대상 프레임워크 | .NET 10 (`net10.0-windows10.0.26100.0`), Windows 10 버전 1809(빌드 17763) 이상 |
| Windows App SDK | **2.2.1 이상** |
| 의존성 | [Windows App SDK](https://github.com/microsoft/WindowsAppSDK), [Win2D](https://github.com/microsoft/Win2D) 1.4.0, [HtmlAgilityPack](https://html-agility-pack.net/) — 이것뿐 |
| 앱 모델 | 패키지 없는(unpackaged) 앱 (MSIX 불필요) |
| Native AOT | 지원 (`IsAotCompatible`), [자세히](#native-aot) |

<details>
<summary><b>self-contained로 게시하는 앱은 꼭 읽으세요</b></summary>

`WindowsAppSDKSelfContained=true`인 앱은 **메타 패키지** `Microsoft.WindowsAppSDK`를 참조해야 합니다. 함께 묶일
런타임 `Microsoft.WindowsAppSDK.Runtime`은 그 패키지만 가져옵니다. 이 라이브러리가 분할 패키지
`Microsoft.WindowsAppSDK.WinUI`를 참조하는 것은 *라이브러리*에는 컴파일 표면만 필요하기 때문이며, 이 선택을 *앱*에
그대로 옮기면 묶을 런타임이 없어집니다.

</details>

## 설치 (Install)

```
dotnet add package WinUIRichEditor
```

## 빠른 시작 (Quick start)

컨트롤은 **코드 전용**입니다(XAML 템플릿 없음). 코드 비하인드에서 만들어 XAML 페이지 안에, 예컨대 `Border`에
넣습니다:

```xml
<Page x:Class="MyApp.EditorPage" ...>
    <Border x:Name="Host" />
</Page>
```

(XAML이 있는 페이지에 넣으세요. 전부 코드로 만든 페이지는 WinUI 3 탐색에서 크래시합니다.)

### 완성된 편집기

`RichEditorView`는 편집기에 서식 툴바, 쪽·확대 칸, 내보내기·가져오기·인쇄 단추, 상태 표시줄을 붙인 것입니다.
쪽 보기로 열립니다.

```csharp
using WinUIRichEditor.Controls;

var view = new RichEditorView();
Host.Child = view;

// 패키지 없는 앱에서 파일 선택기와 인쇄 대화상자에는 창 핸들이 필요
view.WindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
view.PrintRequested += async (_, _) =>
    await RichEditorPrintHelper.ShowPrintUIAsync(view.Editor, view.WindowHandle, "My document");
view.ImagePicker = PickImageBytesAsync; // 툴바의 그림 단추: 바이트를 돌려주거나 null

// .flow 패키지(JSON과 그림을 묶은 zip) 열기·저장
using (var input = File.OpenRead("report.flow"))
    await view.Editor.LoadPackageAsync(input);

using (var output = File.Create("report.flow"))
    await view.Editor.SavePackageAsync(output);

// PDF로 내보내기 — 글자를 고르고 찾을 수 있고, 쓰인 글자만 추린 글꼴을 넣음
using (var pdf = File.Create("report.pdf"))
    view.Editor.SavePdf(pdf);

view.IsReadOnly = true; // 보기 전용: 선택·복사·찾기는 되고 편집은 안 됨
```

`view.Editor`는 아래의 `RichEditor`이고 `view.Toolbar`는 툴바입니다. 뷰가 전달하지 않는 것은 이 둘로 다룹니다.
전체 호스트 예는 [`samples/WinUIRichEditor.Demo`](samples/WinUIRichEditor.Demo)에 있습니다.

### 내 화면 안의 편집 상자

`RichEditor`만 쓰면 툴바도 종이도 없이, 텍스트 상자처럼 제 폭에 맞춰 문서를 흘립니다. 서식은 단축키, 오른쪽 클릭
메뉴, 또는 내 단추에서 부르는 메서드로 넣습니다.

```csharp
using Microsoft.UI.Xaml.Media;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;

var editor = new RichEditor { MinHeight = 120 };
Host.Child = editor;

// HTML·JSON 불러오기와 다시 읽기
editor.LoadHtml("<p>Hello <b>world</b></p>");
string html = editor.ToHtml();
string json = editor.ToJson();

// 내 툴바 단추
BoldButton.Click  += (_, _) => editor.ToggleBold();
TableButton.Click += (_, _) => editor.InsertTable(3, 4);

// 변경에 반응하기
editor.TextChanged      += (_, _) => MarkDirty();
editor.SelectionChanged += (_, _) => UpdateButtons();

// 모델을 코드로 직접 고쳤다면 에디터에 알리기
editor.Document!.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "Added by code" } } });
editor.NotifyDocumentChanged();

// 겉모양
editor.DefaultForeground = new SolidColorBrush(Microsoft.UI.Colors.WhiteSmoke); // 제 색이 없는 글자(어두운 테마)
editor.FontFamilyChoices = new[] { "Segoe UI", "Arial", "맑은 고딕" };            // 툴바의 글꼴 목록
```

툴바만 필요하고 뷰의 나머지는 필요 없다면, 따로 쓰는 `RichEditorToolbar`의 `Target`을 내 `RichEditor`로 지정하면
됩니다.

## 기능 (Features)

### 쪽·인쇄·PDF

- 워드식 **쪽 보기**: `PageSize`(A4/A3/A5/B4/B5/Letter/Legal/Tabloid 또는 Continuous), `PageOrientation`,
  `PageMargin`(네 방향, mm), 줄 경계에서 쪽 나누기, 머리글·바닥글·쪽 번호
- 쪽 설정은 **문서와 함께 저장**되고 불러올 때 다시 적용됩니다
- `RichEditor`만 쓰면 어떤 문서든 제 폭에 맞춰 흘리고(`ViewMode = Continuous`) 종이 설정은 인쇄와 저장을 위해
  그대로 둡니다. `ViewMode = Page`로 쪽을 그립니다
- Windows 인쇄 대화상자로 **인쇄**(`RichEditorPrintHelper`): 프린터 해상도의 벡터 출력이라 글자가 글자로 남습니다
- 대화상자 없는 **PDF 내보내기**(`SavePdf`) — Windows의 "Microsoft Print to PDF"를 거쳐 글자를 고르고 찾을 수 있고
  글꼴은 쓰인 글자만 추려 넣습니다. 그 프린터가 없으면 래스터 PDF로 만듭니다. `RenderPrintPage`는 쪽을 비트맵으로 그립니다

### 표

- 셀 병합(colspan/rowspan), 셀 합치기·나누기, 열·행 크기 조절, Tab으로 셀 이동
- 셀은 **완전한 블록 컨테이너**: 여러 문단, 그림, 구분선, 깊이 제한 없는 **중첩 표**
- **인라인 표**(한글의 "글자처럼 취급"): 표가 그림처럼 글줄 안에 흐르면서도 그대로 편집됩니다. 블록·인라인 전환은
  오른쪽 클릭 메뉴에서
- **끌어서 크기 정해 넣기**: 격자에서 행 × 열을 고른 뒤 문서 위를 끌어 크기를 정합니다
- 셀 선택(`F5`, `Shift`+화살표, 끌기), 표(테두리를 잡고)나 그림을 끌어 옮기기(`Ctrl`을 누르면 복사)
- 엑셀 등 탭으로 나뉜 글자는 표로 붙고, 표 안에서는 그 표의 셀을 채웁니다

### 글자·문단·목록

- 굵게·기울임·밑줄·취소선, 글꼴과 크기, 글자색과 형광펜, 하이퍼링크
- 정렬, 들여쓰기, 제목, 인용, 수준마다 따로 번호를 세는 중첩 글머리표·번호 목록
- 줄 간격은 한글처럼 글자 크기에 대한 비율(기본 160%)
- 한글과 그 밖의 한중일 입력을 위한 **IME** — 조합 중인 글자를 캐럿 자리에 보여 줍니다

### 그림

- 블록 그림과 글 안에 흐르는 작은 인라인 그림 — 파일·클립보드·파일 끌어 놓기로 넣기, 모서리·변 잡고 크기 바꾸기,
  바꾸기, 저장, 대체 텍스트

### 편집

- 실행 취소/다시 실행, 찾기 막대가 있는 찾기·바꾸기(`Ctrl+F` / `Ctrl+H` / `F3`), 서식 복사
- **워드 표준 단축키**를 표 하나(`RichEditorShortcuts`)에 두고 키 처리·메뉴·툴바 툴팁이 함께 읽습니다 — 서식,
  제목, 정렬, 목록, 줄 간격, 들여쓰기, 글자 크기 등
- 개체마다(글자, 링크, 그림, 표, 셀) 캐럿 상태를 반영하는 오른쪽 클릭 메뉴

### 호스팅

- 호스트가 자기 툴바·메뉴에서 부를 명령: 서식 토글, `CopyAsync`/`CutAsync`/`PasteAsync`,
  `SelectAll`/`DeleteSelection`, 표 행·열 명령, 링크 편집, 그림 넣기
- `HyperlinkClicked`는 링크를 열기 전에 옵니다. `Handled`를 켜면 앱이 직접 엽니다. 구독자가 있으면 앱만의 스킴
  (`entry:42`)을 쓴 링크도 누를 수 있습니다. 없으면 `http`와 `https` 링크만 열립니다
- `SetRunTag`로 선택한 글자에 앱의 표식(`Run.Tag`)을 답니다. 편집, 실행 취소, 앱 안 복사에서 따라다니고, 어느 파일
  형식에도 저장되지 않습니다
- `IsReadOnly`로 보기 전용, `Allow*` 플래그로 기능(그림, 표 등) 끄기
- 저장 확인·빈 문서 화면을 위한 `IsModified`, `IsDocumentEmpty`, `TextChanged`
- `Paragraph.TabStops`와 `FlowDocument.DefaultTabStop`: 왼쪽·가운데·오른쪽·소수점 맞춤과 채움선이 있는 탭 위치. RTF나
  JSON에서 읽거나 코드로 넣으며, Word처럼 배치합니다
- `RichEditorFindBar`: 화면을 직접 짜는 앱이 원하는 자리에 놓는 찾기·바꾸기 막대(`Target`에 편집기를 넣습니다).
  `RichEditorView`에는 이미 들어 있습니다
- `ToolbarLevel`(Auto/Minimal/Normal/Maximum)로 툴바에 보일 양 정하기. 툴바와 뷰의 설정은 바인딩할 수 있는 의존성 속성
- 툴바 아이콘은 기본이 Segoe Fluent Icons(Windows 10에서는 Segoe MDL2 Assets)이고, `RichEditorIcons.Provider`로 아무것이나 바꿀 수 있습니다
- 메뉴·툴바·대화상자의 **현지화** 내장(영어·한국어·스페인어, 언어 추가 가능)

## 문서 교환 (Interchange)

| 형식 | 읽기 | 쓰기 | 참고 |
|---|---|---|---|
| JSON / `.flow` | ✓ | ✓ | 손실 없음. `.flow`는 JSON과 그림을 묶은 zip. [사양서](docs/DOCUMENT_FORMAT.md) |
| HTML | ✓ | ✓ | 인라인 표를 포함해 거의 그대로 왕복. 리치 클립보드 형식이기도 함. 빈틈: 탭 위치와 표의 행 높이는 쓰지 않음 |
| RTF | ✓ | ✓ | Word·한글용. 빈틈: 인라인 표는 블록 표로 가고, 그림 대체 텍스트는 쓰지 않으며, 인용은 그쪽에서 왼쪽 테두리로 보임(그쪽에서 다시 저장하지 않은 파일이면 인용으로 되읽음). 각주는 문서 끝의 글로 읽음 |
| PDF | | ✓ | 추린 글꼴을 쓰는 벡터 글자 |
| 일반 텍스트 | ✓ | ✓ | 클립보드 |

- **클립보드**: 에디터 안에서 복사하면 구조를 그대로 지킵니다. 밖으로는 HTML(`CF_HTML`)·RTF·일반 텍스트를
  내보내고, 붙여 넣기는 HTML·RTF·그림·탭으로 나뉜 글자를 받습니다. 워드가 VML로 붙이는 그림은 읽지 못합니다.
- **[AvaloniaRichEditor](https://github.com/centwon/AvaloniaRichEditor)**는 같은 편집기의 Avalonia판입니다. 같은
  JSON과 `.flow` 파일을 읽고 쓰므로, 한쪽에서 저장한 문서를 다른 쪽에서 엽니다.

## 접근성 (Accessibility)

에디터는 값 패턴과 텍스트 패턴(`ITextProvider`)을 갖춘 자동화 피어(`AutomationControlType.Edit`)를 노출하므로,
화면 낭독기가 문서를 글자·단어·문단 단위로 읽고 선택을 따라갈 수 있습니다. `AutomationProperties.Name`이나
`LabeledBy`로 이름을 붙여 주세요.

## Native AOT

Native AOT 게시는 처음부터 끝까지 동작하며 릴리스마다 다시 확인합니다. 라이브러리는 소스 생성 JSON을 쓰고 리플렉션
직렬화가 없으며 컨트롤은 코드 전용입니다. 데모의 self-contained AOT 게시(`PublishAot` + `SelfContained` +
`PublishSingleFile` + `PublishTrimmed`, `WindowsAppSDKSelfContained=true`)는 트리밍·AOT 경고 없이 빌드됩니다.
1.5 기준으로 약 16 MB의 네이티브 exe이며, 출력에 `coreclr.dll`·`clrjit.dll`·관리형 `WinUIRichEditor.dll`이 없습니다.

빌드되고 그려진다고 AOT가 JIT와 같게 동작한다는 증거는 아닙니다. 1.1.0은 AOT에서 캐럿이 줄바꿈된 줄을 넘지 못한 채
나갔습니다. Win2D 호출 하나가 미리 마샬링되지 못하고 조용히 대체 경로로 빠졌기 때문입니다. 그 뒤로 릴리스마다
`tools/fault-sweep.ps1`이 같은 편집을 JIT 빌드와 AOT 게시본에 돌려 결함 보고와 결과 문서를 비교합니다.

## 만든 방식 (How it's built)

에디터는 Win2D의 DirectWrite 기반 `CanvasTextLayout` 위에 C#으로 처음부터 작성했습니다.
[AvaloniaRichEditor](https://github.com/centwon/AvaloniaRichEditor)와 문서 모델과 포매터가 같고, 두
프로젝트는 수정을 서로 주고받습니다. 레이아웃, 렌더링, 히트 테스트, 선택, 쪽 나누기, IME(`CoreTextEditContext`)를
모두 이 라이브러리가 직접 구현하며, 문단마다 하나의 `CanvasTextLayout`이 그리기·캐럿·히트 테스트의 유일한 기준입니다.

## 문서 (Documentation)

| | |
|---|---|
| [문서 형식 사양서](docs/DOCUMENT_FORMAT.md) | JSON 문서 형식과 `.flow` 패키지 |
| [변경 기록](CHANGELOG.md) | 릴리스 이력과 업그레이드 안내 |

API 문서는 XML 문서로 패키지에 들어 있어 IntelliSense가 모든 공개 멤버를 보여 줍니다.

## 빌드 (Building)

```
dotnet build WinUIRichEditor.slnx
dotnet test  tests/WinUIRichEditor.Tests/WinUIRichEditor.Tests.csproj
dotnet build samples/WinUIRichEditor.Demo/WinUIRichEditor.Demo.csproj
```

데모는 패키지 없는 exe(`samples/WinUIRichEditor.Demo/bin/Debug/net10.0-windows10.0.26100.0/win-x64/`)이고, 계층마다
한 페이지씩 네 페이지가 있습니다: 컨트롤만, 읽기 전용, 컨트롤 + 툴바, 전체 뷰. 실행 중인 앱이 exe를 잠그므로 다시
빌드하기 전에 종료하세요.

| 경로 | 내용 |
|---|---|
| `src/WinUIRichEditor` | 컨트롤 라이브러리(`Controls`, 문서 모델 `Documents`, `Formatters`). NuGet 배포 대상. |
| `samples/WinUIRichEditor.Demo` | 데모 앱과 개발용 하네스. |
| `tests/WinUIRichEditor.Tests` | xUnit: 모델·포매터, 모든 형식을 왕복시키는 무작위 편집 퍼즈, 컨트롤 계층(캐럿, 명령, 클립보드, IME 상태, 쪽 나누기), 화면 밖 렌더 픽셀. |
| `tools/` | AOT 결함 스윕과 측정 스크립트. |

## 기여 (Contributing)

이슈와 풀 리퀘스트는 [github.com/centwon/WinUIRichEditor](https://github.com/centwon/WinUIRichEditor/issues)에서
환영합니다. 상호 운용 신고가 특히 도움이 됩니다. 문서가 Word·한글·브라우저에서 이상하게 보인다면, 그것이 이 프로젝트의
테스트로는 볼 수 없는 유일한 종류의 결함입니다.

## 라이선스 (License)

[MIT](LICENSE) © 2026 centwon. [Windows App SDK](https://github.com/microsoft/WindowsAppSDK),
[Win2D](https://github.com/microsoft/Win2D), [HtmlAgilityPack](https://html-agility-pack.net/)에 의존합니다.
HtmlAgilityPack은 MIT이고, 앞의 두 NuGet 패키지에는 Microsoft의 사용 조건이 적용됩니다.
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)를 참고하세요.

# WinUIRichEditor

[![NuGet](https://img.shields.io/nuget/v/WinUIRichEditor.svg)](https://www.nuget.org/packages/WinUIRichEditor)
[![Downloads](https://img.shields.io/nuget/dt/WinUIRichEditor.svg)](https://www.nuget.org/packages/WinUIRichEditor)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/centwon/WinUIRichEditor/blob/main/LICENSE)

**A document editing control for [WinUI 3](https://learn.microsoft.com/windows/apps/winui/winui3/)**: paragraphs and
lists, tables you can nest or flow inside a line of text, pictures, a paged view with headers and footers, printing
and PDF export. Documents are saved and loaded as HTML, RTF and JSON, and you can paste from Word, HWP and the
browser.

Use it as a complete editor (toolbar, page view, zoom, status bar) or as a plain editing box in your own layout.
It is drawn with Win2D and runs under Native AOT.

*Read this in other languages: [한국어](https://github.com/centwon/WinUIRichEditor/blob/main/README.ko.md)*

<!-- Plain Markdown image with an ABSOLUTE URL: this file is the package README (PackageReadmeFile), and nuget.org
     neither renders raw HTML nor resolves repo-relative paths. -->
![RichEditorView in page view: the toolbar, formatted text with a small picture and Korean, a table with a merged header, a list, a picture and a nested table in its cells, a table inside a line of text, and the status bar](https://raw.githubusercontent.com/centwon/WinUIRichEditor/main/docs/screenshot.png)

> The public API follows [SemVer](https://semver.org) and is tracked in `PublicAPI.Shipped.txt`, so it cannot change
> unnoticed. Behaviour changes are marked ⚠ in the
> [changelog](https://github.com/centwon/WinUIRichEditor/blob/main/CHANGELOG.md).

## Is it for you?

**A good fit** if your app needs people to write or edit *documents*:

- notes, memos, reports or letters written inside your app, with headings, lists, tables and pictures
- documents that are printed or saved as PDF, laid out on paper with margins, headers and page numbers
- content that is exchanged with Word, HWP or a web page (paste in, export as HTML or RTF)
- Korean and other CJK text, with IME composition shown inline as you type

**Not a fit** if you need:

- **WinUI's `RichEditBox`**: that wraps the system's RichEdit and edits RTF; this control has its own document model
  and API, and draws everything itself
- **a code editor**: there is no syntax highlighting or monospace grid
- **real-time co-editing**: there is no collaboration or change-merging layer
- **a single-line or form field**: WinUI's `TextBox` is lighter

## Requirements

| | |
|---|---|
| Target framework | .NET 10 (`net10.0-windows10.0.26100.0`), Windows 10 version 1809 (build 17763) or later |
| Windows App SDK | **2.2.1 or later** |
| Dependencies | [Windows App SDK](https://github.com/microsoft/WindowsAppSDK), [Win2D](https://github.com/microsoft/Win2D) 1.4.0 and [HtmlAgilityPack](https://html-agility-pack.net/), nothing else |
| App model | Unpackaged apps (no MSIX needed) |
| Native AOT | Supported (`IsAotCompatible`), [details](#native-aot) |

<details>
<summary><b>Apps that publish self-contained: read this</b></summary>

An app with `WindowsAppSDKSelfContained=true` must reference the **meta-package** `Microsoft.WindowsAppSDK`: only it
brings `Microsoft.WindowsAppSDK.Runtime`, the runtime that gets bundled. This library references the split
`Microsoft.WindowsAppSDK.WinUI` component because a *library* needs only the compile-time surface; copying that
choice into an *app* leaves it with no runtime to bundle.

</details>

## Install

```
dotnet add package WinUIRichEditor
```

## Quick start

The controls are **code-only** (no XAML templates). Create them in code-behind and put them into a XAML page, for
example into a `Border`:

```xml
<Page x:Class="MyApp.EditorPage" ...>
    <Border x:Name="Host" />
</Page>
```

(Host them in a page that has XAML: a page built entirely in code crashes WinUI 3 navigation.)

### A complete editor

`RichEditorView` is the editor with a formatting toolbar, page and zoom controls, Export/Import/Print buttons and a
status bar. It opens in page view.

```csharp
using WinUIRichEditor.Controls;

var view = new RichEditorView();
Host.Child = view;

// File pickers and the print dialog need the window handle in an unpackaged app
view.WindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
view.PrintRequested += async (_, _) =>
    await RichEditorPrintHelper.ShowPrintUIAsync(view.Editor, view.WindowHandle, "My document");
view.ImagePicker = PickImageBytesAsync; // the toolbar's picture button: return the bytes, or null

// Open and save the .flow package (JSON plus its pictures, zipped)
using (var input = File.OpenRead("report.flow"))
    await view.Editor.LoadPackageAsync(input);

using (var output = File.Create("report.flow"))
    await view.Editor.SavePackageAsync(output);

// Export to PDF, with selectable text and embedded font subsets
using (var pdf = File.Create("report.pdf"))
    view.Editor.SavePdf(pdf);

view.IsReadOnly = true; // a viewer: selection, copy and find, no editing
```

`view.Editor` is the `RichEditor` below, and `view.Toolbar` is the toolbar. Use them for anything the view does not
forward. [`samples/WinUIRichEditor.Demo`](https://github.com/centwon/WinUIRichEditor/tree/main/samples/WinUIRichEditor.Demo)
is a full host.

### An editing box in your own layout

`RichEditor` alone has no toolbar and no paper: it flows the document to its own width, like a text box. Formatting
is reached through keyboard shortcuts, the right-click menu, or your own buttons calling its methods.

```csharp
using Microsoft.UI.Xaml.Media;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;

var editor = new RichEditor { MinHeight = 120 };
Host.Child = editor;

// Load and read back HTML or JSON
editor.LoadHtml("<p>Hello <b>world</b></p>");
string html = editor.ToHtml();
string json = editor.ToJson();

// Your own toolbar buttons
BoldButton.Click  += (_, _) => editor.ToggleBold();
TableButton.Click += (_, _) => editor.InsertTable(3, 4);

// React to changes
editor.TextChanged      += (_, _) => MarkDirty();
editor.SelectionChanged += (_, _) => UpdateButtons();

// Changed the model yourself? Tell the editor
editor.Document!.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "Added by code" } } });
editor.NotifyDocumentChanged();

// Appearance
editor.DefaultForeground = new SolidColorBrush(Microsoft.UI.Colors.WhiteSmoke); // text with no colour of its own (dark themes)
editor.FontFamilyChoices = new[] { "Segoe UI", "Arial", "맑은 고딕" };            // the toolbar's font list
```

A standalone `RichEditorToolbar` can be pointed at your own `RichEditor` (`Target`) when you want the toolbar but
not the rest of the view.

## Features

### Pages, print and PDF

- Word-style **page view**: `PageSize` (A4/A3/A5/B4/B5/Letter/Legal/Tabloid, or Continuous), `PageOrientation`,
  `PageMargin` (four sides, in mm), page breaks at line boundaries, headers, footers and page numbers
- Page setup is **saved with the document** and applied again when it is loaded
- A bare `RichEditor` flows any document to its width (`ViewMode = Continuous`) and keeps the paper settings for
  printing and saving; `ViewMode = Page` draws the pages
- **Printing** through the Windows print dialog (`RichEditorPrintHelper`): vector output at the printer's
  resolution, so text stays text
- **PDF export** (`SavePdf`) with no dialog, through Windows' "Microsoft Print to PDF": selectable, searchable text
  and subset fonts; a raster PDF where that printer is missing. `RenderPrintPage` draws a page to a bitmap

### Tables

- Merged cells (colspan/rowspan), cell merge and split, column and row resizing, Tab to move between cells
- Cells are **full block containers**: several paragraphs, pictures, dividers and **nested tables** to any depth
- **Inline tables**, HWP's "treat as character": a table flows inside a line of text like a picture, and stays
  fully editable. Switch between block and inline from the right-click menu
- **Draw-to-size insertion**: pick rows × columns from the grid, then drag on the document to set the size
- Cell selection (`F5`, `Shift`+arrows, dragging); drag a table by its border, or a picture, to move it (`Ctrl` to copy)
- Excel and other tab-separated text pastes as a table, or fills the cells of the table you are in

### Text, paragraphs and lists

- Bold, italic, underline, strikethrough, font family and size, text and highlight colours, hyperlinks
- Alignment, indentation, headings, quotes, and nested bullet and numbered lists numbered per level
- Line spacing as a percentage of the font size, as in HWP (160% by default)
- **IME** composition for Korean and other CJK input, shown inline at the caret

### Pictures

- Block pictures and small inline pictures that flow in the text; insert from file, the clipboard or by dragging a
  file in; resize by corner or edge, replace, save, alt text

### Editing

- Undo/redo, find and replace with a find bar (`Ctrl+F` / `Ctrl+H` / `F3`), format painter
- **Word-standard keyboard shortcuts** from one table (`RichEditorShortcuts`) that the key handler, menus and
  toolbar tooltips all read: formatting, headings, alignment, lists, line spacing, indent, font size and more
- Right-click menus for each object (text, link, picture, table, cell) that reflect the caret's state

### Hosting

- Commands a host can call for its own toolbar or menu: formatting toggles, `CopyAsync`/`CutAsync`/`PasteAsync`,
  `SelectAll`/`DeleteSelection`, table row and column commands, link editing, picture insertion
- `HyperlinkClicked` comes before a link is opened; set `Handled` to open it yourself. While it has a subscriber,
  links with your own scheme (`entry:42`) can be clicked too; otherwise only `http` and `https` links open
- `SetRunTag` puts your own marker on the selected text (`Run.Tag`). It follows editing, undo and copying inside the
  app, and is not written to any file format
- `IsReadOnly` turns the editor into a viewer, and the `Allow*` flags turn off features (pictures, tables, …)
- `IsModified`, `IsDocumentEmpty` and `TextChanged` for save prompts and empty-state UI
- `Paragraph.TabStops` and `FlowDocument.DefaultTabStop`: left, center, right and decimal tab stops with leaders, read
  from RTF or JSON or set in code, and laid out as Word does
- `RichEditorFindBar`, a find and replace bar for an app that builds its own screen: put it where you like and set its
  `Target` to the editor. `RichEditorView` has one already
- `ToolbarLevel` (Auto/Minimal/Normal/Maximum) sets how much the toolbar shows; the toolbar and view settings are
  bindable dependency properties
- Toolbar icons are Segoe Fluent Icons (Segoe MDL2 Assets on Windows 10) by default; replace any of them with `RichEditorIcons.Provider`
- Built-in **localization** (English, Korean and Spanish; you can add languages) for menus, toolbar and dialogs

## Interchange

| Format | Read | Write | Notes |
|---|---|---|---|
| JSON / `.flow` | ✓ | ✓ | Lossless. `.flow` is the JSON plus its pictures in one zip. [Specification](https://github.com/centwon/WinUIRichEditor/blob/main/docs/DOCUMENT_FORMAT.md) |
| HTML | ✓ | ✓ | Round-trips nearly everything, inline tables included; also the rich clipboard format. Gaps: tab stops and table row heights are not written |
| RTF | ✓ | ✓ | For Word and HWP. Gaps: an inline table arrives there as a block table, picture alt text is not written, and a quote is a left border to them (it is read back as a quote unless they saved the file). Footnotes are read as text at the end |
| PDF | | ✓ | Vector text with subset fonts |
| Plain text | ✓ | ✓ | Clipboard |

- **Clipboard**: copy within the editor keeps the full structure; copy out carries HTML (`CF_HTML`), RTF and plain
  text; paste takes HTML, RTF, pictures and tab-separated text. Pictures that Word pastes as VML are not read.
- **[AvaloniaRichEditor](https://github.com/centwon/AvaloniaRichEditor)** is the same editor for Avalonia. It reads
  and writes the same JSON and `.flow` files, so a document saved by one opens in the other.

## Accessibility

The editor exposes an automation peer (`AutomationControlType.Edit`) with the value pattern and the text pattern
(`ITextProvider`), so screen readers can read the document by character, word and paragraph and follow the selection. Give the control a label with `AutomationProperties.Name` or `LabeledBy`.

## Native AOT

Native AOT publish works end to end and is checked again for every release. The library uses source-generated JSON,
no reflection serialization and code-only controls, and a self-contained AOT publish of the demo
(`PublishAot` + `SelfContained` + `PublishSingleFile` + `PublishTrimmed`, `WindowsAppSDKSelfContained=true`) builds
with no trim or AOT warnings: at 1.5, a native exe of about 16 MB with no `coreclr.dll`, `clrjit.dll` or managed
`WinUIRichEditor.dll` in the output.

Building and drawing is not proof that AOT behaves like JIT: 1.1.0 shipped with a caret that could not move across a
wrapped line under AOT, because a Win2D call could not be marshalled ahead of time and silently fell back. Every
release since runs `tools/fault-sweep.ps1`, which drives the same edits through a JIT build and an AOT publish and
compares the faults and the resulting documents.

## How it's built

The editor is written from scratch in C# on Win2D's DirectWrite-backed `CanvasTextLayout`. Its document model
and formatters are the same as those of [AvaloniaRichEditor](https://github.com/centwon/AvaloniaRichEditor),
and the two projects exchange fixes both ways. Layout, rendering, hit-testing, selection, pagination and IME
(`CoreTextEditContext`) are all implemented in this library, and one `CanvasTextLayout` per paragraph is the single
source for drawing, the caret and hit-testing.

## Documentation

| | |
|---|---|
| [Document format specification](https://github.com/centwon/WinUIRichEditor/blob/main/docs/DOCUMENT_FORMAT.md) | JSON document format and the `.flow` package |
| [Changelog](https://github.com/centwon/WinUIRichEditor/blob/main/CHANGELOG.md) | Release history and upgrade notes |

API documentation ships with the package as XML docs, so IntelliSense covers every public member.

## Building

```
dotnet build WinUIRichEditor.slnx
dotnet test  tests/WinUIRichEditor.Tests/WinUIRichEditor.Tests.csproj
dotnet build samples/WinUIRichEditor.Demo/WinUIRichEditor.Demo.csproj
```

The demo is an unpackaged exe (`samples/WinUIRichEditor.Demo/bin/Debug/net10.0-windows10.0.26100.0/win-x64/`) with
four pages, one per layer: the bare control, read-only, control + toolbar, and the full view. A running instance
locks the exe, so stop it before rebuilding.

| Path | Contents |
|---|---|
| `src/WinUIRichEditor` | The control library (`Controls`, document model `Documents`, `Formatters`). NuGet target. |
| `samples/WinUIRichEditor.Demo` | The demo app and development harnesses. |
| `tests/WinUIRichEditor.Tests` | xUnit suite: model and formatters, a randomized edit fuzz that round-trips every format, the control layer (caret, commands, clipboard, IME state, pagination) and off-screen render pixels. |
| `tools/` | The AOT fault sweep and measurement scripts. |

## Contributing

Issues and pull requests are welcome at
[github.com/centwon/WinUIRichEditor](https://github.com/centwon/WinUIRichEditor/issues). Interop reports are
especially useful: if a document looks wrong in Word, HWP or a browser, that is the one kind of defect this
project's own tests cannot see.

## License

[MIT](https://github.com/centwon/WinUIRichEditor/blob/main/LICENSE) © 2026 centwon. Depends on the
[Windows App SDK](https://github.com/microsoft/WindowsAppSDK), [Win2D](https://github.com/microsoft/Win2D) and
[HtmlAgilityPack](https://html-agility-pack.net/). HtmlAgilityPack is MIT; the NuGet packages of the first two come
under Microsoft's own license terms. See
[THIRD-PARTY-NOTICES.md](https://github.com/centwon/WinUIRichEditor/blob/main/THIRD-PARTY-NOTICES.md).

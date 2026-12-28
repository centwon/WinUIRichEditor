using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.UI.Xaml.Controls;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>The toolbar's boxes take the width of their longest entry, whichever language the strip speaks, and keep it
/// whatever is picked. The widths used to be fixed: "Portrait" was cut to "Portra" in English.</summary>
[Collection(UiTests.Collection)]
public class ToolbarBoxWidthTests
{
    // What a box keeps from its text: the arrow's column in WinUI's ComboBox template (38), and the toolbar's own padding (10 + 6).
    private const double Chrome = 54;

    private static readonly string[] Boxes = { "_size", "_heading", "_align", "_zoom", "_paper", "_orient" };

    private static RichEditorToolbar Bar(string language)
    {
        RichEditorLocalization.Language = language;
        var ed = new RichEditor { ViewMode = RichEditorViewMode.Page, PageSize = RichEditorPageSize.A4, Document = new FlowDocument() };
        return new RichEditorToolbar { ToolbarLevel = ToolbarLevel.Maximum, Target = ed };
    }

    private static ComboBox Box(RichEditorToolbar bar, string name) =>
        (ComboBox)typeof(RichEditorToolbar).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(bar)!;

    private static double TextWidth(ComboBox box, string text)
    {
        var block = new TextBlock { Text = text, FontSize = box.FontSize };
        block.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        Assert.True(block.DesiredSize.Width > 0, "nothing was measured");
        return block.DesiredSize.Width;
    }

    private static void WithLanguage(System.Action body) => UiThread.Run(() =>
    {
        string before = RichEditorLocalization.Language;
        try { body(); }
        finally { RichEditorLocalization.Language = before; }
    });

    [Theory]
    [InlineData("en")]
    [InlineData("ko")]
    [InlineData("es")]
    public void EveryEntryOfABox_FitsIt(string language) => WithLanguage(() =>
    {
        var bar = Bar(language);
        var cut = new List<string>();
        int seen = 0;
        foreach (string name in Boxes)
        {
            var box = Box(bar, name);
            foreach (var item in box.Items.OfType<ComboBoxItem>())
            {
                double needs = TextWidth(box, (string)item.Content) + Chrome;
                seen++;
                if (needs > box.Width) cut.Add($"{name} \"{item.Content}\" takes {needs:0.#} of {box.Width}");
            }
        }
        Assert.True(seen > 30, $"only {seen} entries were looked at");
        Assert.True(cut.Count == 0, string.Join("; ", cut));
    });

    // A host's own language is measured like the built-in ones.
    [Fact]
    public void ALongEntryOfAHostsLanguage_WidensItsBox() => WithLanguage(() =>
    {
        const string Long = "Orientation of the paper: landscape";
        RichEditorLocalization.Register("qac", new Dictionary<string, string> { ["OrientLandscape"] = Long });
        var bar = Bar("qac");
        var box = Box(bar, "_orient");
        Assert.Equal(Long, ((ComboBoxItem)box.Items[1]).Content);
        Assert.True(box.Width >= TextWidth(box, Long) + Chrome, $"{box.Width} wide");
        Assert.True(box.Width < TextWidth(box, Long) + Chrome + 8, $"{box.Width} wide: more than the entry asks for");
    });

    // Short entries do not make a box narrower than it was drawn for, so the strip keeps its look.
    [Fact]
    public void ShortEntries_LeaveTheDesignedWidth() => WithLanguage(() =>
    {
        var bar = Bar("ko");
        Assert.Equal(86, Box(bar, "_orient").Width);
        Assert.Equal(108, Box(bar, "_heading").Width);
        Assert.Equal(104, Box(bar, "_zoom").Width);
    });
}

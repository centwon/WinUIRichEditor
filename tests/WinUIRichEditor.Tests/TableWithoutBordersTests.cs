using System.Linq;
using System.Text.Json;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

// TableBlock.HasBorders: what keeps it, and how it is written. What is drawn is in ControlTableWithoutBordersTests.
public class TableWithoutBordersTests
{
    private const string AllNone = "\"Borders\":{\"Top\":{\"Style\":\"None\"},\"Bottom\":{\"Style\":\"None\"},\"Left\":{\"Style\":\"None\"},"
        + "\"Right\":{\"Style\":\"None\"},\"InsideH\":{\"Style\":\"None\"},\"InsideV\":{\"Style\":\"None\"}}";

    private static FlowDocument Doc(bool hasBorders)
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new TableBlock(2, 2) { HasBorders = hasBorders });
        return doc;
    }

    private static string Compact(string json)
    {
        using var d = JsonDocument.Parse(json);
        return JsonSerializer.Serialize(d.RootElement);
    }

    private static TableBlock Table(FlowDocument doc) => doc.Blocks.OfType<TableBlock>().Single();

    [Fact]
    public void Json_WritesTheTableFormatsBorders_AndReadsThemBack()
    {
        string json = DocumentSerializer.Serialize(Doc(false));
        Assert.Contains(AllNone, Compact(json));
        Assert.Contains("\"Version\":\"1.0\"", Compact(json));
        var back = DocumentSerializer.Deserialize(json);
        Assert.False(Table(back).HasBorders);
        Assert.Equal(json, DocumentSerializer.Serialize(back));
    }

    [Fact]
    public void Json_ATableWithItsLines_WritesNothingNew()
        => Assert.DoesNotContain("Borders", DocumentSerializer.Serialize(Doc(true)));

    [Theory]
    [InlineData("\"Borders\":{}", true)]
    [InlineData("\"Borders\":null", true)]
    [InlineData("\"Borders\":{\"Top\":{\"Style\":\"None\"}}", true)] // one side only
    [InlineData("\"Borders\":{\"Top\":null,\"Bottom\":{\"Style\":\"None\"}}", true)]
    [InlineData("\"Borders\":{\"Top\":{\"Style\":\"Double\",\"Width\":3,\"Color\":\"#FFFF0000\"}}", true)]
    [InlineData("\"Borders\":{\"Top\":{\"Width\":0},\"Bottom\":{\"Width\":0},\"Left\":{\"Width\":-1},\"Right\":{\"Width\":0},\"InsideH\":{\"Width\":0},\"InsideV\":{\"Width\":0}}", false)]
    public void Json_OnlyNoLineOnAnySide_IsATableWithoutBorders(string borders, bool expected)
    {
        string json = Compact(DocumentSerializer.Serialize(Doc(false)));
        Assert.Contains(AllNone, json);
        Assert.Equal(expected, Table(DocumentSerializer.Deserialize(json.Replace(AllNone, borders))).HasBorders);
    }

    [Fact]
    public void Json_NestedAndInlineTables_KeepIt()
    {
        var doc = Doc(true);
        var cell = Table(doc).Cells[0][0];
        cell.Blocks.Add(new TableBlock(1, 1) { HasBorders = false });
        var p = new Paragraph();
        p.Inlines.Add(new InlineTable { Table = new TableBlock(1, 1) { HasBorders = false } });
        doc.Blocks.Add(p);
        var back = DocumentSerializer.Deserialize(DocumentSerializer.Serialize(doc));
        Assert.True(Table(back).HasBorders);
        Assert.False(Table(back).Cells[0][0].Blocks.OfType<TableBlock>().Single().HasBorders);
        Assert.False(back.Blocks.OfType<Paragraph>().SelectMany(x => x.Inlines).OfType<InlineTable>().Single().Table.HasBorders);
    }

    [Fact]
    public void CopyingTheTable_OrCellsOfIt_KeepsIt()
    {
        var tb = new TableBlock(3, 3) { HasBorders = false };
        Assert.False(((TableBlock)tb.Clone()).HasBorders);
        Assert.False(tb.Extract(0, 0, 1, 1).HasBorders);
        Assert.True(((TableBlock)new TableBlock(2, 2).Clone()).HasBorders);
    }

    [Fact]
    public void Html_And_Rtf_AreWrittenWithoutLines()
    {
        Assert.Contains("border=\"1\"", HtmlDocumentFormatter.ToHtml(Doc(true)));
        string html = HtmlDocumentFormatter.ToHtml(Doc(false));
        Assert.Contains("border=\"0\"", html);
        Assert.DoesNotContain("border=\"1\"", html);
        Assert.Contains(@"\clbrdr", RtfDocumentFormatter.Write(Doc(true)));
        string rtf = RtfDocumentFormatter.Write(Doc(false));
        Assert.DoesNotContain(@"\clbrdr", rtf);
        Assert.Contains(@"\cellx", rtf);
    }
}

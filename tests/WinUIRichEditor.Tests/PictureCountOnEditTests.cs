using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>The picture limit was checked after every edit by walking the whole document, a typed letter included. Now only
/// an edit that can change the number of pictures is followed by a check, and the warning comes when it always did.</summary>
[Collection(UiTests.Collection)]
public class PictureCountOnEditTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static object? Call(object o, string name, params object?[] args)
    {
        try { return o.GetType().GetMethods(NP).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(o, args); }
        catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }
    private static void Set(object o, string f, object? v) => o.GetType().GetField(f, NP)!.SetValue(o, v);
    private static void Caret(RichEditor ed, Paragraph p, int from, int to)
    {
        Set(ed, "_selStart", new TextPointer(p, from));
        foreach (var f in new[] { "_caret", "_selEnd" }) Set(ed, f, new TextPointer(p, to));
    }
    private static Paragraph P(string text) => new() { Inlines = { new Run { Text = text } } };
    private static InlineImage Picture() { var i = new InlineImage { Width = 8, Height = 8 }; i.SetImageData(Png, "image/png"); return i; }
    private static FlowDocument Doc(params Block[] blocks) { var d = new FlowDocument(); d.Blocks.AddRange(blocks); return d; }

    private static (RichEditor Editor, Func<int> Warned) Editor(int limit, FlowDocument doc)
    {
        var ed = new RichEditor { MaxRecommendedImages = limit, Document = doc };
        int warned = 0;
        ed.RecommendedImageLimitExceeded += (_, _) => warned++;
        return (ed, () => warned);
    }

    [Fact]
    public void Letters_DoNotCountThePictures() => UiThread.Run(() =>
    {
        var (ed, _) = Editor(5, Doc(P("abcdefgh")));
        ed.HandleCharacter('x');
        int checks = ed.ImageLimitChecks;
        Assert.True(checks > 0); // Control: the first edit in a document counts

        foreach (char c in "hello www.example.com ") ed.HandleCharacter(c);
        ed.InsertText("more text");
        Call(ed, "Backspace");
        Call(ed, "MoveCaretLeft", false);
        Call(ed, "DeleteForward");
        ed.BeginComposition();
        ed.ComposeText(2, 2, "하", 3);
        ed.ComposeText(2, 3, "한", 3);
        ed.EndComposition();
        Assert.Equal(checks, ed.ImageLimitChecks);

        ed.InsertInlineImage(Png, "image/png"); // Control: a picture is counted
        Assert.Equal(checks + 1, ed.ImageLimitChecks);
        ed.HandleCharacter('x');
        Assert.Equal(checks + 1, ed.ImageLimitChecks);
    });

    // A document opened with more than the limit is reported by the first edit in it, whatever that is.
    [Fact]
    public void AFullDocumentOpened_IsReportedByTheFirstLetterTyped() => UiThread.Run(() =>
    {
        var (ed, warned) = Editor(2, Doc(P("a")));
        ed.HandleCharacter('x');
        ed.Document = Doc(P("b"), new ImageBlock(), P(""), new ImageBlock(), P(""), new ImageBlock(), P(""));
        Assert.Equal(0, warned());
        ed.HandleCharacter('x');
        Assert.Equal(1, warned());
    });

    [Fact]
    public void ALoweredLimit_IsReportedByTheNextLetterTyped() => UiThread.Run(() =>
    {
        var (ed, warned) = Editor(5, Doc(P("b"), new ImageBlock(), P(""), new ImageBlock(), P("")));
        ed.HandleCharacter('x');
        ed.MaxRecommendedImages = 1;
        Assert.Equal(0, warned());
        ed.HandleCharacter('x');
        Assert.Equal(1, warned());
    });

    // An edit that is not followed by a check of its own (undo is one) leaves it to the next, a letter as well.
    [Fact]
    public void AnUndoThatBringsPicturesBack_IsReportedByTheNextLetterTyped() => UiThread.Run(() =>
    {
        var (ed, warned) = Editor(1, Doc(P("a")));
        ed.InsertInlineImage(Png, "image/png");
        ed.InsertInlineImage(Png, "image/png");
        Assert.Equal(1, warned());
        ed.SelectAll();
        Call(ed, "DeleteForward");
        ed.HandleCharacter('x');
        ed.Undo(); ed.Undo();
        Assert.Equal(2, ed.GetImageCount()); // Control: they are back
        Assert.Equal(1, warned());
        ed.HandleCharacter('y');
        Assert.Equal(2, warned());
    });

    // The host says it changed the document in place (NotifyDocumentChanged).
    [Fact]
    public void PicturesTheHostPutIn_AreReportedByTheNextLetterTyped() => UiThread.Run(() =>
    {
        var (ed, warned) = Editor(1, Doc(P("a")));
        ed.HandleCharacter('x');
        ((Paragraph)ed.Document!.Blocks[0]).Inlines.AddRange(new Inline[] { Picture(), Picture() });
        ed.NotifyDocumentChanged();
        ed.HandleCharacter('y');
        Assert.Equal(1, warned());
    });

    // Several files in one drop share an undo step: the later ones take no checkpoint, and count.
    [Fact]
    public void TheLastOfSeveralDroppedPictures_IsCounted() => UiThread.Run(() =>
    {
        var (ed, warned) = Editor(2, Doc(P("a")));
        ed.HandleCharacter('x');
        ed.InsertDroppedPictures(new[] { Png, Png, Png });
        Assert.Equal(1, warned());
    });

    // Keys that take letters out take pictures out too, and the count is down by the time the next one goes in.
    [Theory]
    [InlineData("backspace")]
    [InlineData("delete")]
    [InlineData("typed over")]
    [InlineData("composed over")]
    [InlineData("composed over, no selection")]
    [InlineData("composed over two paragraphs")]
    public void APictureTakenOut_ArmsTheWarningAgain(string how) => UiThread.Run(() =>
    {
        var (ed, warned) = Editor(1, Doc(P("ab"), P("cd")));
        ed.InsertInlineImage(Png, "image/png");
        ed.InsertInlineImage(Png, "image/png");
        Assert.Equal(1, warned());
        ed.HandleCharacter('x');
        var p = (Paragraph)ed.Document!.Blocks[0];
        int at = 0;
        foreach (var inl in p.Inlines) { if (inl is InlineImage) break; at += ((Run)inl).Text!.Length; }
        switch (how)
        {
            case "backspace": Caret(ed, p, at + 1, at + 1); Call(ed, "Backspace"); break;
            case "delete": Caret(ed, p, at, at); Call(ed, "DeleteForward"); break;
            case "typed over": Caret(ed, p, at, at + 1); ed.HandleCharacter('y'); break;
            case "composed over": Caret(ed, p, at, at + 1); ed.ComposeText(at, at + 1, "한", at + 1); break;
            case "composed over, no selection": Caret(ed, p, at, at); ed.ComposeText(at, at + 1, "한", at + 1); break;
            default: // the input service knows of one paragraph, and the selection goes first
                var next = (Paragraph)ed.Document.Blocks[1];
                Caret(ed, next, 0, 1);
                Set(ed, "_selStart", new TextPointer(p, at + 1));
                ed.ComposeText(1, 1, "한", 2);
                break;
        }
        Assert.Equal(1, ed.GetImageCount()); // Control: back at the limit
        ed.InsertInlineImage(Png, "image/png");
        Assert.Equal(2, warned());
    });

    // Against an editor that counts after every edit, as it did: the same commands, the warning at the same ones.
    [Fact]
    public void TheWarning_ComesAtTheSameEdits()
    {
        var apply = typeof(ControlCommandFuzzTests).GetMethod("ApplyRandomCommand", BindingFlags.NonPublic | BindingFlags.Static)!;
        var seedDoc = typeof(ControlCommandFuzzTests).GetMethod("SeedDocument", BindingFlags.NonPublic | BindingFlags.Static)!;
        RichEditor[] eds = UiThread.Run(() => new[] { new RichEditor(), new RichEditor() });
        int reported = 0, spared = 0;
        int seeds = int.TryParse(Environment.GetEnvironmentVariable("RICHEDITOR_PICTURE_SEEDS"), out int s) && s > 0 ? s : 60;
        for (int seed = 0; seed < seeds; seed++)
            UiThread.Run(() =>
            {
                var said = new List<string>[] { [], [] };
                for (int which = 0; which < 2; which++)
                {
                    var ed = eds[which];
                    var rng = new Random(seed);
                    var steps = new List<string>();
                    var at = new List<int>(); // the steps the warning came in
                    EventHandler warn = (_, _) => at.Add(steps.Count);
                    ed.RecommendedImageLimitExceeded += warn;
                    ed.LaunchOverride = _ => Task.CompletedTask;
                    ed.MaxRecommendedImages = rng.Next(1, 4);
                    ed.Document = (FlowDocument)seedDoc.Invoke(null, [rng])!;
                    int checks = ed.ImageLimitChecks;
                    while (steps.Count < 80)
                    {
                        if (which == 1) Set(ed, "_picturesCounted", false);
                        steps.Add(Step(ed, rng, () => (string)apply.Invoke(null, [ed, rng])!, () => (FlowDocument)seedDoc.Invoke(null, [rng])!));
                    }
                    ed.RecommendedImageLimitExceeded -= warn;
                    said[which] = at.Select(i => $"{i} {steps[i]}").ToList();
                    spared += (which == 0 ? -1 : 1) * (ed.ImageLimitChecks - checks);
                }
                Assert.Equal(said[1], said[0]);
                reported += said[1].Count;
            });
        Assert.True(reported > seeds / 2, $"{reported}"); // Control: there were warnings to compare
        Assert.True(spared > seeds, $"{spared}");         // Control: and the two do differ in how often they count
    }

    private static string Step(RichEditor ed, Random rng, Func<string> command, Func<FlowDocument> open)
    {
        switch (rng.Next(16))
        {
            case 0: case 1: case 2: ed.HandleCharacter("ab 가"[rng.Next(4)]); return "key";
            case 3: Compose(ed, rng); return "compose";
            case 4: ed.InsertInlineImage(Png, "image/png"); return "picture";
            case 5: ed.InsertDroppedPictures(new[] { Png, Png }); return "drop";
            case 6: ed.MaxRecommendedImages = Math.Max(0, ed.GetImageCount() + rng.Next(-1, 2)); return "limit"; // about to be passed, or just
            case 7: return TakeAPictureOut(ed, rng);
            case 8: if (rng.Next(2) == 0) ed.Undo(); else ed.Redo(); return "undo or redo";
            case 9 when rng.Next(4) == 0: ed.Document = open(); return "open";
            default: return command();
        }
    }

    // With the keys that take out a letter, or by writing over it.
    private static string TakeAPictureOut(RichEditor ed, Random rng)
    {
        var all = ed.Document!.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.Select((inl, i) => (p, inl, i))).Where(x => x.inl is InlineImage).ToList();
        if (all.Count == 0) return "no picture";
        var (p, _, i) = all[rng.Next(all.Count)];
        int at = p.Inlines.Take(i).Sum(inl => inl is Run r ? r.Text!.Length : 1);
        switch (rng.Next(5))
        {
            case 0: Caret(ed, p, at + 1, at + 1); Call(ed, "Backspace"); break;
            case 1: Caret(ed, p, at, at); Call(ed, "DeleteForward"); break;
            case 2: Caret(ed, p, at, at + 1); ed.HandleCharacter('y'); break;
            case 3: Caret(ed, p, at, at); ed.ComposeText(at, at + 1, "한", at + 1); break;
            default: // with the paragraph after it, which the input service does not know of
                int b = ed.Document.Blocks.IndexOf(p) + 1;
                if (b >= ed.Document.Blocks.Count || ed.Document.Blocks[b] is not Paragraph next) return "no paragraph after the picture";
                Caret(ed, next, 0, 0);
                Set(ed, "_selStart", new TextPointer(p, at));
                ed.ComposeText(0, 0, "한", 1);
                break;
        }
        return "picture out";
    }

    private static void Compose(RichEditor ed, Random rng)
    {
        if (ed.Document == null) return;
        int len = (int)Call(ed, "GetParagraphLength", ((TextPointer)typeof(RichEditor).GetField("_caret", NP)!.GetValue(ed)!).Paragraph)!;
        int from = rng.Next(len + 1), to = Math.Min(len, from + rng.Next(3));
        ed.ComposeText(from, to, "한", from + 1);
    }
}

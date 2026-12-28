using System;
using WinUIRichEditor;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>RichEditorLocalization.Language is process-wide, and setting it raises LanguageChanged, which every
/// loaded toolbar answers by REBUILDING itself on the UI thread. These tests used to live in a parallel class
/// (ModelHelperTests), so while they ran, a control test elsewhere could build a menu in one language and look
/// its labels up in another, or have its toolbar replaced mid-test. They also left the process in English
/// whatever it started in. Measured 2026-09-19: not reproduced in 20 runs of the two classes together (the
/// window is milliseconds), so this is not proven to be the intermittent ControlContextMenuTests failure — it
/// is the one piece of global state a parallel test class wrote while the control tests read it.
/// <para>Now serialized with the control tests, and the language is restored, not set to "en".</para></summary>
[Collection(UiTests.Collection)]
public class LocalizationTests
{
    private static void WithLanguage(Action body)
    {
        string before = RichEditorLocalization.Language;
        try { body(); }
        finally { RichEditorLocalization.Language = before; }
    }

    [Fact]
    public void Localization_FallsBackToEnglishThenKey() => WithLanguage(() =>
    {
        RichEditorLocalization.Language = "en";
        Assert.Equal("Copy", RichEditorLocalization.GetString("Copy"));

        RichEditorLocalization.Language = "ko";
        Assert.Equal("복사", RichEditorLocalization.GetString("Copy"));

        // Unknown key returns the key itself.
        Assert.Equal("__nope__", RichEditorLocalization.GetString("__nope__"));

        // Unknown language falls back to English.
        RichEditorLocalization.Language = "zz";
        Assert.Equal("Copy", RichEditorLocalization.GetString("Copy"));
    });

    [Fact]
    public void Localization_RegisterAddsLanguage() => WithLanguage(() =>
    {
        RichEditorLocalization.Register("ja", new System.Collections.Generic.Dictionary<string, string> { ["Copy"] = "コピー" });
        RichEditorLocalization.Language = "ja";
        Assert.Equal("コピー", RichEditorLocalization.GetString("Copy"));
        // Missing key still falls back to English.
        Assert.Equal("Paste", RichEditorLocalization.GetString("Paste"));
    });

    private static void In(string language, Action check) => WithLanguage(() =>
    {
        RichEditorLocalization.Language = "en";
        RichEditorLocalization.Language = language;
        Assert.Equal(language, RichEditorLocalization.Language); // what was set, not what it was found under
        check();
    });

    // "ko-KR", the name of a culture, was looked for as it stands, not found, and everything was in English.
    [Theory]
    [InlineData("ko-KR", "복사")]
    [InlineData("ko_KR", "복사")]
    [InlineData("KO-kr", "복사")]
    [InlineData("es-419", "Copiar")]
    [InlineData("en-US", "Copy")]
    [InlineData("fr-FR", "Copy")] // no French either
    [InlineData("kok-IN", "Copy")] // Konkani is not Korean
    [InlineData("-", "Copy")]
    public void ARegion_UsesItsLanguage(string language, string copy)
        => In(language, () => Assert.Equal(copy, RichEditorLocalization.GetString("Copy")));

    // The name as registered comes first; what it does not have comes from its language, then from English.
    [Fact]
    public void ANameRegisteredWithItsRegion_Wins()
    {
        RichEditorLocalization.Register("qaa", new System.Collections.Generic.Dictionary<string, string> { ["Copy"] = "qaa copy", ["Paste"] = "qaa paste" });
        RichEditorLocalization.Register("qaa-Hant-TW", new System.Collections.Generic.Dictionary<string, string> { ["Copy"] = "TW copy" });
        In("qaa-Hant-TW", () =>
        {
            Assert.Equal("TW copy", RichEditorLocalization.GetString("Copy"));
            Assert.Equal("qaa paste", RichEditorLocalization.GetString("Paste"));
            Assert.Equal("Cut", RichEditorLocalization.GetString("Cut"));
        });
        In("qaa-Hant-HK", () => Assert.Equal("qaa copy", RichEditorLocalization.GetString("Copy")));
        In("qaa", () => Assert.Equal("qaa copy", RichEditorLocalization.GetString("Copy")));
    }

    // Strings registered for the language while a region of it is shown reach what is on screen.
    [Fact]
    public void RegisteringTheLanguage_IsAnnouncedToItsRegion() => In("qab-ZY", () =>
    {
        int raised = 0;
        void Handler(object? s, EventArgs e) => raised++;
        RichEditorLocalization.LanguageChanged += Handler;
        try
        {
            RichEditorLocalization.Register("qab", new System.Collections.Generic.Dictionary<string, string> { ["Copy"] = "qab copy" });
            Assert.Equal(1, raised);
            RichEditorLocalization.Register("qab-ZZ", new System.Collections.Generic.Dictionary<string, string> { ["Copy"] = "other" });
            RichEditorLocalization.Register("qa", new System.Collections.Generic.Dictionary<string, string> { ["Copy"] = "other" });
            Assert.Equal(1, raised);
        }
        finally { RichEditorLocalization.LanguageChanged -= Handler; }
        Assert.Equal("qab copy", RichEditorLocalization.GetString("Copy"));
    });

    // The guard for the move: nothing outside the control-test collection may write the language again.
    [Fact]
    public void OnlySerializedTestClasses_SetTheLanguage()
    {
        var offenders = new System.Collections.Generic.List<string>();
        foreach (var t in typeof(LocalizationTests).Assembly.GetTypes())
        {
            if (t.GetCustomAttributes(typeof(CollectionAttribute), false).Length > 0) continue;
            string? path = SourceOf(t);
            if (path != null && System.IO.File.ReadAllText(path).Contains("RichEditorLocalization.Language =", StringComparison.Ordinal))
                offenders.Add(t.Name);
        }
        Assert.True(offenders.Count == 0, "parallel test classes that set the language: " + string.Join(", ", offenders));
    }

    // Test sources sit next to the project; a type's file is named after it by this project's convention.
    private static string? SourceOf(Type t)
    {
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 6 && dir != null; i++, dir = System.IO.Path.GetDirectoryName(dir))
        {
            var candidate = System.IO.Path.Combine(dir, t.Name + ".cs");
            if (System.IO.File.Exists(candidate)) return candidate;
        }
        return null;
    }

    // A built-in table missing a key silently shows English in that menu item; extra keys are typos.
    [Theory]
    [InlineData("ko")]
    [InlineData("es")]
    public void BuiltInLanguage_HasSameKeysAsEnglish(string language)
    {
        var en = RichEditorLocalization.Tables["en"].Keys;
        var other = RichEditorLocalization.Tables[language].Keys;
        Assert.Empty(System.Linq.Enumerable.Except(en, other));
        Assert.Empty(System.Linq.Enumerable.Except(other, en));
    }

    // Spanish is built in, as upstream (AvaloniaRichEditor 1.x) has it.
    [Fact]
    public void Spanish_IsBuiltIn() => WithLanguage(() =>
    {
        RichEditorLocalization.Language = "es";
        Assert.Equal("Copiar", RichEditorLocalization.GetString("Copy"));
        Assert.Equal("Ajustar al ancho", RichEditorLocalization.GetString("FitWidth"));
    });
}

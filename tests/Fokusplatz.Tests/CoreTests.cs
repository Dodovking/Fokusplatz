using Fokusplatz.Core;

namespace Fokusplatz.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fokus-test-" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
}

public class LayoutTests
{
    [Theory]
    [InlineData(LayoutTemplate.Nebeneinander, 2)]
    [InlineData(LayoutTemplate.HauptUndSeite, 4)]
    [InlineData(LayoutTemplate.DreiSpalten, 5)]
    [InlineData(LayoutTemplate.Raster, 5)]
    [InlineData(LayoutTemplate.Raster, 4)]
    public void TemplatesCoverScreenWithoutOverlap(LayoutTemplate t, int n)
    {
        var rects = Layouts.Compute(t, n);
        Assert.Equal(n, rects.Count);
        double area = rects.Sum(r => r.W * r.H);
        Assert.Equal(1.0, area, 6);
        var area1 = new PixelRect(0, 0, 1000, 1000);
        var px = rects.Select(r => r.ToPixels(area1)).ToList();
        for (int i = 0; i < px.Count; i++)
            for (int j = i + 1; j < px.Count; j++)
                Assert.True(px[i].IntersectionArea(px[j]) <= 1000, $"{i} und {j} überlappen");
    }

    [Fact]
    public void MainAndSideGivesMainTwoThirds()
    {
        var r = Layouts.Compute(LayoutTemplate.HauptUndSeite, 3);
        Assert.Equal(2.0 / 3, r[0].W, 6);
        Assert.Equal(0.5, r[1].H, 6);
        Assert.Equal(0.5, r[2].Y, 6);
    }

    [Fact]
    public void RelRectRoundTrip()
    {
        var area = new PixelRect(1920, 0, 2560, 1400);
        var px = new PixelRect(1920 + 640, 350, 1280, 700);
        var rel = RelRect.FromPixels(px, area);
        Assert.Equal(0.25, rel.X, 6);
        Assert.Equal(0.5, rel.W, 6);
        Assert.Equal(px, rel.ToPixels(area));
    }

    [Fact]
    public void ClampKeepsWindowOnScreen()
    {
        var r = new RelRect(0.9, -0.2, 0.5, 2).Clamp();
        Assert.Equal(0.5, r.X, 6);
        Assert.Equal(0, r.Y);
        Assert.Equal(1, r.H);
    }

    [Fact]
    public void ApplyUsesArrangedItemsOnly()
    {
        var ws = new Workspace
        {
            Items =
            [
                new() { Kind = ItemKind.Programm, Target = "a.exe", Layout = new WindowLayout() },
                new() { Kind = ItemKind.Programm, Target = "b.exe" },
                new() { Kind = ItemKind.Programm, Target = "c.exe", Layout = new WindowLayout() },
            ],
        };
        Layouts.Apply(ws, LayoutTemplate.Nebeneinander, null);
        Assert.Equal(0.0, ws.Items[0].Layout!.Rect.X);
        Assert.Null(ws.Items[1].Layout);
        Assert.Equal(0.5, ws.Items[2].Layout!.Rect.X);
    }

    [Fact]
    public void MissingMonitorFallsBackToPrimary()
    {
        var screens = new List<ScreenInfo>
        {
            new(@"\\.\DISPLAY1", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), true),
            new(@"\\.\DISPLAY2", new(1920, 0, 1920, 1080), new(1920, 0, 1920, 1080), false),
        };
        Assert.Equal(@"\\.\DISPLAY2", Screens.Pick(screens, @"\\.\DISPLAY2", out var fb).DeviceName);
        Assert.False(fb);
        Assert.Equal(@"\\.\DISPLAY1", Screens.Pick(screens, @"\\.\DISPLAY3", out fb).DeviceName);
        Assert.True(fb);
        Assert.Equal(@"\\.\DISPLAY2", Screens.ForRect(screens, new(1800, 100, 800, 600)).DeviceName);
    }
}

public class MatchingTests
{
    private static WindowInfo W(long h, string title, string proc, string cls = "X") => new(h, title, cls, proc, null, 1);

    [Fact]
    public void FileMatchesByHandlerAndFileName()
    {
        var item = new WorkspaceItem { Kind = ItemKind.Datei, Target = @"C:\Docs\Briefing.docx" };
        var rule = WindowMatcher.Build(item, @"C:\Office\WINWORD.EXE");
        Assert.True(rule.Matches(W(1, "Briefing.docx - Word", "winword")));
        Assert.False(rule.Matches(W(2, "Anderes.docx - Word", "winword")));
        Assert.False(rule.Matches(W(3, "Briefing.docx - Editor", "notepad")));
    }

    [Fact]
    public void FileOpenedAsTabInExistingWindowIsFound()
    {
        var item = new WorkspaceItem { Kind = ItemKind.Datei, Target = @"C:\Docs\notizen.txt" };
        var rule = WindowMatcher.Build(item, @"C:\Windows\notepad.exe");
        var before = new HashSet<long> { 1, 2 };
        var titles = new Dictionary<long, string> { [1] = "alt.txt - Editor", [2] = "notizen.txt - Editor" };
        var now = new[] { W(1, "notizen.txt - Editor", "notepad"), W(2, "notizen.txt - Editor", "notepad") };
        Assert.Null(WindowMatcher.FindNew(rule, now, before, new HashSet<long>(), false));
        Assert.Equal(1, WindowMatcher.FindNew(rule, now, before, new HashSet<long>(), false, titles)!.Handle);
    }

    [Fact]
    public void ReuseClaimsEachWindowOnce()
    {
        var item = new WorkspaceItem { Kind = ItemKind.Programm, Target = @"C:\VS Code\Code.exe" };
        var rule = WindowMatcher.Build(item, item.Target);
        var windows = new[] { W(1, "a - Visual Studio Code", "code"), W(2, "b - Visual Studio Code", "code") };
        var claimed = new HashSet<long>();
        var first = WindowMatcher.FindExisting(rule, windows, claimed)!;
        claimed.Add(first.Handle);
        Assert.Equal(2, WindowMatcher.FindExisting(rule, windows, claimed)!.Handle);
    }

    [Fact]
    public void WebsiteWithoutTitleIsNeverReused()
    {
        var item = new WorkspaceItem { Kind = ItemKind.Webseite, Urls = ["trello.com"] };
        var rule = WindowMatcher.Build(item, @"C:\chrome.exe");
        Assert.Null(WindowMatcher.FindExisting(rule, [W(1, "Google - Chrome", "chrome")], new HashSet<long>()));
        var found = WindowMatcher.FindNew(rule, [W(1, "Google - Chrome", "chrome"), W(5, "Trello - Chrome", "chrome")], new HashSet<long> { 1 }, new HashSet<long>(), false);
        Assert.Equal(5, found!.Handle);
    }

    [Fact]
    public void FolderMatchesExplorerWindow()
    {
        var item = new WorkspaceItem { Kind = ItemKind.Ordner, Target = @"C:\Projekte\Website\" };
        var rule = WindowMatcher.Build(item, null);
        Assert.True(rule.Matches(W(1, "Website", "explorer", "CabinetWClass")));
        Assert.False(rule.Matches(W(1, "Website", "explorer", "Shell_TrayWnd")));
    }

    [Fact]
    public void StoreAppUsesNameFallback()
    {
        var item = new WorkspaceItem { Kind = ItemKind.Programm, Name = "Rechner", Target = @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" };
        var rule = WindowMatcher.Build(item, null);
        var windows = new[] { W(9, "Rechner", "applicationframehost") };
        Assert.Null(WindowMatcher.FindNew(rule, windows, new HashSet<long>(), new HashSet<long>(), false));
        Assert.Equal(9, WindowMatcher.FindNew(rule, windows, new HashSet<long>(), new HashSet<long>(), true)!.Handle);
    }

    [Fact]
    public void FileFallbackTakesAnyNewHandlerWindow()
    {
        var item = new WorkspaceItem { Kind = ItemKind.Datei, Target = @"C:\x\Skript.pdf" };
        var rule = WindowMatcher.Build(item, @"C:\Acrobat.exe");
        var windows = new[] { W(4, "Adobe Acrobat Reader", "acrobat") };
        Assert.Null(WindowMatcher.FindNew(rule, windows, new HashSet<long>(), new HashSet<long>(), false));
        Assert.Equal(4, WindowMatcher.FindNew(rule, windows, new HashSet<long>(), new HashSet<long>(), true)!.Handle);
    }

    [Theory]
    [InlineData("Briefing.docx - Word", "Briefing.docx")]
    [InlineData("website-redesign - Visual Studio Code", "website-redesign")]
    [InlineData("Rechner", "Rechner")]
    public void TitleHint(string title, string hint) => Assert.Equal(hint, WindowMatcher.TitleHint(title));
}

public class StoreTests
{
    private static Workspace Sample(string name = "Kundenprojekt") => new()
    {
        Name = name,
        Description = "Alles für „Website Relaunch“",
        Hotkey = "Strg+Alt+1",
        Items =
        [
            new() { Kind = ItemKind.Webseite, Urls = ["trello.com", "https://github.com"], Layout = new WindowLayout { Rect = new RelRect(0, 0, 0.5, 1), Monitor = @"\\.\DISPLAY1" } },
            new() { Kind = ItemKind.Datei, Target = @"C:\Docs\Briefing.docx", AskBeforeStart = true },
        ],
    };

    [Fact]
    public void SaveAndLoadRoundTrip()
    {
        using var t = new TempDir();
        var s = new Store(t.Path);
        s.Add(Sample());
        s.Data.Settings.UserName = "Alex";
        s.Save();
        var s2 = new Store(t.Path);
        s2.Load();
        var ws = Assert.Single(s2.Data.Workspaces);
        Assert.Equal("Kundenprojekt", ws.Name);
        Assert.Equal(new RelRect(0, 0, 0.5, 1), ws.Items[0].Layout!.Rect);
        Assert.Equal(ItemKind.Datei, ws.Items[1].Kind);
        Assert.True(ws.Items[1].AskBeforeStart);
        Assert.Equal("Alex", s2.Data.Settings.UserName);
        Assert.Contains("\"Webseite\"", File.ReadAllText(s.DataFile));
    }

    [Fact]
    public void CorruptFileFallsBackToBackup()
    {
        using var t = new TempDir();
        var s = new Store(t.Path);
        s.Add(Sample());
        s.Add(Sample("Lernen"));
        File.WriteAllText(s.DataFile, "{ kaputt");
        var s2 = new Store(t.Path);
        s2.Load();
        Assert.Single(s2.Data.Workspaces);
        Assert.NotNull(s2.LoadWarning);
    }

    [Fact]
    public void DuplicateGetsNewIdsAndName()
    {
        using var t = new TempDir();
        var s = new Store(t.Path);
        var a = s.Add(Sample());
        var b = s.Duplicate(a);
        Assert.Equal("Kundenprojekt (Kopie)", b.Name);
        Assert.NotEqual(a.Id, b.Id);
        Assert.NotEqual(a.Items[0].Id, b.Items[0].Id);
        Assert.Null(b.Hotkey);
        Assert.Equal(1, s.Data.Workspaces.IndexOf(b));
        b.Items[0].Urls.Add("x.de");
        Assert.Equal(2, a.Items[0].Urls.Count);
    }

    [Fact]
    public void ExportImportAddsOrReplaces()
    {
        using var t = new TempDir();
        var s = new Store(t.Path);
        var a = s.Add(Sample());
        var json = Store.Export([a]);
        var parsed = Store.ParseImport(json);
        s.Import(parsed, replace: false);
        Assert.Equal(["Kundenprojekt", "Kundenprojekt (2)"], s.Data.Workspaces.Select(w => w.Name));
        parsed[0].Description = "neu";
        s.Import(parsed, replace: true);
        Assert.Equal(2, s.Data.Workspaces.Count);
        Assert.Equal("neu", s.Data.Workspaces[0].Description);
        Assert.Equal(a.Id, s.Data.Workspaces[0].Id);
    }

    [Fact]
    public void ImportRejectsGarbage()
    {
        Assert.Throws<InvalidDataException>(() => Store.ParseImport("nicht json"));
        Assert.Throws<InvalidDataException>(() => Store.ParseImport("{\"foo\":1}"));
    }

    [Fact]
    public void DeleteAllRemovesFiles()
    {
        using var t = new TempDir();
        var s = new Store(t.Path);
        s.Add(Sample());
        s.Save();
        var log = new ActivityLog(t.Path);
        log.Add(new RunRecord { WorkspaceName = "x" });
        log.Save();
        s.DeleteAll();
        Assert.Empty(Directory.GetFiles(t.Path));
        Assert.Empty(s.Data.Workspaces);
    }

    [Fact]
    public void ActivityLogKeepsNewestFirstAndLimited()
    {
        using var t = new TempDir();
        var log = new ActivityLog(t.Path);
        for (int i = 0; i < ActivityLog.Keep + 5; i++) log.Add(new RunRecord { WorkspaceName = "W" + i });
        log.Save();
        var l2 = new ActivityLog(t.Path);
        l2.Load();
        Assert.Equal(ActivityLog.Keep, l2.Runs.Count);
        Assert.Equal("W" + (ActivityLog.Keep + 4), l2.Runs[0].WorkspaceName);
    }
}

public class MiscTests
{
    [Theory]
    [InlineData("Strg+Alt+1", "Strg+Alt+1")]
    [InlineData("ctrl+shift+k", "Strg+Umschalt+K")]
    [InlineData("F9", "F9")]
    [InlineData("Alt+F2", "Alt+F2")]
    [InlineData("Win+Num3", "Win+Num3")]
    public void HotkeysParse(string input, string normalized) => Assert.Equal(normalized, Hotkeys.Normalize(input));

    [Theory]
    [InlineData("K")]
    [InlineData("Umschalt+K")]
    [InlineData("Strg+")]
    [InlineData("Strg+Foo")]
    [InlineData("")]
    public void HotkeysReject(string input) => Assert.Null(Hotkeys.Parse(input));

    [Fact]
    public void LastUsedTexts()
    {
        var now = new DateTime(2026, 11, 28, 10, 0, 0);
        Assert.Equal("heute", Texts.LastUsed(now.AddHours(-2), now));
        Assert.Equal("gestern", Texts.LastUsed(now.AddDays(-1), now));
        Assert.Equal("Montag", Texts.LastUsed(new DateTime(2026, 11, 23), now));
        Assert.Equal("12. Nov.", Texts.LastUsed(new DateTime(2026, 11, 12), now));
        Assert.Equal("3. März 2025", Texts.LastUsed(new DateTime(2025, 3, 3), now));
        Assert.Equal("noch nie", Texts.LastUsed(null, now));
    }

    [Fact]
    public void BrowserArgumentsOpenOneWindowWithTabs()
    {
        Assert.Equal(["--new-window", "https://trello.com", "https://github.com"],
            Launching.BrowserArguments(@"C:\Program Files\Google\Chrome\Application\chrome.exe", ["trello.com", " https://github.com "]));
        Assert.Equal(["-new-window", "https://a.de", "-new-tab", "https://b.de"],
            Launching.BrowserArguments(@"C:\firefox.exe", ["a.de", "b.de"]));
        Assert.Null(Launching.BrowserArguments(@"C:\unbekannt.exe", ["a.de"]));
    }

    [Fact]
    public void SplitArguments()
    {
        Assert.Equal(["-n", @"C:\Mein Ordner\x.txt", "--flag"], Launching.SplitArguments(@"-n ""C:\Mein Ordner\x.txt"" --flag"));
        Assert.Empty(Launching.SplitArguments("  "));
    }

    [Fact]
    public void CheckReportsMissingItems()
    {
        using var t = new TempDir();
        var file = Path.Combine(t.Path, "a.txt");
        File.WriteAllText(file, "x");
        Assert.Null(Launching.Check(new WorkspaceItem { Kind = ItemKind.Datei, Target = file }));
        Assert.Equal("Datei nicht gefunden", Launching.Check(new WorkspaceItem { Kind = ItemKind.Datei, Target = file + "x" })!.Title);
        Assert.Null(Launching.Check(new WorkspaceItem { Kind = ItemKind.Ordner, Target = t.Path }));
        Assert.NotNull(Launching.Check(new WorkspaceItem { Kind = ItemKind.Webseite, Urls = ["http://"] }));
        Assert.Null(Launching.Check(new WorkspaceItem { Kind = ItemKind.Webseite, Urls = ["moodle.uni.de/kurs"] }));
        Assert.Null(Launching.Check(new WorkspaceItem { Kind = ItemKind.Programm, Target = @"shell:AppsFolder\X!App" }));
    }

    [Fact]
    public void FileFinderFindsMovedFile()
    {
        using var t = new TempDir();
        var deep = Directory.CreateDirectory(Path.Combine(t.Path, "Archiv", "2026", "Projekt")).FullName;
        File.WriteAllText(Path.Combine(deep, "Briefing.docx"), "x");
        var hits = FileFinder.Find("Briefing.docx", false, [t.Path]);
        Assert.Equal(Path.Combine(deep, "Briefing.docx"), Assert.Single(hits));
        Assert.Single(FileFinder.Find("Projekt", true, [t.Path]));
        Assert.Empty(FileFinder.Find("Briefing.docx", false, [t.Path], maxDepth: 1));
    }

    [Fact]
    public void DefaultNames()
    {
        Assert.Equal("trello.com", new WorkspaceItem { Kind = ItemKind.Webseite, Urls = ["https://www.trello.com/b/x"] }.DisplayName);
        Assert.Equal("Code", new WorkspaceItem { Kind = ItemKind.Programm, Target = @"C:\VS\Code.exe" }.DisplayName.Replace("\\", "/").Split('/').Last());
        Assert.Equal("Eigener Name", new WorkspaceItem { Kind = ItemKind.Datei, Name = " Eigener Name ", Target = "x" }.DisplayName);
    }

public class ReviewFixTests
{
    [Fact]
    public void ImportNormalizesNullsAndRejectsBadKinds()
    {
        var list = Store.ParseImport("""{"name":"A","items":[{"kind":"Programm","target":null,"urls":null}]}""");
        Assert.Equal("", list[0].Items[0].Target);
        Assert.NotNull(Launching.Check(list[0].Items[0]));
        Assert.Throws<InvalidDataException>(() => Store.ParseImport("""{"name":"A","items":[{"kind":"Unsinn"}]}"""));
    }

    [Fact]
    public void ImportNeverBringsAHotkey()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fp-" + Guid.NewGuid());
        try
        {
            var store = new Store(dir);
            store.Load();
            store.Add(new Workspace { Name = "A", Hotkey = "Strg+Alt+1" });
            var imported = new List<Workspace> { new() { Name = "A", Hotkey = "Strg+Alt+2" }, new() { Name = "B", Hotkey = "Strg+Alt+3" } };
            store.Import(imported, replace: true);
            Assert.All(store.Data.Workspaces, w => Assert.Null(w.Hotkey));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Theory]
    [InlineData(@"\\server\share\datei.txt")]
    [InlineData("//server/share/datei.txt")]
    public void NetworkPathsAreNotProbed(string path)
    {
        Assert.True(Launching.IsNetworkPath(path));
        Assert.Null(Launching.Check(new WorkspaceItem { Kind = ItemKind.Datei, Target = path }));
    }
}

}

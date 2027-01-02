using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.ComTypes;
using ShortcutLauncher;

internal static class Tests
{
    private static int _failed, _count;

    private static void Check(string name, bool ok)
    {
        _count++;
        if (!ok) { _failed++; Console.WriteLine("FAIL: " + name); }
    }

    private static ShortcutItem Item(string name, string target = "x", string keywords = "", int count = 0)
    {
        var i = new ShortcutItem { Name = name, Target = target, Keywords = keywords, LaunchCount = count };
        i.Refresh();
        return i;
    }

    private static string Find(string query, params ShortcutItem[] items)
    {
        return string.Join(",", SearchEngine.Search(items, query).Select(i => i.Name));
    }

    private static int Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "slt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { Search(); Store(dir); Groups(dir); Snippets(dir); Factory(dir); Html(dir); Network(); Transfers(dir); Help(); Start(); }
        finally { Directory.Delete(dir, true); }
        Console.WriteLine((_count - _failed) + "/" + _count + " passed");
        return _failed == 0 ? 0 : 1;
    }

    private static void Search()
    {
        var chrome = Item("Google Chrome", @"C:\p\chrome.exe", "ブラウザ", 1);
        var calc = Item("電卓", "calc.exe", "けいさん");
        var memo = Item("メモ帳", "notepad.exe", "", 5);
        Check("empty = by use", Find("", chrome, calc, memo) == "メモ帳,Google Chrome,電卓");
        Check("case", Find("CHROME", chrome, calc) == "Google Chrome");
        Check("fullwidth", Find("chrome", chrome) == "Google Chrome");
        Check("hira->kata", Find("めも", memo, calc) == "メモ帳");
        Check("halfwidth kana", Find("ﾌﾞﾗｳｻﾞ", chrome, calc) == "Google Chrome");
        Check("keyword", Find("ケイサン", chrome, calc) == "電卓");
        Check("target", Find("notepad", chrome, memo) == "メモ帳");
        Check("AND, fullwidth space", Find("goo chr", chrome, calc) == "Google Chrome");
        Check("AND miss", Find("goo zzz", chrome) == "");
        Check("subsequence", Find("gchr", chrome, calc) == "Google Chrome");
        Check("no match", Find("zzz", chrome, calc, memo) == "");
        Check("prefix > word > contains", Find("ab", Item("xab", count: 9), Item("x ab"), Item("abx")) == "abx,x ab,xab");
        Check("later word start", Find("ab", Item("xab ab"), Item("xaby", count: 9)) == "xab ab,xaby");
        Check("bad surrogate", SearchEngine.Normalize("a\ud800") == "a\ud800");
    }

    private static void Store(string dir)
    {
        string path = Path.Combine(dir, "sub", "s.json"), warn;
        var store = new DataStore(path);
        Check("first run empty", store.Load(out warn).Shortcuts.Count == 0 && warn == null);
        var d = new AppData { HotkeyKey = 0x41, HotkeyEnabled = true };
        Check("hotkey off by default", !new AppData().HotkeyEnabled);
        d.Shortcuts.Add(Item("日本語 \"q\"", @"C:\あ\b.exe", "k", 3));
        store.Save(d);
        var r = store.Load(out warn);
        Check("round trip", warn == null && r.HotkeyEnabled && r.HotkeyKey == 0x41 && r.Shortcuts.Count == 1 &&
            r.Shortcuts[0].Name == "日本語 \"q\"" && r.Shortcuts[0].Target == @"C:\あ\b.exe" && r.Shortcuts[0].LaunchCount == 3);
        d.Shortcuts.Add(Item("two"));
        store.Save(d);
        File.WriteAllText(path, "{ broken");
        r = store.Load(out warn);
        Check("restore backup", warn != null && r.Shortcuts.Count == 1);
        Check("keeps broken file", File.ReadAllText(path + ".broken") == "{ broken");
        File.WriteAllText(path + ".bak", "");
        Check("both broken", store.Load(out warn).Shortcuts.Count == 0 && warn != null);
        File.WriteAllText(path, "{\"shortcuts\":[{\"target\":\"a.exe\"},{\"name\":\"no target\"},null]}");
        r = store.Load(out warn);
        Check("partial json", warn == null && r.HotkeyKey == AppData.DefaultKey && r.HotkeyModifiers == 3 && r.Shortcuts.Count == 1 && r.Shortcuts[0].Name == "");
        Check("duplicate", r.Contains(Item("z", "A.EXE")) && !r.Contains(Item("z", "b.exe")));
    }

    private static void Groups(string dir)
    {
        string path = Path.Combine(dir, "g.json"), warn;
        // 1.0 の保存データ(グループなし)
        File.WriteAllText(path, "{\"hotkeyModifiers\":6,\"hotkeyKey\":75,\"trayNoticeShown\":true,\"shortcuts\":[{\"name\":\"A\",\"target\":\"a.exe\",\"launchCount\":2},{\"name\":\"B\",\"target\":\"b.exe\"}]}");
        var store = new DataStore(path);
        var d = store.Load(out warn);
        Check("v1.0 data", warn == null && d.Shortcuts.Count == 2 && d.Groups.Count == 0 && d.Shortcuts[0].Group == "" && d.HotkeyKey == 75 && !d.HotkeyEnabled);
        d.AddGroup("仕事"); d.AddGroup(" Play "); d.AddGroup("play"); d.AddGroup(" ");
        Check("add, trim, dedupe", string.Join(",", d.Groups) == "仕事,Play");
        d.MoveTo(d.Shortcuts[0], "PLAY");
        Check("canonical name", d.Shortcuts[0].Group == "Play");
        d.MoveTo(d.Shortcuts[1], "新規");
        Check("move creates", string.Join(",", d.Groups) == "仕事,Play,新規");
        d.ReorderGroup("新規", -1); d.ReorderGroup("仕事", -1);
        Check("reorder", string.Join(",", d.Groups) == "仕事,新規,Play");
        d.RenameGroup("Play", "あそび");
        Check("rename + search by group", d.Shortcuts[0].Group == "あそび" && Find("アソビ", d.Shortcuts.ToArray()) == "A");
        store.Save(d);
        var r = store.Load(out warn);
        Check("group round trip", string.Join(",", r.Groups) == "仕事,新規,あそび" && r.Shortcuts[1].Group == "新規");
        r.RemoveGroup("あそび");
        Check("remove keeps items", r.Shortcuts.Count == 2 && r.Shortcuts[0].Group == "" && r.Groups.Count == 2);
        File.WriteAllText(path, "{\"groups\":[null,\"x\",\"X\"],\"shortcuts\":[{\"target\":\"a\",\"group\":\"y\"}]}");
        Check("repair groups", string.Join(",", store.Load(out warn).Groups) == "x,y");
    }

    private static void Snippets(string dir)
    {
        string warn, body = "あなたは編集者です。\n\n  次の文章を\t校正して \"引用\" も残す。\r\n" + new string('長', 50000);
        var i = ShortcutFactory.FromSnippet(body);
        Check("name from text", i.Name.StartsWith("あなたは編集者です。 次の文章を 校正して") && i.Name.EndsWith("…") && i.Name.Length == 31);
        Check("newlines", i.IsText && i.Text.StartsWith("あなたは編集者です。\r\n\r\n  次") && !i.Text.Contains("\r\r"));
        Check("short one line", ShortcutFactory.OneLine(" a \n b ", 30) == "a b");
        var store = new DataStore(Path.Combine(dir, "t.json"));
        var d = new AppData();
        d.Shortcuts.Add(i);
        store.Save(d);
        var r = store.Load(out warn);
        Check("long text round trip", warn == null && r.Shortcuts.Count == 1 && r.Shortcuts[0].Text == i.Text);
        Check("search body", Find("校正", r.Shortcuts.ToArray()) == i.Name);
        var a = r.Shortcuts[0];
        a.Attachments.Add(@"C:\書式\議事録.docx");
        store.Save(r);
        r = store.Load(out warn);
        Check("attachment round trip", r.Shortcuts[0].Attachments.Count == 1 && r.Shortcuts[0].Attachments[0] == @"C:\書式\議事録.docx" && r.Shortcuts[0].Preview.StartsWith("[添付 1] "));
        Check("search attachment", Find("docx", r.Shortcuts.ToArray()) == i.Name);
        Check("attachment differs", !r.Contains(i));
        r.Shortcuts[0].Attachments.Clear();
        Check("text duplicates", r.Contains(i) && !r.Contains(ShortcutFactory.FromSnippet("other")));
    }

    private static void Factory(string dir)
    {
        Check("url", ShortcutFactory.FromText("https://www.example.com/a?b=1").Name == "example.com");
        Check("www", ShortcutFactory.FromText("www.example.com").Target == "https://www.example.com");
        Check("drive is not url", !ShortcutFactory.IsUrl(@"C:\a") && ShortcutFactory.IsUrl("shell:AppsFolder"));
        Check("quotes", ShortcutFactory.CleanTarget(" \"C:\\a b\\c.exe\" ") == @"C:\a b\c.exe");
        string file = Path.Combine(dir, "報告 書.v2.txt");
        File.WriteAllText(file, "");
        Check("file name", ShortcutFactory.FromText(file).Name == "報告 書.v2");
        string folder = Path.Combine(dir, "my.folder");
        Directory.CreateDirectory(folder);
        Check("folder name", ShortcutFactory.FromPath(folder).Name == "my.folder");
        Check("drive root", ShortcutFactory.FromPath(@"C:\").Name.StartsWith("C:"));
        string url = Path.Combine(dir, "サイト.url");
        File.WriteAllText(url, "[InternetShortcut]\r\nURL=https://example.com/\r\n");
        var u = ShortcutFactory.FromPath(url);
        Check(".url", u.Name == "サイト" && u.Target == "https://example.com/");

        string lnk = Path.Combine(dir, "リンク.lnk");
        var link = (ShortcutFactory.IShellLinkW)new ShortcutFactory.ShellLink();
        link.SetPath(file);
        link.SetArguments("/x \"y z\"");
        link.SetWorkingDirectory(dir);
        ((IPersistFile)link).Save(lnk, true);
        var l = ShortcutFactory.FromPath(lnk);
        Check(".lnk", l.Name == "リンク" && l.Target == file && l.Arguments == "/x \"y z\"" && l.WorkingDirectory == dir);
        if (l.Target != file) Console.WriteLine("  got: " + l.Target + " / want: " + file + " / " + l.Arguments + " / " + l.WorkingDirectory);
        string bad = Path.Combine(dir, "bad.lnk");
        File.WriteAllText(bad, "nope");
        Check("bad .lnk registers itself", ShortcutFactory.FromPath(bad).Target == bad);
    }

    private static void Network()
    {
        Check("UNC is network", PathProbe.IsNetwork(@"\\server\share\a.docx") && !ShortcutFactory.IsUrl(@"\\server\share"));
        Check("local is not", !PathProbe.IsNetwork(@"C:\a") && !PathProbe.IsNetwork("notepad.exe") && !PathProbe.IsNetwork(""));
        if (Directory.Exists(@"N:\")) Check("mapped drive", PathProbe.IsNetwork(@"N:\docs"));
        var i = ShortcutFactory.FromText("\"\\\\srv\\共有 資料\\報告.xlsx\"");
        Check("UNC item", i.Target == @"\\srv\共有 資料\報告.xlsx" && i.Name == "報告" && Find("srv", i) == "報告");
        Check("UNC workdir", Launcher.CreateStartInfo(i, false).WorkingDirectory == @"\\srv\共有 資料");
        bool thrown = false;
        try { PathProbe.ThrowIfUnreachable(@"C:\no such\x.txt"); } catch (IOException) { thrown = true; }
        PathProbe.ThrowIfUnreachable(@"C:\windows");
        PathProbe.ThrowIfUnreachable(@"\\server");
        Check("unreachable", thrown);
        var w = System.Diagnostics.Stopwatch.StartNew();
        Check("slow share gives up", PathProbe.Wait(() => { System.Threading.Thread.Sleep(3000); return true; }, 200) == null && w.ElapsedMilliseconds < 1500);
        Check("fast answer", PathProbe.Wait(() => true, 1000) == true);
    }

    private static void Transfers(string dir)
    {
        string doc = Path.Combine(dir, "書式.docx"), zip = Path.Combine(dir, "e.zip"), files = Path.Combine(dir, "files");
        File.WriteAllText(doc, "DOC");
        var a = new AppData { HotkeyKey = 0x41 };
        a.AddGroup("空"); a.AddGroup("仕事");
        var text = ShortcutFactory.FromSnippet("議事録を\n作って");
        text.Attachments.Add(doc);
        text.Attachments.Add(Path.Combine(dir, "なし.xlsx"));
        text.Group = "仕事";
        a.Shortcuts.Add(text);
        a.Shortcuts.Add(Item("電卓", "calc.exe", "けいさん", 4));
        a.Refresh();

        var failed = Transfer.Export(a, null, true, zip);
        Check("export reports unreadable", failed.Count == 1 && failed[0].EndsWith("なし.xlsx") && !File.Exists(zip + ".tmp"));

        // 同じパソコン: 元のファイルをそのまま参照し、重複は飛ばす
        var p = Transfer.Open(zip);
        Check("package", p.Data.Shortcuts.Count == 2 && p.FileCount == 1 && p.Data.Groups.Count == 2);
        Transfer.ExtractFiles(p, files);
        var r = Transfer.Apply(a, p, false);
        Check("same PC skips all", r.Added == 0 && r.Skipped == 2 && a.Shortcuts.Count == 2 && !Directory.Exists(files));

        // 別のパソコン: 元のファイルがないので取り出す
        File.Delete(doc);
        var b = new AppData { HotkeyKey = 0x42 };
        b.Shortcuts.Add(Item("既存", "old.exe"));
        p = Transfer.Open(zip); Transfer.ExtractFiles(p, files);
        r = Transfer.Apply(b, p, false);
        var got = b.Shortcuts.Find(s => s.IsText);
        Check("merge", r.Added == 2 && b.Shortcuts.Count == 3 && b.HotkeyKey == 0x42 && got.Group == "仕事" && b.Groups.Contains("空") && got.Text == text.Text);
        Check("attachment extracted", got.Attachments[0].StartsWith(files) && Path.GetFileName(got.Attachments[0]) == "書式.docx" && File.ReadAllText(got.Attachments[0]) == "DOC");
        Check("missing one keeps path", got.Attachments[1].EndsWith("なし.xlsx"));
        File.WriteAllText(got.Attachments[0], "EDITED");
        p = Transfer.Open(zip); Transfer.ExtractFiles(p, files);
        r = Transfer.Apply(b, p, false);
        Check("import twice", r.Added == 0 && b.Shortcuts.Count == 3 && File.ReadAllText(got.Attachments[0]) == "EDITED" && Directory.GetFiles(files).Length == 0);

        // 置き換えと、控えからの復元
        string backup = Path.Combine(dir, "b.zip");
        var c = new AppData { HotkeyKey = 0x43 };
        c.AddGroup("旧"); c.Shortcuts.Add(Item("旧項目", "old.exe"));
        Transfer.Export(c, null, false, backup);
        Transfer.Apply(c, Transfer.Open(zip), true);
        Check("replace", c.Shortcuts.Count == 2 && !c.Groups.Contains("旧") && c.HotkeyKey == 0x43);
        Transfer.Apply(c, Transfer.Open(backup), true);
        Check("restore backup", c.Shortcuts.Count == 1 && c.Shortcuts[0].Name == "旧項目" && c.Groups.Count == 1);

        Transfer.Export(a, "仕事", false, zip);
        p = Transfer.Open(zip);
        Check("one group, overwrite", p.Data.Shortcuts.Count == 1 && p.Data.Groups.Single() == "仕事" && p.FileCount == 0);

        string raw = Path.Combine(dir, "raw.json"), warn;
        new DataStore(raw).Save(a);
        Check("raw data file", Transfer.Open(raw).Data.Shortcuts.Count == 2);
        foreach (var bad in new[] { "", "hello", "{}", "[1]", "PK broken zip" })
        {
            File.WriteAllText(raw, bad);
            bool rejected = false;
            try { Transfer.Open(raw); } catch (InvalidDataException) { rejected = true; }
            Check("rejects: " + bad, rejected);
        }

        // zip 内の名前でフォルダの外へ書かせない
        string evil = Path.Combine(dir, "evil.zip");
        using (var z = new System.IO.Compression.ZipArchive(File.Create(evil), System.IO.Compression.ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(z.CreateEntry("shortcuts.json").Open()))
                w.Write("{\"shortcuts\":[{\"text\":\"x\",\"attachments\":[\"Q:/../../evil.txt\"]}],\"files\":[{\"path\":\"Q:/../../evil.txt\",\"entry\":\"../../evil.txt\"}]}");
            using (var w = new StreamWriter(z.CreateEntry("../../evil.txt").Open())) w.Write("E");
        }
        p = Transfer.Open(evil); Transfer.ExtractFiles(p, files);
        Check("stays inside folder", Path.GetFullPath(p.Data.Shortcuts[0].Attachments[0]).StartsWith(files + "\\"));
        var store = new DataStore(Path.Combine(dir, "d", "s.json"));
        var now = new DateTime(2026, 12, 29);
        string b1 = store.NewBackupPath(now); File.WriteAllText(b1, "");
        Check("backup names", store.NewBackupPath(now) != b1);
        Check("still loads", new DataStore(Path.Combine(dir, "none.json")).Load(out warn).Shortcuts.Count == 0);
    }

    private static void Html(string dir)
    {
        string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
        byte[] bytes = Convert.FromBase64String(png);
        Directory.CreateDirectory(Path.Combine(dir, "img"));
        File.WriteAllBytes(Path.Combine(dir, "img", "ア イコン.png"), bytes);
        List<byte[]> images; string mark, path = Path.Combine(dir, "a.html");
        Action<string, string, int, string> check = (name, html, count, expected) =>
        {
            File.WriteAllText(path, html);
            HtmlIcon.Read(path, out images, out mark);
            Check("html " + name, images.Count == count && mark == expected);
        };
        check("none", "<html><head><title>x</title><link rel=stylesheet href=a.css></head>", 0, null);
        check("data png", "<link rel=\"shortcut icon\" href=\"data:image/png;base64," + png + "\">", 1, null);
        check("relative", "<LINK HREF='img/%E3%82%A2%20%E3%82%A4%E3%82%B3%E3%83%B3.png?v=1' REL='icon'>", 1, null);
        check("emoji svg", "<link rel=\"icon\" href=\"data:image/svg+xml,<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 100'><text y='.9em' font-size='90'>📊</text></svg>\">", 0, "📊");
        check("escaped svg", "<link rel='icon' href='data:image/svg+xml,%3Csvg%20xmlns=%22http://www.w3.org/2000/svg%22%3E%3Ctext%3E%F0%9F%93%9D%3C/text%3E%3C/svg%3E'>", 0, "📝");
        check("shape svg", "<link rel=icon href=\"data:image/svg+xml,<svg><circle r='4'/></svg>\">", 1, null);
        check("remote, missing, broken", "<link rel=icon href='https://example.com/a.png'><link rel=icon href='//srv/s/a.png'><link rel=icon href='\\\\srv\\s\\a.png'><link rel=icon href='no.png'><link rel=icon href='data:image/png;base64,@@'>", 0, null);
        check("commented", "<!-- <link rel=icon href='data:image/png;base64," + png + "'> -->", 0, null);
        check("unclosed", "<link rel=icon href='" + new string('a', 200000), 0, null);
        Check("html paths", HtmlIcon.PathOf(Item("a", @"C:\x\a.HTM")) == @"C:\x\a.HTM" && HtmlIcon.PathOf(Item("a", "file:///C:/x/a%20b.html")) == @"C:\x\a b.html" &&
            HtmlIcon.PathOf(Item("a", "https://example.com/a.html")) == null && HtmlIcon.PathOf(Item("a", @"C:\a.docx")) == null);
        var app = Item("a", @"C:\p\msedge.exe");
        app.Arguments = "--app=\"file:///C:/x/a.html\"";
        Check("html app", HtmlIcon.PathOf(app) == @"C:\x\a.html");
        app.Arguments = "--app=https://example.com/";
        Check("url app", HtmlIcon.PathOf(app) == null && HtmlIcon.KeyOf(app) != null);
        foreach (var args in new[] { "\"C:\\x y\\a.html\"", "--profile-directory=Default \"--app=C:\\x y\\a.html\"", "--new-window file:///C:/x%20y/a.html" })
        {
            app.Arguments = args;
            Check("browser args " + args, HtmlIcon.PathOf(app) == @"C:\x y\a.html");
        }
        app.Arguments = "--inprivate";
        Check("plain browser", HtmlIcon.KeyOf(app) == null);
        var colors = HtmlIcon.AssignColors(Enumerable.Range(0, 30).Select(n => Item("x", @"C:\x\" + n + ".html")), 12);
        Check("colors", colors.Count == 30 && colors.Values.GroupBy(c => c).All(g => g.Count() <= 3) && colors.Values.Take(12).Distinct().Count() == 12);
        Check("bad ico", HtmlIcon.LargestIcon(new byte[] { 0, 0, 1, 0, 1, 0, 16, 16, 0, 0, 1, 0, 32, 0, 255, 255, 255, 255, 22, 0, 0, 0, 0 }) == null);
        Check("initial", HtmlIcon.Initial("【業務】日報") == "業" && HtmlIcon.Initial("todo") == "T" && HtmlIcon.Initial("--") == "?");
    }

    private static void Help()
    {
        var topics = HelpTopic.Load("Ctrl + Alt + Space");
        var titles = topics.Select(t => t.Title).ToList();
        Check("help topics", titles.Count == 10 && titles.Distinct().Count() == 10 && topics.All(t => t.Lines.Count > 3));
        Check("help links", new[] { HelpTopic.Register, HelpTopic.Snippet, HelpTopic.Groups, HelpTopic.Settings, HelpTopic.Transfer }.All(titles.Contains));
        Check("help hotkey", topics[0].Lines.Any(l => l.Contains("Ctrl + Alt + Space")) && !topics.Any(t => t.Lines.Any(l => l.Contains("{"))));
    }

    private static void Start()
    {
        var i = Launcher.CreateStartInfo(Item("a", @"%SystemRoot%\notepad.exe"), false);
        Check("env + workdir", !i.FileName.Contains("%") && i.FileName.StartsWith(i.WorkingDirectory) && i.WorkingDirectory != "" && i.Verb == "");
        Check("admin", Launcher.CreateStartInfo(Item("a"), true).Verb == "runas");
        Check("url no workdir", Launcher.CreateStartInfo(Item("a", "https://example.com"), false).WorkingDirectory == "");
    }
}

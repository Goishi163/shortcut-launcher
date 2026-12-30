using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace ShortcutLauncher
{
    [DataContract]
    public sealed class ShortcutItem
    {
        [DataMember(Name = "name", Order = 0)] public string Name = "";
        [DataMember(Name = "target", Order = 1)] public string Target = "";
        [DataMember(Name = "arguments", Order = 2)] public string Arguments = "";
        [DataMember(Name = "workingDirectory", Order = 3)] public string WorkingDirectory = "";
        [DataMember(Name = "keywords", Order = 4)] public string Keywords = "";
        [DataMember(Name = "runAsAdmin", Order = 5)] public bool RunAsAdmin;
        [DataMember(Name = "launchCount", Order = 6)] public int LaunchCount;

        /// <summary>所属グループ。空なら未分類。</summary>
        [DataMember(Name = "group", Order = 7)] public string Group = "";

        /// <summary>コピーする文字列。空でなければ、起動の代わりにクリップボードへコピーする項目になる。</summary>
        [DataMember(Name = "text", Order = 8)] public string Text = "";

        /// <summary>文字列と一緒に渡すファイルのパス。元の場所を参照するだけで、複製はしない。</summary>
        [DataMember(Name = "attachments", Order = 9)] public List<string> Attachments = new List<string>();

        public bool IsText { get { return !string.IsNullOrEmpty(Text); } }

        // 検索用に正規化した文字列。保存はしない。
        internal string NameKey = "";
        internal string KeywordsKey = "";
        internal string TargetKey = "";
        internal string GroupKey = "";
        internal string TextKey = "";
        internal string Preview = ""; // 一覧に出す 1 行分

        /// <summary>手編集された JSON の欠損を補い、検索キーを作り直す。</summary>
        public void Refresh()
        {
            Name = Name ?? "";
            Target = Target ?? "";
            Arguments = Arguments ?? "";
            Text = Text ?? "";
            Attachments = Attachments ?? new List<string>();
            Attachments.RemoveAll(string.IsNullOrWhiteSpace);
            WorkingDirectory = WorkingDirectory ?? "";
            Keywords = Keywords ?? "";
            Group = (Group ?? "").Trim();
            NameKey = SearchEngine.Normalize(Name);
            KeywordsKey = SearchEngine.Normalize(Keywords);
            TargetKey = SearchEngine.Normalize(IsText ? string.Join("\n", Attachments) : Target);
            GroupKey = SearchEngine.Normalize(Group);
            TextKey = SearchEngine.Normalize(Text);
            Preview = (Attachments.Count > 0 ? "[添付 " + Attachments.Count + "] " : "") + ShortcutFactory.OneLine(Text, 200);
        }
    }

    [DataContract]
    public sealed class AppData
    {
        // Ctrl(2) + Alt(1)、Space(0x20)。RegisterHotKey の値をそのまま使う。
        public const int DefaultModifiers = 3;
        public const int DefaultKey = 0x20;

        [DataMember(Name = "hotkeyModifiers", Order = 0)] public int HotkeyModifiers = DefaultModifiers;
        [DataMember(Name = "hotkeyKey", Order = 1)] public int HotkeyKey = DefaultKey;
        /// <summary>呼び出しキーを使うか。項目のない古いデータでも false になる。</summary>
        [DataMember(Name = "hotkeyEnabled", Order = 2)] public bool HotkeyEnabled;
        [DataMember(Name = "trayNoticeShown", Order = 3)] public bool TrayNoticeShown;
        /// <summary>グループ名の一覧(表示順)。</summary>
        [DataMember(Name = "groups", Order = 4)] public List<string> Groups = new List<string>();
        [DataMember(Name = "shortcuts", Order = 5)] public List<ShortcutItem> Shortcuts = new List<ShortcutItem>();

        [OnDeserializing]
        private void SetDefaults(StreamingContext context)
        {
            HotkeyModifiers = DefaultModifiers;
            HotkeyKey = DefaultKey;
        }

        public void Refresh()
        {
            if (Shortcuts == null) Shortcuts = new List<ShortcutItem>();
            Shortcuts.RemoveAll(s => s == null || (string.IsNullOrWhiteSpace(s.Target) && !s.IsText));
            var names = Groups ?? new List<string>();
            Groups = new List<string>();
            foreach (var g in names) AddGroup(g);
            foreach (var s in Shortcuts) MoveTo(s, s.Group);
        }

        /// <summary>グループを追加し、登録されている表記を返す。同名(大文字小文字は無視)なら既存のものを使う。</summary>
        public string AddGroup(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "";
            string existing = FindGroup(name);
            if (existing != null) return existing;
            Groups.Add(name);
            return name;
        }

        public string FindGroup(string name)
        {
            return Groups.Find(g => string.Equals(g, name, StringComparison.OrdinalIgnoreCase));
        }

        public void MoveTo(ShortcutItem item, string group)
        {
            item.Group = AddGroup(group);
            item.Refresh();
        }

        public void RenameGroup(string from, string to)
        {
            Groups[Groups.IndexOf(from)] = to;
            foreach (var s in Shortcuts) if (s.Group == from) { s.Group = to; s.Refresh(); }
        }

        /// <summary>グループだけを消す。中のショートカットは未分類に移る。</summary>
        public void RemoveGroup(string name)
        {
            Groups.Remove(name);
            foreach (var s in Shortcuts) if (s.Group == name) { s.Group = ""; s.Refresh(); }
        }

        public void ReorderGroup(string name, int delta)
        {
            int from = Groups.IndexOf(name), to = from + delta;
            if (from < 0 || to < 0 || to >= Groups.Count) return;
            Groups.RemoveAt(from);
            Groups.Insert(to, name);
        }

        public bool Contains(ShortcutItem item)
        {
            return Shortcuts.Exists(s =>
                string.Equals(s.Target, item.Target, StringComparison.OrdinalIgnoreCase) &&
                s.Arguments == item.Arguments && s.Text == item.Text &&
                s.Attachments.SequenceEqual(item.Attachments, StringComparer.OrdinalIgnoreCase));
        }
    }
}

using System.Collections.Generic;
using System.IO;

namespace ShortcutLauncher
{
    /// <summary>Help.txt を読み、見出し(# )ごとの項目に分ける。</summary>
    public sealed class HelpTopic
    {
        // 他の画面から直接開く項目。Help.txt の見出しと一致させる。
        public const string Register = "登録・編集・削除";
        public const string Snippet = "文字列とファイルの添付";
        public const string Groups = "グループ";
        public const string Transfer = "エクスポートとインポート";
        public const string Settings = "設定とデータ";

        public string Title;
        public readonly List<string> Lines = new List<string>();

        public override string ToString() { return Title; }

        public static List<HelpTopic> Load(string hotkey)
        {
            var topics = new List<HelpTopic>();
            using (var stream = typeof(HelpTopic).Assembly.GetManifestResourceStream("Help.txt"))
            using (var reader = new StreamReader(stream))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.StartsWith("# ")) topics.Add(new HelpTopic { Title = line.Substring(2) });
                    else topics[topics.Count - 1].Lines.Add(line.Replace("{hotkey}", hotkey));
                }
            }
            return topics;
        }
    }
}

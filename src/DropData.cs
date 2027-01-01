using System;
using System.Windows.Forms;

namespace ShortcutLauncher
{
    /// <summary>他のアプリからドロップされたデータの読み取り。</summary>
    internal static class DropData
    {
        /// <summary>リンクとして受け取り、元のファイルは動かさない。ブラウザによってはコピーしか許可しない。</summary>
        public static DragDropEffects Effect(DragEventArgs e)
        {
            return (e.AllowedEffect & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.Copy & e.AllowedEffect;
        }

        public static bool HasFiles(IDataObject data) { return data.GetDataPresent(DataFormats.FileDrop); }

        public static string[] Files(IDataObject data) { return data.GetData(DataFormats.FileDrop) as string[] ?? new string[0]; }

        /// <summary>文字が URL ならリンク、それ以外なら文字列の項目にする。文字がなければ null。</summary>
        public static ShortcutItem TextItem(IDataObject data)
        {
            var text = data.GetData(DataFormats.UnicodeText) as string;
            if (string.IsNullOrWhiteSpace(text)) return null;
            Uri uri;
            bool url = text.Trim().IndexOfAny(new[] { ' ', '\n' }) < 0 && Uri.TryCreate(text.Trim(), UriKind.Absolute, out uri) &&
                       (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
            return url ? ShortcutFactory.FromText(text) : ShortcutFactory.FromSnippet(text);
        }
    }
}

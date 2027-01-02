using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ShortcutLauncher
{
    /// <summary>
    /// HTML ファイルの中で指定されたアイコンを取り出す。Windows に聞くとブラウザのアイコンになり、見分けられないため。
    /// インターネット上の画像は取りに行かない。
    /// </summary>
    public static class HtmlIcon
    {
        private const int MaxHtml = 1 << 20, MaxImage = 4 << 20;

        // 属性値の中の > で切れないよう、引用符の中はまとめて読む。
        private static readonly Regex Link = Create(@"<link\b(?>[^>""']+|""[^""]*""|'[^']*')*>");
        private static readonly Regex Attribute = Create(@"([\w:\-]+)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))");
        private static readonly Regex Comment = Create(@"<!--.*?-->");
        private static readonly Regex SvgText = Create(@"<text\b[^>]*>(.*?)</text>");
        private static readonly Regex SvgShape = Create(@"<(?:rect|circle|ellipse|line|polyline|polygon|path|use|image)\b");
        private static readonly Regex Tag = Create(@"<[^>]*>");
        private static readonly Regex Argument = Create(@"(?:[^\s""]+|""[^""]*"")+");
        private static readonly Regex Browser = Create(@"(?:^|[\\/])(?:msedge|chrome|brave|vivaldi|opera|firefox)(?:_proxy)?(?:\.exe)?$");

        private static Regex Create(string pattern)
        {
            return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        }

        /// <summary>HTML ファイルを開く項目なら、そのファイルのパスを返す。違えば null。</summary>
        public static string PathOf(ShortcutItem item)
        {
            return IsBrowser(item) ? BrowserArguments(item).Select(HtmlPath).FirstOrDefault(p => p != null) : HtmlPath(item.Target);
        }

        /// <summary>
        /// Windows に聞くとブラウザのアイコンになってしまう項目なら、見分けるためのキーを返す。違えば null。
        /// HTML のほか、ブラウザで特定のページやアプリを開くショートカットも含む。
        /// </summary>
        public static string KeyOf(ShortcutItem item)
        {
            string html = PathOf(item);
            if (html != null || !IsBrowser(item)) return html;
            return BrowserArguments(item).Any(a => ShortcutFactory.IsUrl(a) || a.StartsWith("--app-id=", StringComparison.OrdinalIgnoreCase))
                ? item.Target + "\n" + item.Arguments : null;
        }

        private static bool IsBrowser(ShortcutItem item) { return item.Arguments.Length > 0 && Browser.IsMatch(item.Target); }

        /// <summary>引数を 1 つずつに分け、引用符と --app= を外す。</summary>
        private static IEnumerable<string> BrowserArguments(ShortcutItem item)
        {
            return Argument.Matches(item.Arguments).Cast<Match>().Select(m => m.Value.Replace("\"", ""))
                .Select(a => a.StartsWith("--app=", StringComparison.OrdinalIgnoreCase) ? a.Substring(6) : a);
        }

        private static string HtmlPath(string path)
        {
            if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                Uri uri;
                if (!Uri.TryCreate(path, UriKind.Absolute, out uri)) return null;
                path = uri.LocalPath;
            }
            else if (ShortcutFactory.IsUrl(path)) return null;
            return new[] { ".html", ".htm", ".xhtml", ".shtml", ".mht", ".mhtml" }.Any(x => path.EndsWith(x, StringComparison.OrdinalIgnoreCase))
                ? Environment.ExpandEnvironmentVariables(path) : null;
        }

        /// <param name="images">画像ファイルの中身。大きいものから順に並ぶ。</param>
        /// <param name="mark">SVG に絵文字や文字だけが描かれている場合の、その文字。なければ null。</param>
        public static void Read(string path, out List<byte[]> images, out string mark)
        {
            images = new List<byte[]>();
            mark = null;
            string html = Comment.Replace(Encoding.UTF8.GetString(ReadBytes(path, MaxHtml, true)), "");
            var found = new List<KeyValuePair<int, byte[]>>();
            foreach (Match link in Link.Matches(html))
            {
                var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match a in Attribute.Matches(link.Value))
                    attributes[a.Groups[1].Value] = WebUtility.HtmlDecode(a.Groups[2].Value + a.Groups[3].Value + a.Groups[4].Value);
                string rel, href, sizes;
                if (!attributes.TryGetValue("rel", out rel) || !attributes.TryGetValue("href", out href)) continue;
                var kinds = rel.ToLowerInvariant().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                bool touch = kinds.Any(k => k.StartsWith("apple-touch-icon"));
                if (!touch && !kinds.Contains("icon")) continue;

                byte[] data = Load(href, Path.GetDirectoryName(path));
                if (data == null || data.Length == 0) continue;
                string text = SvgMark(data);
                if (text != null) { mark = mark ?? text; continue; }
                attributes.TryGetValue("sizes", out sizes);
                var size = Regex.Match(sizes ?? "", @"^\d{1,4}");
                found.Add(new KeyValuePair<int, byte[]>(size.Success ? int.Parse(size.Value) : touch ? 180 : IsSvg(data) ? 64 : 32, data));
            }
            images = found.OrderByDescending(x => x.Key).Select(x => x.Value).ToList();
        }

        /// <summary>
        /// 自動で作るアイコンの色番号を、パスから決める。同じ色が続けて使われないよう、空いている番号へずらす。
        /// </summary>
        public static Dictionary<string, int> AssignColors(IEnumerable<ShortcutItem> items, int count)
        {
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var used = new HashSet<int>();
            foreach (var item in items)
            {
                string path = KeyOf(item);
                if (path == null || result.ContainsKey(path)) continue;
                uint hash = 2166136261;
                foreach (char c in path.ToUpperInvariant()) hash = unchecked((hash ^ c) * 16777619);
                int color = (int)((hash ^ (hash >> 16)) % count);
                if (used.Count == count) used.Clear();
                while (!used.Add(color)) color = (color + 1) % count;
                result[path] = color;
            }
            return result;
        }

        /// <summary>自動で作るアイコンに入れる 1 文字。記号は飛ばす。</summary>
        public static string Initial(string name)
        {
            var e = StringInfo.GetTextElementEnumerator(name ?? "");
            while (e.MoveNext())
                if (char.IsLetterOrDigit(e.GetTextElement(), 0)) return e.GetTextElement().ToUpperInvariant();
            return "?";
        }

        /// <summary>
        /// .ico から一番大きい画像を取り出す。中身が PNG なら PNG、そうでなければ 1 枚だけの .ico を返す。壊れていれば null。
        /// </summary>
        public static byte[] LargestIcon(byte[] ico)
        {
            int best = -1, bestScore = -1;
            for (int i = 0, count = BitConverter.ToUInt16(ico, 4); i < count && 22 + i * 16 <= ico.Length; i++)
            {
                int at = 6 + i * 16, width = ico[at] == 0 ? 256 : ico[at];
                int score = width * 100 + BitConverter.ToUInt16(ico, at + 6); // 同じ大きさなら色数の多いほう
                if (score > bestScore) { best = at; bestScore = score; }
            }
            if (best < 0) return null;
            long size = BitConverter.ToUInt32(ico, best + 8), offset = BitConverter.ToUInt32(ico, best + 12);
            if (size < 8 || offset + size > ico.Length) return null;
            bool png = ico[offset] == 0x89 && ico[offset + 1] == 'P';
            var result = new byte[(png ? 0 : 22) + size];
            Array.Copy(ico, offset, result, png ? 0 : 22, size);
            if (png) return result;
            Array.Copy(ico, best, result, 6, 16);
            result[2] = result[4] = 1;
            result[18] = 22; result[19] = result[20] = result[21] = 0;
            return result;
        }

        private static byte[] Load(string href, string folder)
        {
            href = href.Trim();
            try
            {
                if (href.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    int comma = href.IndexOf(',');
                    if (comma < 0) return null;
                    string body = Uri.UnescapeDataString(href.Substring(comma + 1));
                    return href.Substring(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase)
                        ? Convert.FromBase64String(body) : Encoding.UTF8.GetBytes(body);
                }
                // HTML から見た相対パスだけを読む。他のサーバーやドライブへは問い合わせない。
                string file = Uri.UnescapeDataString(href.Split('?', '#')[0]).Replace('/', '\\');
                if (file.Length == 0 || file[0] == '\\' || file.Contains(":")) return null;
                return ReadBytes(Path.Combine(folder, file), MaxImage, false);
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static byte[] ReadBytes(string path, int max, bool allowPartial)
        {
            using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (s.Length > max && !allowPartial) return null;
                var data = new byte[(int)Math.Min(s.Length, max)];
                int n, total = 0;
                while (total < data.Length && (n = s.Read(data, total, data.Length - total)) > 0) total += n;
                Array.Resize(ref data, total);
                return data;
            }
        }

        public static bool IsSvg(byte[] data)
        {
            return Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 4096)).IndexOf("<svg", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>1、2 文字の文字だけでできた SVG なら、その文字。違えば null。</summary>
        private static string SvgMark(byte[] data)
        {
            if (!IsSvg(data)) return null;
            string svg = Encoding.UTF8.GetString(data);
            if (SvgShape.IsMatch(svg) || SvgText.Matches(svg).Count != 1) return null;
            string text = WebUtility.HtmlDecode(Tag.Replace(SvgText.Match(svg).Groups[1].Value, "")).Trim();
            return text.Length > 0 && new StringInfo(text).LengthInTextElements <= 2 ? text : null;
        }
    }
}

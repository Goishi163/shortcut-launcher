using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace ShortcutLauncher
{
    /// <summary>
    /// アイコンを別スレッドで読み込む。応答しないネットワークパスがあっても画面を止めない。
    /// </summary>
    internal sealed class IconCache
    {
        // 値は、指定した場所にアイコンを描く処理。
        private readonly Dictionary<string, Action<Graphics, Rectangle>> _icons =
            new Dictionary<string, Action<Graphics, Rectangle>>(StringComparer.OrdinalIgnoreCase);
        // 共有フォルダは応答が遅いことがあるので、ローカルとは別の列で読み込む。
        private readonly Worker _local = new Worker(), _network = new Worker();
        private readonly Action<Action> _post;
        private readonly Action _loaded;

        private Dictionary<string, int> _tileColors = new Dictionary<string, int>();

        /// <summary>登録内容が変わったときに呼ぶ。</summary>
        public void SetItems(IEnumerable<ShortcutItem> items) { _tileColors = HtmlIcon.AssignColors(items, Glyphs.TileColorCount); }

        private Action<Graphics, Rectangle> Tile(string text, string html)
        {
            return (g, box) =>
            {
                int color;
                _tileColors.TryGetValue(html, out color);
                Glyphs.DrawTile(g, text, color, box);
            };
        }

        /// <param name="post">UI スレッドで処理を実行する関数</param>
        /// <param name="loaded">アイコンが届いたときに UI スレッドで呼ばれる</param>
        public IconCache(Action<Action> post, Action loaded)
        {
            _post = post;
            _loaded = loaded;
        }

        /// <summary>UI スレッドから呼ぶ。未取得なら null を返し、裏で読み込む。HTML は、指定されたアイコンがない間は名前から作る。</summary>
        public Action<Graphics, Rectangle> Get(ShortcutItem item)
        {
            string html = HtmlIcon.PathOf(item);
            var app = html == null ? InstalledApp.Match(item.Arguments) : Match.Empty;
            string target = html ?? (app.Success ? item.Target + "\n" + item.Arguments : item.Target);
            Action<Graphics, Rectangle> icon;
            if (_icons.TryGetValue(target, out icon)) return icon ?? (html != null ? Tile(HtmlIcon.Initial(item.Name), html) : null);
            _icons[target] = null;
            if (html != null)
            {
                (PathProbe.IsNetwork(html) ? _network : _local).Add(() => LoadAndPost(target, () => LoadHtml(html), true));
                return Tile(HtmlIcon.Initial(item.Name), html);
            }
            string path = Environment.ExpandEnvironmentVariables(item.Target);
            if (PathProbe.IsNetwork(path))
            {
                // つながらなくても種類は分かるように、まず名前だけで決めたアイコンを出しておく。
                _local.Add(() => LoadAndPost(target, () => LoadByName(path), false));
                _network.Add(() => LoadAndPost(target, () => LoadExisting(path), true));
            }
            else _local.Add(() => LoadAndPost(target, () => (app.Success ? LoadInstalledApp(path, item.Arguments, app.Groups[1].Value) : null)
                                                          ?? LoadExisting(path) ?? LoadByName(path), true));
            return null;
        }

        private void LoadAndPost(string target, Func<Action<Graphics, Rectangle>> load, bool replace)
        {
            Action<Graphics, Rectangle> icon = null;
            try { icon = load(); }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException ||
                                       ex is NotSupportedException || ex is RegexMatchTimeoutException ||
                                       ex is System.Runtime.InteropServices.ExternalException) { }
            if (icon == null) return;
            _post(() =>
            {
                if (!replace && _icons[target] != null) return;
                _icons[target] = icon;
                _loaded();
            });
        }

        /// <summary>最初に必要になったときにスレッドを 1 本作り、順に処理する。</summary>
        private sealed class Worker
        {
            private readonly BlockingCollection<Action> _queue = new BlockingCollection<Action>();
            private Thread _thread;

            public void Add(Action work)
            {
                _queue.Add(work);
                if (_thread != null) return;
                _thread = new Thread(() => { foreach (var w in _queue.GetConsumingEnumerable()) w(); }) { IsBackground = true, Name = "icons" };
                _thread.SetApartmentState(ApartmentState.STA); // シェル API の要件
                _thread.Start();
            }
        }

        private static Action<Graphics, Rectangle> Draw(Icon icon)
        {
            return icon == null ? (Action<Graphics, Rectangle>)null : (g, box) => g.DrawIcon(icon, box);
        }

        private static Action<Graphics, Rectangle> Draw(Bitmap image)
        {
            return (g, box) =>
            {
                float scale = Math.Min((float)box.Width / image.Width, (float)box.Height / image.Height);
                float w = image.Width * scale, h = image.Height * scale;
                var state = g.Save();
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(image, box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
                g.Restore(state);
            };
        }

        // ---- HTML とブラウザのアプリ ----

        private Action<Graphics, Rectangle> LoadHtml(string path)
        {
            List<byte[]> images;
            string mark;
            HtmlIcon.Read(path, out images, out mark);
            foreach (var data in images)
            {
                var image = Decode(data);
                if (image != null) return Draw(image);
            }
            return mark == null ? null : Tile(mark, path);
        }

        /// <summary>画像を読み、一覧に出すのに十分な大きさへ縮める。読めない形式なら null。</summary>
        private static Bitmap Decode(byte[] data)
        {
            const int max = 128;
            try
            {
                bool ico = data.Length > 22 && data[0] == 0 && data[1] == 0 && data[2] == 1 && data[3] == 0;
                if (ico) data = HtmlIcon.LargestIcon(data);
                if (data == null) return null;
                using (var stream = new MemoryStream(data))
                {
                    if (ico && data[0] == 0) using (var icon = new Icon(stream)) return icon.ToBitmap();
                    using (var image = Image.FromStream(stream, false, false))
                    {
                        if ((long)image.Width * image.Height > 32000000) return null;
                        float scale = Math.Min(1, (float)max / Math.Max(image.Width, image.Height));
                        var small = new Bitmap(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)));
                        using (var g = Graphics.FromImage(small))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.DrawImage(image, 0, 0, small.Width, small.Height);
                        }
                        return small;
                    }
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is OutOfMemoryException || ex is IOException ||
                                       ex is System.Runtime.InteropServices.ExternalException)
            {
                return null; // GDI+ は壊れた画像を OutOfMemoryException で知らせることがある
            }
        }

        private static readonly Regex InstalledApp = new Regex(@"--app-id=([a-p]{32})\b", RegexOptions.CultureInvariant);

        /// <summary>Edge や Chrome に「アプリとしてインストール」したサイトは、ブラウザが保存したアイコンを使う。</summary>
        private static Action<Graphics, Rectangle> LoadInstalledApp(string browser, string arguments, string id)
        {
            string vendor = browser.IndexOf("msedge", StringComparison.OrdinalIgnoreCase) >= 0 ? @"Microsoft\Edge"
                : browser.IndexOf("chrome", StringComparison.OrdinalIgnoreCase) >= 0 ? @"Google\Chrome" : null;
            if (vendor == null) return null;
            var profile = Regex.Match(arguments, @"--profile-directory=(?:""([^""\\/:]+)""|([^\s""\\/:]+))");
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), vendor, "User Data",
                profile.Success ? profile.Groups[1].Value + profile.Groups[2].Value : "Default", "Web Applications", "_crx_" + id);
            if (!Directory.Exists(folder)) return null;
            foreach (var file in Directory.GetFiles(folder, "*.ico"))
            {
                var image = Decode(File.ReadAllBytes(file));
                if (image != null) return Draw(image);
            }
            return null;
        }

        // ---- Windows から取得するアイコン ----

        private static Action<Graphics, Rectangle> LoadExisting(string path)
        {
            if (Directory.Exists(path)) return Draw(NativeMethods.GetFileIcon(path));
            if (!File.Exists(path)) return null;
            var icon = path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? NativeMethods.GetExeIcon(path) : null;
            return Draw(icon ?? NativeMethods.GetFileIcon(path));
        }

        private static Action<Graphics, Rectangle> LoadByName(string path)
        {
            return Draw(NativeMethods.GetTypeIcon(path, Path.GetExtension(path).Length == 0));
        }
    }
}

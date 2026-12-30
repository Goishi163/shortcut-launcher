using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;

namespace ShortcutLauncher
{
    /// <summary>
    /// アイコンを別スレッドで読み込む。応答しないネットワークパスがあっても画面を止めない。
    /// </summary>
    internal sealed class IconCache
    {
        private readonly Dictionary<string, Icon> _icons = new Dictionary<string, Icon>(StringComparer.OrdinalIgnoreCase);
        // 共有フォルダは応答が遅いことがあるので、ローカルとは別の列で読み込む。
        private readonly Worker _local = new Worker(), _network = new Worker();
        private readonly Action<Action> _post;
        private readonly Action _loaded;

        /// <param name="post">UI スレッドで処理を実行する関数</param>
        /// <param name="loaded">アイコンが届いたときに UI スレッドで呼ばれる</param>
        public IconCache(Action<Action> post, Action loaded)
        {
            _post = post;
            _loaded = loaded;
        }

        /// <summary>UI スレッドから呼ぶ。未取得なら null を返し、裏で読み込む。</summary>
        public Icon Get(string target)
        {
            Icon icon;
            if (_icons.TryGetValue(target, out icon)) return icon;
            _icons[target] = null;
            string path = Environment.ExpandEnvironmentVariables(target);
            if (PathProbe.IsNetwork(path))
            {
                // つながらなくても種類は分かるように、まず名前だけで決めたアイコンを出しておく。
                _local.Add(() => LoadAndPost(target, () => LoadByName(path), false));
                _network.Add(() => LoadAndPost(target, () => LoadExisting(path), true));
            }
            else _local.Add(() => LoadAndPost(target, () => LoadExisting(path) ?? LoadByName(path), true));
            return null;
        }

        private void LoadAndPost(string target, Func<Icon> load, bool replace)
        {
            Icon icon = null;
            try { icon = load(); }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException ||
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

        private static Icon LoadExisting(string path)
        {
            if (Directory.Exists(path)) return NativeMethods.GetFileIcon(path);
            if (!File.Exists(path)) return null;
            var icon = path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? NativeMethods.GetExeIcon(path) : null;
            return icon ?? NativeMethods.GetFileIcon(path);
        }

        private static Icon LoadByName(string path)
        {
            return NativeMethods.GetTypeIcon(path, Path.GetExtension(path).Length == 0);
        }
    }
}

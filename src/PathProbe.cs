using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace ShortcutLauncher
{
    /// <summary>
    /// ファイルの有無を調べる。つながらない共有フォルダへの問い合わせは数十秒止まることがあるので、待つ時間に上限を設ける。
    /// </summary>
    public static class PathProbe
    {
        private const int TimeoutMs = 1500;
        private const uint DriveRemote = 4;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern uint GetDriveType(string root);

        /// <summary>\\サーバー\共有 の形、またはネットワークドライブなら true。通信はしない。</summary>
        public static bool IsNetwork(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (path.StartsWith(@"\\") || path.StartsWith("//")) return true;
            if (path.Length < 2 || path[1] != ':') return false;
            return GetDriveType(path.Substring(0, 2) + "\\") == DriveRemote;
        }

        /// <summary>時間内に分からなければ null。</summary>
        public static bool? FileExists(string path) { return Wait(() => File.Exists(path), TimeoutMs); }

        public static bool? DirectoryExists(string path) { return Wait(() => Directory.Exists(path), TimeoutMs); }

        internal static bool? Wait(Func<bool> check, int timeoutMs)
        {
            var task = Task.Run(check);
            return task.Wait(timeoutMs) ? task.Result : (bool?)null;
        }

        /// <summary>
        /// 共有フォルダにつながらない、またはファイルがないときに例外を出す。何度も待たされる前に 1 回で判断するため。
        /// 認証が必要な場合などは、Windows 側の画面に任せるので例外にしない。
        /// </summary>
        public static void ThrowIfUnreachable(string path)
        {
            if (path.Trim('\\', '/').IndexOfAny(new[] { '\\', '/' }) < 0) return; // \\サーバー だけの指定
            try { File.GetAttributes(path); }
            catch (UnauthorizedAccessException) { }
            catch (IOException ex) when (!IsUnreachable(ex)) { }
        }

        private static bool IsUnreachable(IOException ex)
        {
            if (ex is FileNotFoundException || ex is DirectoryNotFoundException) return true;
            // ERROR_REM_NOT_LIST, BAD_NETPATH, NETNAME_DELETED, BAD_NET_NAME, SEM_TIMEOUT, NETWORK_UNREACHABLE, HOST_UNREACHABLE
            return Array.IndexOf(new[] { 51, 53, 64, 67, 121, 1231, 1232 }, ex.HResult & 0xFFFF) >= 0;
        }

        /// <summary>待たずに調べ、結果を post 経由(UI スレッド)で返す。</summary>
        public static void FileExistsAsync(string path, Action<Action> post, Action<bool> done)
        {
            Task.Run(() =>
            {
                bool found = File.Exists(path);
                post(() => done(found));
            });
        }
    }
}

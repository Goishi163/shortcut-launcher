using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;

namespace ShortcutLauncher
{
    /// <summary>ドロップされたファイルや URL から登録項目を作る。</summary>
    public static class ShortcutFactory
    {
        // C:\ のようなドライブ名と区別するため、スキームは 2 文字以上とする。
        private static readonly Regex Scheme = new Regex(@"^[a-zA-Z][a-zA-Z0-9+.\-]+:", RegexOptions.CultureInvariant);

        public static bool IsUrl(string target)
        {
            return target != null && Scheme.IsMatch(target);
        }

        /// <summary>入力欄の値を整える(引用符の除去、www. への https:// 付与)。</summary>
        public static string CleanTarget(string text)
        {
            string s = (text ?? "").Trim();
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"') s = s.Substring(1, s.Length - 2).Trim();
            if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) s = "https://" + s;
            return s;
        }

        public static ShortcutItem FromText(string text)
        {
            string target = CleanTarget(text);
            return IsUrl(target) ? FromUrl(target, null) : FromPath(target);
        }

        /// <summary>クリップボードにコピーする文字列の項目を作る。</summary>
        public static ShortcutItem FromSnippet(string text)
        {
            var item = new ShortcutItem { Name = OneLine(text, 30), Text = WindowsNewLines(text) };
            item.Refresh();
            return item;
        }

        public static string WindowsNewLines(string text)
        {
            return Regex.Replace(text ?? "", @"\r\n|\r|\n", "\r\n");
        }

        /// <summary>空白と改行をまとめて 1 行にし、長ければ切り詰める。</summary>
        public static string OneLine(string text, int max)
        {
            var sb = new StringBuilder();
            bool space = false;
            foreach (char c in text ?? "")
            {
                if (char.IsWhiteSpace(c)) { space = sb.Length > 0; continue; }
                if (space) { sb.Append(' '); space = false; }
                sb.Append(c);
                if (sb.Length > max) break;
            }
            if (sb.Length <= max) return sb.ToString();
            sb.Length = char.IsHighSurrogate(sb[max - 1]) ? max - 1 : max;
            return sb.Append('…').ToString();
        }

        public static ShortcutItem FromPath(string path)
        {
            string ext = "";
            try { ext = Path.GetExtension(path).ToLowerInvariant(); } catch (ArgumentException) { }

            ShortcutItem item = null;
            bool link = (ext == ".url" || ext == ".lnk") && PathProbe.FileExists(path) == true;
            if (link && ext == ".url") item = FromUrlFile(path);
            else if (link) item = FromLink(path);
            if (item == null) item = new ShortcutItem { Name = DisplayName(path), Target = path };
            item.Refresh();
            return item;
        }

        private static ShortcutItem FromUrl(string url, string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                Uri uri;
                name = Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Host.Length > 0 ? uri.Host : url;
                if (name.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) name = name.Substring(4);
            }
            var item = new ShortcutItem { Name = name, Target = url };
            item.Refresh();
            return item;
        }

        private static ShortcutItem FromUrlFile(string path)
        {
            try
            {
                foreach (var line in File.ReadAllLines(path, Encoding.Default))
                    if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase) && line.Length > 4)
                        return FromUrl(line.Substring(4).Trim(), Path.GetFileNameWithoutExtension(path));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        /// <summary>.lnk の中身を取り出す。元の .lnk を消しても起動できるようにするため。</summary>
        private static ShortcutItem FromLink(string path)
        {
            object obj = null;
            try
            {
                obj = new ShellLink();
                ((IPersistFile)obj).Load(path, 0);
                var link = (IShellLinkW)obj;

                var target = new StringBuilder(1024);
                link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
                // ストアアプリなどはパスを持たない。その場合は .lnk 自体を登録する。
                if (target.Length == 0) return null;

                var args = new StringBuilder(2048);
                var dir = new StringBuilder(1024);
                link.GetArguments(args, args.Capacity);
                link.GetWorkingDirectory(dir, dir.Capacity);
                return new ShortcutItem
                {
                    Name = Path.GetFileNameWithoutExtension(path),
                    Target = target.ToString(),
                    Arguments = args.ToString(),
                    WorkingDirectory = dir.ToString()
                };
            }
            catch (Exception ex) when (ex is COMException || ex is IOException ||
                                       ex is UnauthorizedAccessException || ex is InvalidCastException)
            {
                return null;
            }
            finally
            {
                if (obj != null) Marshal.ReleaseComObject(obj);
            }
        }

        private static string DisplayName(string path)
        {
            try
            {
                string trimmed = path.TrimEnd('\\', '/');
                string name = PathProbe.DirectoryExists(path) == true ? Path.GetFileName(trimmed) : Path.GetFileNameWithoutExtension(trimmed);
                return string.IsNullOrEmpty(name) ? path : name;
            }
            catch (ArgumentException) { return path; }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        internal class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        internal interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr findData, uint flags);
            void GetIDList(out IntPtr pidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int showCmd);
            void SetShowCmd(int showCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int cch, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr hwnd, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }
    }
}

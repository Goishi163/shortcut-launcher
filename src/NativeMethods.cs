using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace ShortcutLauncher
{
    internal static class NativeMethods
    {
        public const int WM_HOTKEY = 0x0312;
        public const int EM_SETCUEBANNER = 0x1501;
        public const uint MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool AllowSetForegroundWindow(int processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, uint count);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int processId);

        /// <summary>前面にある他アプリのウィンドウ。自分のウィンドウか、何もなければ Zero。</summary>
        public static IntPtr ForegroundOfOtherApp()
        {
            var window = GetForegroundWindow();
            int pid;
            if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out pid) == 0) return IntPtr.Zero;
            using (var self = System.Diagnostics.Process.GetCurrentProcess()) return pid == self.Id ? IntPtr.Zero : window;
        }

        /// <summary>exe に埋め込まれた先頭のアイコンを取得する。取れなければ null。</summary>
        public static Icon GetExeIcon(string path)
        {
            var large = new IntPtr[1];
            uint count = ExtractIconEx(path, 0, large, null, 1);
            return count == 0 || count == uint.MaxValue ? null : Own(large[0]);
        }

        /// <summary>実在するファイルやフォルダのアイコンを取得する。取れなければ null。</summary>
        public static Icon GetFileIcon(string path) { return GetShellIcon(path, 0, 0); }

        /// <summary>名前だけから種類に合うアイコンを取得する。ファイルにはアクセスしない。</summary>
        public static Icon GetTypeIcon(string path, bool folder)
        {
            const uint SHGFI_USEFILEATTRIBUTES = 0x10, FILE_ATTRIBUTE_DIRECTORY = 0x10, FILE_ATTRIBUTE_NORMAL = 0x80;
            return GetShellIcon(path, folder ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL, SHGFI_USEFILEATTRIBUTES);
        }

        private static Icon GetShellIcon(string path, uint attributes, uint flags)
        {
            const uint SHGFI_ICON = 0x100;
            var info = new SHFILEINFO();
            var result = SHGetFileInfo(path, attributes, ref info, (uint)Marshal.SizeOf(info), SHGFI_ICON | flags);
            return result == IntPtr.Zero ? null : Own(info.hIcon);
        }

        /// <summary>ハンドルを複製して自前で管理する Icon にし、元のハンドルは解放する。</summary>
        private static Icon Own(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return null;
            try
            {
                using (var icon = Icon.FromHandle(handle)) return (Icon)icon.Clone();
            }
            finally { DestroyIcon(handle); }
        }
    }
}

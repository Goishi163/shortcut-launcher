using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Forms;

namespace ShortcutLauncher
{
    /// <summary>
    /// 古いバージョンが常駐したままだと、新しい exe を開いても古い画面が出るだけになる。確認してから入れ替える。
    /// </summary>
    internal static class OldVersion
    {
        /// <summary>古いバージョンを終了させ、代わりに起動してよければ true。</summary>
        public static bool Replace()
        {
            string version;
            using (var old = Find(out version))
            {
                if (old == null) return false;
                if (MessageBox.Show("前のバージョン(" + version + ")が動いています。\n終了して、新しいバージョン(" + Application.ProductVersion +
                        ")に切り替えますか?\n\n登録内容はそのまま残ります。", MainForm.AppTitle,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
                try
                {
                    // 登録内容は変更のたびに保存しているので、終了させても失われない。
                    old.Kill();
                    if (!old.WaitForExit(5000)) return false;
                }
                catch (InvalidOperationException) { } // 確認している間に終了した
                catch (Win32Exception ex)
                {
                    MessageBox.Show("前のバージョンを終了できませんでした。\n" + ex.Message + "\n\n画面右下の稲妻のアイコンを右クリックし、「終了」を選んでから起動し直してください。",
                        MainForm.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }
            SettingsForm.MoveStartup();
            return true;
        }

        private static Process Find(out string version)
        {
            version = null;
            Process found = null;
            int self, session;
            using (var me = Process.GetCurrentProcess()) { self = me.Id; session = me.SessionId; }
            var current = new Version(Application.ProductVersion);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    Version v;
                    // 「ShortcutLauncher (1).exe」のように、ダウンロードで名前が変わったものも含める。
                    if (found == null && p.Id != self && p.SessionId == session &&
                        p.ProcessName.StartsWith("ShortcutLauncher", StringComparison.OrdinalIgnoreCase))
                    {
                        var info = p.MainModule.FileVersionInfo;
                        if (info.ProductName == Application.ProductName && Version.TryParse(info.FileVersion, out v) &&
                            new Version(v.Major, v.Minor, Math.Max(0, v.Build)) < current)
                        {
                            found = p;
                            version = v.ToString(3);
                            continue; // 呼び出し元で使うので閉じない
                        }
                    }
                }
                catch (Win32Exception) { }
                catch (InvalidOperationException) { }
                p.Dispose();
            }
            return found;
        }
    }
}

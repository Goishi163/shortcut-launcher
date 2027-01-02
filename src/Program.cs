using System;
using System.Threading;
using System.Windows.Forms;

namespace ShortcutLauncher
{
    internal static class Program
    {
        public const string TrayArgument = "--tray";
        private const string InstanceName = @"Local\ShortcutLauncher-6f0d1c52";

        [STAThread]
        private static void Main(string[] args)
        {
            bool first;
            using (var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName, out first))
            {
                if (!first && !OldVersion.Replace())
                {
                    // 2 つ目の起動では、常駐中のウィンドウを前に出して終わる。
                    NativeMethods.AllowSetForegroundWindow(-1);
                    showSignal.Set();
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                var store = new DataStore(DataStore.DefaultPath);
                string warning;
                AppData data;
                try { data = store.Load(out warning); }
                catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
                {
                    // 読めないまま続けると保存時に中身を失うので、起動しない。
                    MessageBox.Show("保存データを開けませんでした。\n" + ex.Message, MainForm.AppTitle,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                if (warning != null)
                    MessageBox.Show(warning, MainForm.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);

                bool startHidden = Array.IndexOf(args, TrayArgument) >= 0;
                using (var form = new MainForm(store, data, startHidden))
                {
                    var wait = ThreadPool.RegisterWaitForSingleObject(showSignal,
                        (s, t) => form.Post(form.ShowLauncher), null, Timeout.Infinite, false);
                    Application.Run(form);
                    wait.Unregister(null);
                }
            }
        }
    }
}

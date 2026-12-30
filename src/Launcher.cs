using System;
using System.Diagnostics;
using System.IO;

namespace ShortcutLauncher
{
    public static class Launcher
    {
        public static ProcessStartInfo CreateStartInfo(ShortcutItem item, bool asAdmin)
        {
            string target = Environment.ExpandEnvironmentVariables(item.Target);
            var info = new ProcessStartInfo(target) { UseShellExecute = true };
            info.Arguments = Environment.ExpandEnvironmentVariables(item.Arguments);
            info.WorkingDirectory = WorkingDirectory(item, target);
            if (asAdmin || item.RunAsAdmin) info.Verb = "runas";
            return info;
        }

        public static void Launch(ShortcutItem item, bool asAdmin)
        {
            using (Process.Start(CreateStartInfo(item, asAdmin))) { }
        }

        public static void OpenLocation(ShortcutItem item)
        {
            string target = Environment.ExpandEnvironmentVariables(item.Target);
            if (!File.Exists(target) && !Directory.Exists(target))
                throw new FileNotFoundException("ファイルまたはフォルダが見つかりません。\n" + target);
            using (Process.Start("explorer.exe", "/select,\"" + target + "\"")) { }
        }

        private static string WorkingDirectory(ShortcutItem item, string target)
        {
            if (!string.IsNullOrWhiteSpace(item.WorkingDirectory))
                return Environment.ExpandEnvironmentVariables(item.WorkingDirectory);
            if (ShortcutFactory.IsUrl(target)) return "";
            try { return Path.IsPathRooted(target) ? Path.GetDirectoryName(target) ?? "" : ""; }
            catch (ArgumentException) { return ""; }
        }
    }
}

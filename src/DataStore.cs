using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace ShortcutLauncher
{
    /// <summary>設定とショートカットを 1 つの JSON に保存する。</summary>
    public sealed class DataStore
    {
        private readonly string _path;

        public DataStore(string path) { _path = path; }

        public static string DefaultPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "ShortcutLauncher", "shortcuts.json");
            }
        }

        /// <summary>インポートした添付ファイルの置き場所。</summary>
        public string FilesFolder { get { return Path.Combine(Path.GetDirectoryName(_path), "files"); } }

        /// <summary>インポート直前の登録を控えるファイル名。</summary>
        public string NewBackupPath(DateTime now)
        {
            string folder = Path.Combine(Path.GetDirectoryName(_path), "backup");
            Directory.CreateDirectory(folder);
            string name = Path.Combine(folder, "インポート前_" + now.ToString("yyyyMMdd_HHmmss"));
            string path = name + ".zip";
            for (int i = 2; File.Exists(path); i++) path = name + "_" + i + ".zip";
            return path;
        }

        private string BackupPath { get { return _path + ".bak"; } }

        /// <summary>壊れていればバックアップから復元し、warning に説明を入れる。</summary>
        public AppData Load(out string warning)
        {
            warning = null;
            if (!File.Exists(_path) && !File.Exists(BackupPath)) return new AppData();

            Exception error = null;
            if (File.Exists(_path))
            {
                try { return Read(_path); }
                catch (Exception ex) when (IsBadData(ex)) { error = ex; }

                // 次の保存で上書きされないよう、壊れたファイルを残しておく。
                File.Copy(_path, _path + ".broken", true);
            }

            if (File.Exists(BackupPath))
            {
                try
                {
                    var data = Read(BackupPath);
                    warning = "保存データを読み込めなかったため、1つ前の状態に戻しました。";
                    return data;
                }
                catch (Exception ex) when (IsBadData(ex)) { error = ex; }
            }

            warning = "保存データを読み込めなかったため、空の状態で起動しました。\n元のファイル: " +
                      _path + ".broken\n\n" + (error == null ? "" : error.Message);
            return new AppData();
        }

        public void Save(AppData data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            string temp = _path + ".tmp";
            using (var fs = File.Create(temp))
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(fs, new UTF8Encoding(false), false, true, "  "))
                    new DataContractJsonSerializer(typeof(AppData)).WriteObject(w, data);
                fs.Flush(true);
            }
            if (File.Exists(_path)) File.Replace(temp, _path, BackupPath);
            else File.Move(temp, _path);
        }

        private static AppData Read(string path)
        {
            using (var fs = File.OpenRead(path))
            {
                var data = (AppData)new DataContractJsonSerializer(typeof(AppData)).ReadObject(fs);
                if (data == null) throw new SerializationException("ファイルが空です。");
                data.Refresh();
                return data;
            }
        }

        private static bool IsBadData(Exception ex)
        {
            return ex is SerializationException || ex is System.Xml.XmlException || ex is FormatException;
        }
    }
}

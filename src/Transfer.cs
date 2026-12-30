using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace ShortcutLauncher
{
    /// <summary>
    /// 登録内容のエクスポートとインポート。
    /// ファイルは zip で、中身は shortcuts.json と、任意で添付ファイルの実体。
    /// </summary>
    public static class Transfer
    {
        private const string DataEntry = "shortcuts.json";

        [DataContract]
        private sealed class Manifest
        {
            [DataMember(Name = "groups", Order = 0)] public List<string> Groups;
            [DataMember(Name = "shortcuts", Order = 1)] public List<ShortcutItem> Shortcuts;
            [DataMember(Name = "files", Order = 2)] public List<PackedFile> Files;
        }

        [DataContract]
        private sealed class PackedFile
        {
            [DataMember(Name = "path", Order = 0)] public string Path = "";
            [DataMember(Name = "entry", Order = 1)] public string Entry = "";
        }

        /// <summary>読み込んだエクスポートファイル。まだ今の登録には反映していない。</summary>
        public sealed class Package
        {
            internal string Source;
            internal Dictionary<string, string> Entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public AppData Data;
            public int FileCount { get { return Entries.Count; } }
        }

        public sealed class ImportResult
        {
            public int Added, Skipped;
        }

        // ---- エクスポート ----

        /// <param name="group">null ならすべて、"" なら未分類、それ以外はそのグループだけ。</param>
        /// <returns>読めずに入れられなかった添付ファイルのパス。</returns>
        public static List<string> Export(AppData data, string group, bool includeFiles, string path)
        {
            var manifest = new Manifest
            {
                Shortcuts = data.Shortcuts.Where(s => group == null || s.Group == group).ToList(),
                Groups = group == null ? data.Groups : data.Groups.Where(g => g == group).ToList(),
                Files = new List<PackedFile>()
            };
            var failed = new List<string>();

            // 途中で失敗したときに、上書き先の古いファイルを壊さない。
            string temp = path + ".tmp";
            try
            {
                using (var stream = File.Create(temp))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    if (includeFiles)
                        foreach (var file in manifest.Shortcuts.SelectMany(s => s.Attachments).Distinct(StringComparer.OrdinalIgnoreCase))
                        {
                            string entry = "files/" + (manifest.Files.Count + 1) + "/" + Path.GetFileName(file);
                            if (AddFile(zip, file, entry)) manifest.Files.Add(new PackedFile { Path = file, Entry = entry });
                            else failed.Add(file);
                        }
                    using (var s = zip.CreateEntry(DataEntry).Open())
                    using (var w = JsonReaderWriterFactory.CreateJsonWriter(s, new UTF8Encoding(false), false, true, "  "))
                        new DataContractJsonSerializer(typeof(Manifest)).WriteObject(w, manifest);
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
            }
            catch
            {
                try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
            return failed;
        }

        private static bool AddFile(ZipArchive zip, string file, string entry)
        {
            FileStream source;
            // Word で開いたままのファイルも読めるように、書き込み中の共有を許す。
            try { source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                                       ex is ArgumentException || ex is NotSupportedException) { return false; }
            using (source)
            using (var target = zip.CreateEntry(entry).Open()) source.CopyTo(target);
            return true;
        }

        // ---- インポート ----

        /// <summary>エクスポートしたファイルのほか、アプリの保存データ(shortcuts.json)そのものも読める。</summary>
        public static Package Open(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                bool isZip = stream.ReadByte() == 'P' && stream.ReadByte() == 'K';
                stream.Position = 0;
                if (!isZip) return Parse(stream, path);
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    var entry = zip.GetEntry(DataEntry);
                    if (entry == null) throw NotOurs(null);
                    using (var s = entry.Open()) return Parse(s, path);
                }
            }
        }

        private static Package Parse(Stream stream, string path)
        {
            Manifest m;
            try { m = (Manifest)new DataContractJsonSerializer(typeof(Manifest)).ReadObject(stream); }
            catch (Exception ex) when (ex is SerializationException || ex is System.Xml.XmlException || ex is FormatException)
            {
                throw NotOurs(ex);
            }
            if (m == null || m.Shortcuts == null) throw NotOurs(null);

            var package = new Package { Source = path, Data = new AppData { Groups = m.Groups, Shortcuts = m.Shortcuts } };
            package.Data.Refresh();
            foreach (var f in m.Files ?? new List<PackedFile>())
                if (f != null && !string.IsNullOrEmpty(f.Path) && !string.IsNullOrEmpty(f.Entry)) package.Entries[f.Path] = f.Entry;
            return package;
        }

        private static InvalidDataException NotOurs(Exception inner)
        {
            return new InvalidDataException("このアプリでエクスポートしたファイルではないか、壊れています。", inner);
        }

        /// <summary>
        /// 添付ファイルを取り出す。元の場所にファイルがあればそれを使い続け、ない場合だけ filesFolder に置いて参照先を変える。
        /// </summary>
        public static void ExtractFiles(Package package, string filesFolder)
        {
            if (package.Entries.Count == 0) return;
            var moved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var zip = ZipFileOpen(package.Source))
                foreach (var pair in package.Entries)
                {
                    if (PathProbe.FileExists(pair.Key) == true) continue;
                    var entry = zip.GetEntry(pair.Value);
                    if (entry != null) moved[pair.Key] = Extract(entry, pair.Key, filesFolder);
                }
            foreach (var item in package.Data.Shortcuts)
            {
                string to;
                for (int i = 0; i < item.Attachments.Count; i++)
                    if (moved.TryGetValue(item.Attachments[i], out to)) item.Attachments[i] = to;
                item.Refresh();
            }
        }

        private static ZipArchive ZipFileOpen(string path)
        {
            return new ZipArchive(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), ZipArchiveMode.Read);
        }

        /// <summary>
        /// 内容のハッシュを名前にしたフォルダへ置く。同じファイルをもう一度インポートしても増えず、
        /// 保存先は zip 内の名前に左右されないので、フォルダの外へ書かれることもない。
        /// </summary>
        private static string Extract(ZipArchiveEntry entry, string originalPath, string filesFolder)
        {
            Directory.CreateDirectory(filesFolder);
            string temp = Path.Combine(filesFolder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                string hash;
                using (var sha = SHA256.Create())
                {
                    using (var source = entry.Open())
                    using (var target = File.Create(temp)) source.CopyTo(target);
                    using (var written = File.OpenRead(temp))
                        hash = BitConverter.ToString(sha.ComputeHash(written), 0, 8).Replace("-", "").ToLowerInvariant();
                }
                string folder = Path.Combine(filesFolder, hash);
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, SafeName(originalPath));
                if (!File.Exists(path)) File.Move(temp, path); // 既にあれば、手直しされていても上書きしない
                return path;
            }
            finally { File.Delete(temp); }
        }

        private static string SafeName(string path)
        {
            string name = path.Substring(path.LastIndexOfAny(new[] { '\\', '/', ':' }) + 1);
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim(' ', '.');
            return name.Length == 0 ? "file" : name;
        }

        /// <summary>今の登録に反映する。呼び出しキーなどの設定は変えない。</summary>
        public static ImportResult Apply(AppData current, Package package, bool replace)
        {
            var result = new ImportResult();
            if (replace)
            {
                current.Shortcuts = new List<ShortcutItem>();
                current.Groups = new List<string>();
            }
            foreach (var g in package.Data.Groups) current.AddGroup(g);
            foreach (var item in package.Data.Shortcuts)
            {
                if (current.Contains(item)) { result.Skipped++; continue; }
                current.MoveTo(item, item.Group);
                current.Shortcuts.Add(item);
                result.Added++;
            }
            return result;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace RPGMakerUtils.Resources
{
    internal sealed class GameFileChange
    {
        internal readonly string Path;
        internal readonly Action<string> Write;
        internal GameFileChange(string path, Action<string> write)
        {
            Path = GameBackupLayout.Relative(path);
            Write = write;
        }
    }

    internal sealed class BackupFile
    {
        internal string Path;
        internal string OriginalHash;
        internal string InstalledHash;
        internal bool Target;
        internal string Slot;
    }

    internal sealed class GameBackup
    {
        internal readonly List<BackupFile> Files = new List<BackupFile>();
        internal readonly HashSet<string> NewDirectories = new HashSet<string>(GameBackupLayout.Names);
        private readonly GameBackupLayout layout;

        private GameBackup(GameBackupLayout layout) { this.layout = layout; }

        internal static GameBackup Prepare(GameBackupLayout layout, string stage, IList<GameFileChange> changes)
        {
            var backup = new GameBackup(layout);
            var names = new HashSet<string>(GameBackupLayout.Names);
            foreach (var change in changes)
            {
                layout.ValidateFile(change.Path, true);
                if (!names.Add(change.Path)) throw new InvalidDataException("重复的目标文件：" + change.Path);
                backup.Add(change.Path, true);
            }
            if (!names.Contains(layout.Primary) || !File.Exists(layout.Resolve(layout.Primary)))
                throw new FileNotFoundException("缺少游戏原件：" + layout.Primary);
            if (layout.Feature == GameFeature.Translation)
            {
                if (!changes.Any(c => GameBackupLayout.StartsWith(c.Path, "data/")))
                    throw new InvalidDataException("data 目录中没有可翻译的 JSON 文件。");
                foreach (string file in layout.DataFiles())
                    if (names.Add(file)) backup.Add(file, false);
            }

            foreach (var file in backup.Files)
            {
                var attributes = GameBackupLayout.Attributes(layout.Resolve(file.Path));
                if (attributes.HasValue)
                {
                    if ((attributes.Value & FileAttributes.Directory) != 0)
                        throw new IOException("预期为文件，实际为目录：" + file.Path);
                    file.OriginalHash = GameBackupLayout.Digest(layout.Resolve(file.Path));
                }
                else if (!file.Target || layout.Feature == GameFeature.Translation)
                    throw new FileNotFoundException("找不到待备份文件：" + file.Path);
                else
                {
                    var parent = Path.GetDirectoryName(file.Path);
                    while (!string.IsNullOrEmpty(parent) && !Directory.Exists(layout.Resolve(parent)))
                    {
                        backup.NewDirectories.Add(GameBackupLayout.Relative(parent));
                        parent = Path.GetDirectoryName(parent);
                    }
                }
            }

            foreach (var group in backup.Originals())
            {
                using (var zip = ZipFile.Open(Path.Combine(stage, Path.GetFileName(group.Key)), ZipArchiveMode.Create))
                    foreach (var file in group)
                        zip.CreateEntryFromFile(layout.Resolve(file.Path), layout.EntryFor(file.Path), CompressionLevel.Optimal);
            }

            backup.Verify(stage, null);
            Directory.CreateDirectory(Path.Combine(stage, "pending"));
            for (int i = 0; i < changes.Count; i++)
            {
                var file = backup.Files[i];
                string pending = Pending(stage, file);
                try
                {
                    changes[i].Write(pending);
                    file.InstalledHash = GameBackupLayout.Digest(pending);
                }
                catch (Exception ex) { throw new IOException("准备写入 " + file.Path + " 失败：" + ex.Message, ex); }
            }
            backup.Save(stage);
            return backup;
        }

        private BackupFile Add(string path, bool target)
        {
            var file = new BackupFile { Path = path, Target = target, Slot = Files.Count.ToString(CultureInfo.InvariantCulture) };
            Files.Add(file);
            return file;
        }

        internal static string Pending(string folder, BackupFile file)
        {
            return GameBackupLayout.Under(folder, "pending/" + file.Slot);
        }

        private IEnumerable<IGrouping<string, BackupFile>> Originals()
        {
            return Files.Where(f => f.OriginalHash != null).GroupBy(f => layout.ArchiveFor(f.Path), GameBackupLayout.Names);
        }

        internal void Verify(string directory, string restoreStage)
        {
            foreach (var group in Originals())
            {
                string archive = GameBackupLayout.Under(directory, Path.GetFileName(group.Key));
                if (!File.Exists(archive) && group.Key != GameBackupLayout.Extras) archive = layout.Resolve(group.Key);
                var expected = group.ToDictionary(f => layout.EntryFor(f.Path), GameBackupLayout.Names);
                try
                {
                    using (var zip = ZipFile.OpenRead(archive))
                    {
                        foreach (var entry in zip.Entries)
                        {
                            string key = GameBackupLayout.Relative(entry.FullName);
                            BackupFile file;
                            if (!expected.TryGetValue(key, out file)) throw new InvalidDataException("多余或重复的条目：" + key);
                            string hash;
                            using (var input = entry.Open())
                            {
                                if (restoreStage != null && file.Target && !File.Exists(Pending(directory, file)))
                                {
                                    string temp = Path.Combine(restoreStage, file.Slot);
                                    using (var output = File.Open(temp, FileMode.CreateNew, FileAccess.Write)) input.CopyTo(output);
                                    hash = GameBackupLayout.Digest(temp);
                                }
                                else hash = GameBackupLayout.Digest(input);
                            }
                            if (hash != file.OriginalHash) throw new InvalidDataException("SHA-256 校验失败：" + file.Path);
                            expected.Remove(key);
                        }
                    }
                    if (expected.Count != 0) throw new InvalidDataException("缺少条目：" + expected.Keys.First());
                }
                catch (Exception ex) { throw new IOException("校验 " + group.Key + " 失败：" + ex.Message, ex); }
            }
        }

        private void Save(string directory)
        {
            var xml = new XElement("backup", new XAttribute("version", 1), new XAttribute("feature", layout.Feature),
                Files.Select(f => new XElement("file", new XAttribute("path", f.Path),
                    f.OriginalHash == null ? null : new XAttribute("original", f.OriginalHash),
                    f.Target ? new XAttribute("installed", f.InstalledHash) : null)),
                NewDirectories.Select(d => new XElement("directory", new XAttribute("path", d))));
            string manifest = Path.Combine(directory, "manifest.xml");
            xml.Save(manifest);
            File.WriteAllText(Path.Combine(directory, "manifest.sha256"), GameBackupLayout.Digest(manifest));
        }

        internal static GameBackup Load(GameBackupLayout layout)
        {
            string manifest = GameBackupLayout.Under(layout.Operation, "manifest.xml");
            string checksum = GameBackupLayout.Under(layout.Operation, "manifest.sha256");
            if (GameBackupLayout.Digest(manifest) != File.ReadAllText(checksum))
                throw new InvalidDataException("备份清单 SHA-256 校验失败：" + manifest);
            var xml = XElement.Load(manifest);
            if (xml.Name != "backup" || (string)xml.Attribute("version") != "1" ||
                (string)xml.Attribute("feature") != layout.Feature.ToString()) throw new InvalidDataException("备份类型或版本不匹配。");

            var backup = new GameBackup(layout);
            var names = new HashSet<string>(GameBackupLayout.Names);
            foreach (var item in xml.Elements("file"))
            {
                string name = GameBackupLayout.Relative((string)item.Attribute("path"));
                bool target = item.Attribute("installed") != null;
                layout.ValidateFile(name, target);
                if (!names.Add(name)) throw new InvalidDataException("备份清单含重复文件：" + name);
                var file = backup.Add(name, target);
                file.OriginalHash = (string)item.Attribute("original");
                file.InstalledHash = (string)item.Attribute("installed");
                if (!target && file.OriginalHash == null) throw new InvalidDataException("条目缺少原件：" + name);
            }
            if (!backup.Files.Any(f => f.Target && f.OriginalHash != null && GameBackupLayout.Names.Equals(f.Path, layout.Primary)))
                throw new InvalidDataException("备份清单缺少原件：" + layout.Primary);
            foreach (var item in xml.Elements("directory"))
            {
                string name = GameBackupLayout.Relative((string)item.Attribute("path"));
                if (!backup.Files.Any(f => f.Target && GameBackupLayout.StartsWith(f.Path, name + "/")))
                    throw new InvalidDataException("清单中的目录不属于目标文件：" + name);
                backup.NewDirectories.Add(name);
            }
            return backup;
        }
    }
}

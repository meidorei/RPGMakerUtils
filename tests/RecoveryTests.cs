using RPGMakerUtils.Models;
using RPGMakerUtils.Resources;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RPGMakerUtils.Tests
{
    internal static partial class GameFileTests
    {
        private static void Zip(string path, string entryName, string contents)
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                if (entryName == null) return;
                using (var stream = zip.CreateEntry(entryName, CompressionLevel.NoCompression).Open())
                {
                    byte[] data = Encoding.UTF8.GetBytes(contents);
                    stream.Write(data, 0, data.Length);
                }
            }
        }

        private static void LegacyRoundTrip(string root)
        {
            Zip(Path.Combine(root, "data.zip"), @"data\Actors.json", Actors);
            Zip(Path.Combine(root, "js/plugins.js.zip"), "plugins.js", Plugins);
            Write(root, "data/Actors.json", "changed");
            Write(root, "js/plugins.js", "changed");
            var restored = Restore(root, GameFeature.Translation);
            Check(restored.Complete && restored.Message.Contains("2 个文件"), "Legacy count incorrect");
            Check(Read(root, "data/Actors.json") == Actors && Read(root, "js/plugins.js") == Plugins, "Legacy data damaged");
            string dict = Write(root, "translations.json", "locally owned");
            string script = Write(root, GameBackupLayout.Script, "locally owned");
            Zip(Path.Combine(root, "js/plugins.js.zip"), "plugins.js", "original");
            Restore(root, GameFeature.Plugin);
            Check(Read(root, "js/plugins.js") == "original" && File.Exists(dict) && File.Exists(script), "Ambiguous legacy restore deleted local files");
        }

        private static void FailedPreparation(string root)
        {
            string dict = Write(root, "dict.json", "{}");
            var files = new[] { "Actors.json" };
            using (File.Open(Path.Combine(root, "js/plugins.js"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Fails(() => GameModifications.Translate(root, dict, false, files), "plugins.js");
            Check(!File.Exists(Path.Combine(root, "data.zip")) && !File.Exists(Path.Combine(root, "js/plugins.js.zip")), "Failed backups published");
            Write(root, "data/Broken.json", "[");
            Fails(() => GameModifications.Translate(root, dict, true, new[] { "Actors.json", "Broken.json" }), "Broken.json");
            Fails(() => GameModifications.Translate(root, dict, true, new[] { "Missing.json" }), "Missing.json");
            Check(Read(root, "data/Actors.json") == Actors && Read(root, "js/plugins.js") == Plugins, "Preparation modified game");
            Check(!GameFileTransaction.Available(root, GameFeature.Translation, true), "Phantom recovery offered");
        }

        private static GameFileChange[] TwoFiles() => new[] {
            new GameFileChange(GameBackupLayout.Plugins, temp => File.WriteAllText(temp, "updated list")),
            new GameFileChange(GameBackupLayout.Dictionary, temp => File.WriteAllText(temp, "updated dictionary")) };

        private static void InterruptedWrite(string root, bool lockRollback)
        {
            string dictionary = Write(root, GameBackupLayout.Dictionary, "old dictionary");
            FileStream second = null, first = null;
            try
            {
                var tx = new GameFileTransaction(root, GameFeature.Plugin);
                Fails(() => tx.Apply(TwoFiles(), path =>
                {
                    if (path != GameBackupLayout.Plugins) return;
                    second = File.Open(dictionary, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    if (lockRollback) first = File.Open(Path.Combine(root, path), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                }), lockRollback ? "自动回退未完成" : "已自动回退");
            }
            finally { second?.Dispose(); first?.Dispose(); }
            Check(GameFileTransaction.Available(root, GameFeature.Plugin, true) == lockRollback, "Incorrect recovery availability");
            if (lockRollback) Check(Restore(root, GameFeature.Plugin).Complete, "Retry failed");
            Check(Read(root, GameBackupLayout.Plugins) == Plugins && File.ReadAllText(dictionary) == "old dictionary", "Rollback damaged original");
        }

        private static void PartialLegacy(string root)
        {
            string pluginZip = Path.Combine(root, "js/plugins.js.zip");
            Zip(pluginZip, null, null);
            Fails(() => Restore(root, GameFeature.Plugin), "为空");
            Check(File.Exists(pluginZip) && Read(root, "js/plugins.js") == Plugins, "Empty legacy ZIP consumed");
            File.Delete(pluginZip);
            Zip(pluginZip, "wrong.js", "wrong");
            Fails(() => Restore(root, GameFeature.Plugin), "wrong.js");
            File.Delete(pluginZip);
            Zip(pluginZip, "plugins.js", Plugins);
            string dataZip = Path.Combine(root, "data.zip");
            Zip(dataZip, "data/Actors.json", "available original");
            Write(root, "data/Other.json", "missing from ZIP");
            var result = Restore(root, GameFeature.Translation);
            Check(!result.Complete && result.Message.Contains("2 个文件") && result.Message.Contains("Other.json"), "Partial legacy ZIP accepted");
            Check(Read(root, "data/Actors.json") == "available original" && Read(root, "data/Other.json") == "missing from ZIP", "Partial legacy recovered incorrectly");
            Check(File.Exists(pluginZip) && File.Exists(dataZip), "Partial legacy backups deleted");
        }

        private static void EditedAddition(string root)
        {
            string dict = Write(root, "input.json", "{\"key\":\"value\"}");
            GameModifications.InstallPlugin(root, dict, Models.PluginVersions.ComprehensiveTranslation);
            string script = Write(root, GameBackupLayout.Script, "player edit");
            Write(root, ".rpgmakerutils/Plugin/user-note.txt", "keep this too");
            Fails(() => Restore(root, GameFeature.Plugin), "新增文件已被修改");
            Check(File.ReadAllText(script) == "player edit" && File.Exists(Path.Combine(root, "js/plugins.js.zip")), "Edited addition or backup lost");
            Check(!File.Exists(Path.Combine(root, GameBackupLayout.Dictionary)), "An independent addition was not rolled back");
            string userCopy = Path.Combine(root, "js/plugins/player.js");
            File.Move(script, userCopy);
            var result = Restore(root, GameFeature.Plugin);
            Check(result.Complete && Read(root, GameBackupLayout.Plugins) == Plugins && File.ReadAllText(userCopy) == "player edit", "Retry damaged user copy");
            var notes = Directory.GetFiles(Path.Combine(root, ".rpgmakerutils"), "user-note.txt", SearchOption.AllDirectories);
            Check(notes.Length == 1 && File.ReadAllText(notes[0]) == "keep this too", "Untracked metadata was deleted");
        }

        private static void LockedLegacyRestore(string root)
        {
            string backup = Path.Combine(root, "js/main.js.zip");
            Zip(backup, "main.js", "backup main");
            using (File.Open(Path.Combine(root, "js/main.js"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Fails(() => Restore(root, GameFeature.Cheat), "main.js");
            Check(File.Exists(backup), "Failed legacy restore deleted backup");
            Check(Restore(root, GameFeature.Cheat).Complete && Read(root, "js/main.js") == "backup main", "Legacy retry failed");

            string dataZip = Path.Combine(root, "data.zip");
            string pluginZip = Path.Combine(root, "js/plugins.js.zip");
            Zip(dataZip, "data/Actors.json", Actors);
            Zip(pluginZip, "plugins.js", Plugins);
            Write(root, "js/plugins.js", "modified plugin list");
            string actors = Write(root, "data/Actors.json", "modified actors");
            using (File.Open(actors, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Fails(() => Restore(root, GameFeature.Translation), "1 个文件");
            Check(Read(root, "js/plugins.js") == Plugins && File.Exists(pluginZip) && File.Exists(dataZip), "Partial legacy recovery lost progress or backups");
            Check(Restore(root, GameFeature.Translation).Complete && File.ReadAllText(actors) == Actors, "Retry did not finish the legacy restore");
        }

        private static void DamagedLegacy(string root)
        {
            string archive = Path.Combine(root, "js/main.js.zip");
            Zip(archive, "main.js", "some backup content");
            // Damage the central-directory checksum while leaving the ZIP readable.
            byte[] bytes = File.ReadAllBytes(archive);
            int central = BitConverter.ToInt32(bytes, bytes.Length - 6);
            bytes[central + 16] ^= 1;
            File.WriteAllBytes(archive, bytes);
            Fails(() => Restore(root, GameFeature.Cheat), "校验失败");
            Check(File.Exists(archive) && Read(root, "js/main.js") == "original main", "Damaged legacy archive consumed");
        }

        private static void DamagedSnapshot(string root)
        {
            Write(root, GameBackupLayout.Dictionary, "dictionary");
            var tx = new GameFileTransaction(root, GameFeature.Plugin);
            tx.Apply(TwoFiles());
            string archive = Path.Combine(root, "js/plugins.js.zip");
            File.Delete(archive);
            Zip(archive, "plugins.js", "incorrect original");
            Fails(() => tx.Restore(), "SHA-256");
            Check(File.Exists(archive) && Read(root, GameBackupLayout.Plugins) == "updated list" &&
                Read(root, GameBackupLayout.Dictionary) == "updated dictionary", "Restore wrote before validation");
        }

        private static void DelayedDirectoryCleanup(string root)
        {
            string scratch = Path.Combine(root, "temporary");
            foreach (var share in new[] { FileShare.Read, FileShare.ReadWrite | FileShare.Delete })
            {
                string path = Write(scratch, "staged.txt", "temporary");
                using (var handle = File.Open(path, FileMode.Open, FileAccess.Read, share))
                {
                    var close = Task.Run(() => { System.Threading.Thread.Sleep(120); handle.Dispose(); });
                    try { GameFileTransaction.RemoveWorkspace(scratch); }
                    finally { close.GetAwaiter().GetResult(); }
                }
                Check(!Directory.Exists(scratch), "A temporary directory remained after the last handle closed");
            }
        }

        private static void ConcurrentWrite(string root)
        {
            var tx = new GameFileTransaction(root, GameFeature.Plugin);
            bool attempted = false;
            tx.Apply(TwoFiles(), p =>
            {
                if (attempted) return;
                attempted = true;
                Task.Run(() => Fails(() => new GameFileTransaction(root, GameFeature.Cheat).Restore(), "正在使用")).GetAwaiter().GetResult();
                Task.Run(() => Fails(() => CheatMovementSpeed.Set(root, RPGMakerVersion.MZ, 5), "正在使用")).GetAwaiter().GetResult();
            });
            Check(attempted && tx.Restore().Complete, "Concurrent operation interfered with active game");
        }
    }
}

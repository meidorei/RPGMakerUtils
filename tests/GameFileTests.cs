using RPGMakerUtils.Models;
using RPGMakerUtils.Resources;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace RPGMakerUtils.Tests
{
    // Build RPGMakerUtils.Tests.csproj and run the resulting executable on Windows.
    internal static partial class GameFileTests
    {
        private const string Plugins = "// generated\r\nvar $plugins =\r\n[\r\n{\"name\":\"Shop\",\"description\":\"label ] [\",\"parameters\":{}}\r\n];\r\n// suffix";
        private const string Actors = "[null,{\"id\":1,\"name\":\"Hero\"}]";
        private const string Css = "@font-face { font-family: GameFont; src: url(\"old.ttf\"); }";
        private static int count;

        [STAThread]
        private static int Main()
        {
            try
            {
                foreach (var engine in new[] { RPGMakerVersion.MV, RPGMakerVersion.MZ })
                {
                    Run(engine + " translation", engine, Translation);
                    Run(engine + " plugin", engine, Plugin);
                    Run(engine + " cheat", engine, g => Cheat(g, engine));
                    Run(engine + " movement speed", engine, g => MovementSpeed(g, engine));
                    Run(engine + " old ZIP", engine, LegacyRoundTrip);
                }
                Run("existing and new fonts", RPGMakerVersion.MV, Font);
                Run("locked input and invalid JSON", RPGMakerVersion.MZ, FailedPreparation);
                Run("automatic rollback", RPGMakerVersion.MV, g => InterruptedWrite(g, false));
                Run("rollback retry", RPGMakerVersion.MZ, g => InterruptedWrite(g, true));
                Run("empty and incomplete legacy backups", RPGMakerVersion.MV, PartialLegacy);
                Run("edited added file and recovery metadata", RPGMakerVersion.MZ, EditedAddition);
                Run("locked legacy restore", RPGMakerVersion.MV, LockedLegacyRestore);
                Run("legacy checksum", RPGMakerVersion.MZ, DamagedLegacy);
                Run("new backup checksum", RPGMakerVersion.MV, DamagedSnapshot);
                Run("delayed directory cleanup", RPGMakerVersion.MV, DelayedDirectoryCleanup);
                Run("shared operation lock", RPGMakerVersion.MZ, ConcurrentWrite);
                Run("window and drag/drop", RPGMakerVersion.MV, WindowGate);
                Console.WriteLine("Passed {0} scenarios.", count);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }

        private static void Run(string name, RPGMakerVersion version, Action<string> test)
        {
            string game = Path.Combine(Path.GetTempPath(), "RPGMakerUtils-test-" + Guid.NewGuid().ToString("N"));
            string root = version == RPGMakerVersion.MV ? Path.Combine(game, "www") : game;
            try
            {
                Write(root, "data/Actors.json", Actors);
                Write(root, "js/plugins.js", Plugins);
                Write(root, "js/main.js", "original main");
                test(root);
            }
            finally { GameFileTransaction.RemoveWorkspace(game); }
            Console.WriteLine("PASS " + name);
            count++;
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static IOException Fails(Action operation, string expected)
        {
            try { operation(); }
            catch (IOException ex) { Check(ex.Message.Contains(expected), ex.ToString()); return ex; }
            throw new Exception("Expected an error mentioning " + expected);
        }

        private static string Write(string root, string relative, string text)
        {
            string path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            return path;
        }

        private static string Read(string root, string name) => File.ReadAllText(Path.Combine(root, name));
        private static GameOperationResult Restore(string root, GameFeature feature) => new GameFileTransaction(root, feature).Restore();

        private static void Translation(string root)
        {
            string dict = Write(root, "dict.json", "{\"Hero\":\"Knight\"}");
            string keep = Write(root, "data/sub/keep.txt", "original");
            var original = File.ReadAllBytes(Path.Combine(root, "js/plugins.js"));
            GameModifications.Translate(root, dict, true, new[] { "Actors.json" });
            Check(Read(root, "data/Actors.json").Contains("Knight"), "Translation missing");
            Check(Read(root, "js/plugins.js").EndsWith(";\r\n// suffix"), "Plugin suffix lost");
            Check(!GameFileTransaction.Available(root, GameFeature.Plugin, false), "Overlapping translation allowed");
            using (var zip = ZipFile.OpenRead(Path.Combine(root, "data.zip")))
                Check(zip.Entries.Any(e => e.FullName.Replace('\\', '/') == "data/sub/keep.txt"), "Legacy data.zip layout lost");
            File.WriteAllText(keep, "player edit");
            Check(Restore(root, GameFeature.Translation).Complete, "Translation restore failed");
            Check(Read(root, "data/Actors.json") == Actors && File.ReadAllBytes(Path.Combine(root, "js/plugins.js")).SequenceEqual(original), "Originals differ");
            Check(File.ReadAllText(keep) == "player edit", "Unrelated edit lost");
            Check(!File.Exists(Path.Combine(root, "data.zip")), "Completed backup left behind");
        }

        private static void Plugin(string root)
        {
            const string dictionary = "{\r\n// local dictionary\r\n\"Hero\":\"Knight\"\r\n}";
            const string header = "// Example: var $plugins = [];\r\n/* old var $plugins = []; */ ";
            string original = header + Plugins.Substring(Plugins.IndexOf("var", StringComparison.Ordinal));
            Write(root, GameBackupLayout.Plugins, original);
            string dict = Write(root, GameBackupLayout.Dictionary, dictionary);
            Write(root, GameBackupLayout.Script, "original script");
            GameModifications.InstallPlugin(root, dict, PluginVersions.ComprehensiveTranslation);
            Check(Read(root, GameBackupLayout.Script).Contains("window.TranslationManager"), "Embedded plugin missing");
            Check(Read(root, GameBackupLayout.Plugins).IndexOf("JtJsonTranslationManager", StringComparison.Ordinal) <
                  Read(root, GameBackupLayout.Plugins).IndexOf("Shop", StringComparison.Ordinal), "Plugin order wrong");
            Check(Read(root, GameBackupLayout.Plugins).StartsWith(header, StringComparison.Ordinal), "An example in a header was modified");
            Check(Restore(root, GameFeature.Plugin).Complete, "Plugin restore failed");
            Check(File.ReadAllText(dict) == dictionary && Read(root, GameBackupLayout.Script) == "original script", "Colliding originals lost");
            Check(Read(root, GameBackupLayout.Plugins) == original, "Plugin list changed");
        }

        private static void Font(string root)
        {
            Write(root, GameBackupLayout.Css, Css);
            string source = Write(root, "system/font.ttf", "system font");
            string target = Write(root, "Fonts/font.ttf", "game font");
            GameModifications.EditFont(root, source);
            Check(File.ReadAllText(target) == "system font" && Read(root, GameBackupLayout.Css).Contains("font.ttf"), "Font not applied");
            Restore(root, GameFeature.Font);
            Check(File.ReadAllText(target) == "game font" && Read(root, GameBackupLayout.Css) == Css, "Font originals lost");
            File.Delete(target);
            var attributes = File.GetAttributes(source);
            File.SetAttributes(source, attributes | FileAttributes.ReadOnly);
            try { GameModifications.EditFont(root, source); }
            finally { File.SetAttributes(source, attributes); }
            Restore(root, GameFeature.Font);
            Check(!File.Exists(target), "Added font remains");
        }

        private static void Cheat(string root, RPGMakerVersion version)
        {
            Write(root, "cheat/CheatModal.js", "user script");
            Write(root, "cheat-version-description.json", "user version");
            string settings = Write(root, version == RPGMakerVersion.MV ? "cheat-settings/user.json" : "www/cheat-settings/user.json", "user config");
            GameModifications.AddCheat(root, version);
            Check(Read(root, "js/main.js") != "original main", "Engine main not installed");
            Write(root, "cheat/user.txt", "new user file");
            Restore(root, GameFeature.Cheat);
            Check(Read(root, "js/main.js") == "original main" && Read(root, "cheat/CheatModal.js") == "user script", "Cheat originals lost");
            Check(Read(root, "cheat-version-description.json") == "user version" && File.ReadAllText(settings) == "user config", "User assets lost");
            Check(Read(root, "cheat/user.txt") == "new user file" && !File.Exists(Path.Combine(root, "cheat/components/AlertSnackbar.js")), "Incorrect cheat cleanup");
        }
    }
}

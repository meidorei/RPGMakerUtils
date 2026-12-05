using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace RPGMakerUtils.Resources
{
    internal enum GameFeature { Translation, Plugin, Font, Cheat }

    internal sealed class GameBackupLayout
    {
        internal const string Plugins = "js/plugins.js";
        internal const string Main = "js/main.js";
        internal const string Css = "Fonts/gamefont.css";
        internal const string Script = "js/plugins/JtJsonTranslationManager.js";
        internal const string Dictionary = "translations.json";
        internal const string Extras = "originals.zip";
        internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

        internal readonly GameFeature Feature;
        internal readonly string Root;
        internal string Storage => Resolve(".rpgmakerutils");
        internal string Operation => Resolve(".rpgmakerutils/" + Feature);
        internal string Primary => Feature == GameFeature.Cheat ? Main : Feature == GameFeature.Font ? Css : Plugins;

        internal GameBackupLayout(string root, GameFeature feature)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                throw new DirectoryNotFoundException("找不到游戏资源目录：" + root);
            Root = Path.GetFullPath(root);
            Feature = feature;
        }

        internal bool HasBackup()
        {
            if (Directory.Exists(Operation)) return true;
            if (OtherTranslationHasManifest()) return false;
            if (Feature == GameFeature.Translation) return File.Exists(Resolve("data.zip"));
            if (Feature == GameFeature.Plugin && File.Exists(Resolve("data.zip"))) return false;
            return File.Exists(Resolve(Primary + ".zip"));
        }

        internal bool CanApply()
        {
            return !Directory.Exists(Operation) && !OtherTranslationHasManifest()
                && !File.Exists(Resolve(Primary + ".zip"))
                && (!(Feature == GameFeature.Translation || Feature == GameFeature.Plugin) || !File.Exists(Resolve("data.zip")));
        }

        private bool OtherTranslationHasManifest()
        {
            if (Feature != GameFeature.Translation && Feature != GameFeature.Plugin) return false;
            var other = Feature == GameFeature.Translation ? GameFeature.Plugin : GameFeature.Translation;
            return Directory.Exists(Resolve(".rpgmakerutils/" + other));
        }

        internal IEnumerable<string> PrimaryArchives()
        {
            if (Feature == GameFeature.Translation) yield return "data.zip";
            yield return Primary + ".zip";
        }

        internal string ArchiveFor(string file)
        {
            if (Names.Equals(file, Primary)) return Primary + ".zip";
            if (Feature == GameFeature.Translation && StartsWith(file, "data/")) return "data.zip";
            return Extras;
        }

        internal string EntryFor(string file)
        {
            return Names.Equals(file, Primary) ? Path.GetFileName(file) : file;
        }

        internal void ValidateFile(string file, bool target)
        {
            if (Names.Equals(file, Primary)) return;
            bool allowed;
            switch (Feature)
            {
                case GameFeature.Translation:
                    allowed = StartsWith(file, "data/") && (!target ||
                        (file.LastIndexOf('/') == 4 && file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)));
                    break;
                case GameFeature.Plugin:
                    allowed = Names.Equals(file, Script) || Names.Equals(file, Dictionary);
                    break;
                case GameFeature.Font:
                    allowed = StartsWith(file, "Fonts/") && file.LastIndexOf('/') == 5 && !Names.Equals(file, Css + ".zip");
                    break;
                case GameFeature.Cheat:
                    allowed = StartsWith(file, "cheat/") || Names.Equals(file, "cheat-version-description.json");
                    break;
                default: allowed = false; break;
            }
            if (!allowed) throw new InvalidDataException("文件不属于当前操作：" + file);
        }

        internal static string Relative(string path)
        {
            if (string.IsNullOrEmpty(path)) throw new InvalidDataException("缺少相对文件路径。");
            string name = path.Replace('\\', '/');
            foreach (var part in name.Split('/'))
            {
                if (string.IsNullOrWhiteSpace(part) || part == "." || part == ".." ||
                    part.EndsWith(".") || part.EndsWith(" ") || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new InvalidDataException("无效的相对路径：" + path);
            }
            return name;
        }

        internal string Resolve(string path)
        {
            return Under(Root, path);
        }

        internal static string Under(string directory, string path)
        {
            string result = directory;
            foreach (var part in Relative(path).Split('/'))
            {
                result = Path.Combine(result, part);
                var attributes = Attributes(result);
                if (attributes.HasValue && (attributes.Value & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("游戏目录中包含重解析点：" + result);
            }
            return result;
        }

        internal IEnumerable<string> DataFiles(string folder = "data")
        {
            foreach (var entry in Directory.GetFileSystemEntries(Resolve(folder)))
            {
                string relative = folder + "/" + Path.GetFileName(entry);
                var attributes = File.GetAttributes(Resolve(relative));
                if ((attributes & FileAttributes.Directory) == 0) yield return relative;
                else foreach (var child in DataFiles(relative)) yield return child;
            }
        }

        internal static FileAttributes? Attributes(string path)
        {
            try { return File.GetAttributes(path); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        internal static string Digest(Stream stream)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        internal static string Digest(string path)
        {
            using (var stream = File.OpenRead(path)) return Digest(stream);
        }

        internal static bool StartsWith(string text, string prefix)
        {
            return text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
    }
}

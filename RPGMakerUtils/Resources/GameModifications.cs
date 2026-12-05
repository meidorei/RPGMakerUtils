using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RPGMakerUtils.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;

namespace RPGMakerUtils.Resources
{
    internal static class GameModifications
    {
        private const string PluginName = "JtJsonTranslationManager";

        // Ignore declarations quoted in strings or shown as examples in generated headers.
        private static readonly Regex PluginDeclarations = new Regex(
            @"//[^\r\n]*|/\*[\s\S]*?\*/" +
            @"|""(?:\\[\s\S]|[^""\\])*""|'(?:\\[\s\S]|[^'\\])*'|`(?:\\[\s\S]|[^`\\])*`" +
            @"|(?<declaration>\bvar\s+\$plugins\s*=\s*)(?=\[)");

        internal static GameOperationResult Translate(string root, string dictionary, bool wide,
            IEnumerable<string> dataFiles, Action<string> applied = null)
        {
            RPGMakerMVZTranslator translator;
            try { translator = new RPGMakerMVZTranslator(dictionary) { UnsafeMode = wide }; }
            catch (Exception ex) { throw new IOException("读取翻译词典 " + dictionary + " 失败：" + ex.Message, ex); }
            var changes = new List<GameFileChange>();
            var layout = new GameBackupLayout(root, GameFeature.Translation);
            foreach (string name in dataFiles)
            {
                string relative = "data/" + name;
                changes.Add(new GameFileChange(relative, temp =>
                    File.WriteAllText(temp, translator.TranslateGameData(layout.Resolve(relative)))));
            }
            changes.Add(new GameFileChange(GameBackupLayout.Plugins, temp =>
                File.WriteAllText(temp, RewritePlugins(layout, translator.TranslatePluginParameters))));
            return new GameFileTransaction(root, GameFeature.Translation).Apply(changes, applied);
        }

        internal static GameOperationResult InstallPlugin(string root, string dictionary, string version)
        {
            var layout = new GameBackupLayout(root, GameFeature.Plugin);
            return new GameFileTransaction(root, GameFeature.Plugin).Apply(new[]
            {
                new GameFileChange(GameBackupLayout.Plugins, temp =>
                    File.WriteAllText(temp, RewritePlugins(layout, plugins =>
                    {
                        if (plugins.OfType<JObject>().Any(p => (string)p["name"] == PluginName))
                            throw new InvalidDataException("翻译插件已注册。");
                        plugins.Insert(0, new JObject
                        {
                            ["name"] = PluginName, ["status"] = true,
                            ["description"] = "Loads translations.json and applies it to game text.", ["parameters"] = new JObject()
                        });
                    }))),
                new GameFileChange(GameBackupLayout.Script, temp =>
                {
                    using (var source = Resource(version))
                    using (var output = File.Create(temp)) source.CopyTo(output);
                }),
                new GameFileChange(GameBackupLayout.Dictionary, temp =>
                {
                    var dict = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(dictionary));
                    if (dict == null) throw new InvalidDataException("翻译词典为空：" + dictionary);
                    SplitDictionary(dict, RegexUtils.PersonNameRegex, 0);
                    SplitDictionary(dict, RegexUtils.EscapeRegex, 0);
                    SplitDictionary(dict, RegexUtils.LineBreakRegex, 3);
                    File.WriteAllText(temp, JsonConvert.SerializeObject(dict, Formatting.Indented));
                })
            });
        }

        private static void SplitDictionary(Dictionary<string, string> dict, Regex regex, int minLength)
        {
            foreach (var key in dict.Keys.ToArray())
            {
                string value = dict[key];
                if (value == null) throw new InvalidDataException("翻译词典包含空值：" + key);
                if (!regex.IsMatch(key) || !regex.IsMatch(value)) continue;
                string[] keys = regex.Split(key), values = regex.Split(value);
                if (keys.Length <= 1 || keys.Length != values.Length) continue;
                for (int i = 0; i < keys.Length; i++)
                    if (!string.IsNullOrWhiteSpace(keys[i]) && !string.IsNullOrWhiteSpace(values[i]) && keys[i].Length >= minLength)
                        dict[keys[i]] = values[i];
            }
        }

        private static string RewritePlugins(GameBackupLayout layout, Action<JArray> edit)
        {
            string source = File.ReadAllText(layout.Resolve(GameBackupLayout.Plugins));
            var declaration = PluginDeclarations.Matches(source).Cast<Match>()
                .FirstOrDefault(match => match.Groups["declaration"].Success);
            if (declaration == null) throw new InvalidDataException("没有找到插件列表 var $plugins。");
            int start = declaration.Index + declaration.Length;
            using (var reader = new JsonTextReader(new StringReader(source.Substring(start))) { DateParseHandling = DateParseHandling.None })
            {
                var plugins = JArray.Load(reader);
                // The reader stops at the closing bracket even when a parameter contains brackets.
                int lineStart = start;
                for (int line = 1; line < reader.LineNumber; line++)
                {
                    while (source[lineStart] != '\n' && source[lineStart] != '\r') lineStart++;
                    if (source[lineStart++] == '\r' && lineStart < source.Length && source[lineStart] == '\n') lineStart++;
                }
                int end = lineStart + reader.LinePosition;
                edit(plugins);
                return source.Substring(0, start) + plugins.ToString(Formatting.None) + source.Substring(end);
            }
        }

        internal static GameOperationResult EditFont(string root, string fontFile)
        {
            string name = Path.GetFileName(fontFile);
            var layout = new GameBackupLayout(root, GameFeature.Font);
            return new GameFileTransaction(root, GameFeature.Font).Apply(new[]
            {
                new GameFileChange("Fonts/" + name, temp =>
                {
                    using (var font = File.OpenRead(fontFile))
                    using (var output = File.Create(temp)) font.CopyTo(output);
                }),
                new GameFileChange(GameBackupLayout.Css, temp =>
                {
                    string css = File.ReadAllText(layout.Resolve(GameBackupLayout.Css));
                    var pattern = new Regex(@"(@font-face\s*\{[^}]*?\bsrc\s*:\s*url\(\s*)(?:""[^""]*""|'[^']*'|[^)]*?)(\s*\))",
                        RegexOptions.IgnoreCase | RegexOptions.Singleline);
                    if (!pattern.IsMatch(css)) throw new InvalidDataException("没有找到 @font-face 的字体地址。");
                    File.WriteAllText(temp, pattern.Replace(css, m => m.Groups[1].Value + "\"" + name + "\"" + m.Groups[2].Value));
                })
            });
        }

        internal static GameOperationResult AddCheat(string root, RPGMakerVersion version)
        {
            if (version != RPGMakerVersion.MV && version != RPGMakerVersion.MZ) throw new InvalidDataException("不支持此游戏版本。");
            using (var source = Resource(version == RPGMakerVersion.MV ? "rpg_mv_cheat.zip" : "rpg_mz_cheat.zip"))
            using (var zip = new ZipArchive(source, ZipArchiveMode.Read))
            {
                var changes = new List<GameFileChange>();
                foreach (var entry in zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)))
                {
                    changes.Add(new GameFileChange(entry.FullName, temp =>
                    {
                        using (var input = entry.Open())
                        using (var output = File.Create(temp)) input.CopyTo(output);
                    }));
                }
                return new GameFileTransaction(root, GameFeature.Cheat).Apply(changes);
            }
        }

        private static Stream Resource(string name)
        {
            var stream = typeof(GameModifications).Assembly.GetManifestResourceStream("RPGMakerUtils.Resources." + name);
            if (stream == null) throw new FileNotFoundException("找不到内嵌资源：" + name);
            return stream;
        }
    }
}

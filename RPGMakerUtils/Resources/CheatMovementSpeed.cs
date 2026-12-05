using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RPGMakerUtils.Models;
using System;
using System.IO;
using System.Text;

namespace RPGMakerUtils.Resources
{
    internal sealed class CheatMovementSpeed
    {
        internal const double SuggestedSpeed = 5;
        private readonly string path;
        private readonly string originalHash;
        private readonly JObject document;
        private readonly JObject data;

        internal double? Speed => (double?)data["speed"];
        internal bool IsFixed => (bool?)data["fixed"] ?? false;

        private CheatMovementSpeed(string path)
        {
            this.path = path;
            document = new JObject();
            data = new JObject();
            if (!GameBackupLayout.Attributes(path).HasValue) return;

            using (var stream = File.OpenRead(path))
            {
                originalHash = GameBackupLayout.Digest(stream);
                stream.Position = 0;
                using (var reader = new StreamReader(stream, new UTF8Encoding(false, true)))
                    document = ReadObject(reader.ReadToEnd());
            }

            // KeyValueStorage stores SpeedCheat's JSON as a string in its outer "data" field.
            var payload = document["data"];
            if (payload == null || payload.Type == JTokenType.Null) return;
            if (payload.Type != JTokenType.String) throw new InvalidDataException("data 字段应为 JSON 字符串。");
            if (string.IsNullOrEmpty((string)payload)) return;
            data = ReadObject((string)payload);
            var speed = data["speed"];
            var fixedValue = data["fixed"];
            if (fixedValue != null && fixedValue.Type != JTokenType.Boolean)
                throw new InvalidDataException("fixed 字段应为布尔值。");
            if (speed == null && IsFixed) throw new InvalidDataException("固定移速缺少 speed 字段。");
            if (speed != null && (speed.Type != JTokenType.Integer && speed.Type != JTokenType.Float
                || double.IsNaN((double)speed) || double.IsInfinity((double)speed)))
                throw new InvalidDataException("speed 字段应为有效数值。");
        }

        private static JObject ReadObject(string json)
        {
            using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None })
            {
                var result = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if (reader.Read()) throw new InvalidDataException("JSON 对象后含有多余内容。");
                return result;
            }
        }

        internal static CheatMovementSpeed Load(string root, RPGMakerVersion version)
        {
            if (version != RPGMakerVersion.MV && version != RPGMakerVersion.MZ) return null;
            var layout = new GameBackupLayout(root, GameFeature.Cheat);
            string main = layout.Resolve(GameBackupLayout.Main);
            if (!File.Exists(layout.Resolve("cheat/js/CheatHelper.js")) || !File.Exists(layout.Resolve("cheat/init/import.js"))
                || !File.Exists(main) || !File.ReadAllText(main).Contains("cheat/init/import.js")) return null;

            // Both NW.js bundles use ./www/cheat-settings relative to the game executable.
            string relative = version == RPGMakerVersion.MV ? "cheat-settings/speed.json" : "www/cheat-settings/speed.json";
            string path = layout.Resolve(relative);
            try { return new CheatMovementSpeed(path); }
            catch (Exception ex) when (ex is JsonException || ex is InvalidDataException || ex is DecoderFallbackException)
            {
                throw new IOException("无法读取移速设置 " + path + "。" + ex.Message, ex);
            }
        }

        internal static CheatMovementSpeed Set(string root, RPGMakerVersion version, double? speed)
        {
            if (speed.HasValue && !(speed >= 1 && speed <= 10 && speed % 0.5 == 0))
                throw new ArgumentOutOfRangeException(nameof(speed), "移速范围为 1 到 10，每档间隔 0.5。");

            return GameFileTransaction.WithGameLock(root, () =>
            {
                var current = Load(root, version);
                if (current == null) throw new IOException("请先为当前游戏安装内置作弊菜单。");
                if (current.IsFixed == speed.HasValue && (!speed.HasValue || current.Speed == speed)) return current;

                if (speed.HasValue) current.data["speed"] = speed.Value;
                current.data["fixed"] = speed.HasValue;
                current.document["data"] = current.data.ToString(Formatting.None);
                current.Write();
                return current;
            });
        }

        private void Write()
        {
            string folder = Path.GetDirectoryName(path);
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, Path.GetRandomFileName());
            var staged = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (staged)
                using (var writer = new StreamWriter(staged, new UTF8Encoding(false)))
                    writer.Write(document.ToString(Formatting.None));
                if (originalHash == null)
                {
                    File.Move(temp, path);
                    return;
                }

                using (var original = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                {
                    if (GameBackupLayout.Digest(original) != originalHash)
                        throw new IOException("游戏已更新移速设置，请重试。");
                    File.Replace(temp, path, null);
                }
            }
            finally { File.Delete(temp); }
        }
    }
}

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RPGMakerUtils.Models;
using RPGMakerUtils.Resources;
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace RPGMakerUtils.Tests
{
    internal static partial class GameFileTests
    {
        private static void MovementSpeed(string root, RPGMakerVersion engine)
        {
            string relative = engine == RPGMakerVersion.MV ? "cheat-settings/speed.json" : "www/cheat-settings/speed.json";
            string path = Path.GetFullPath(Path.Combine(root, relative));
            Fails(() => CheatMovementSpeed.Set(root, engine, 5), "安装");
            Check(!Directory.Exists(Path.GetDirectoryName(path)), "Speed settings created without a menu");

            GameModifications.AddCheat(root, engine);
            CheatMovementSpeed.Set(root, engine, null);
            Check(!File.Exists(path), "Releasing the default speed wrote a file");
            string other = Write(root, engine == RPGMakerVersion.MV ? "www/cheat-settings/speed.json" : "cheat-settings/speed.json", "untouched");

            CheatMovementSpeed.Set(root, engine, 5);
            byte[] bytes = File.ReadAllBytes(path);
            Check(!bytes.Take(3).SequenceEqual(Encoding.UTF8.GetPreamble()), "NW.js cannot JSON.parse a BOM");
            var outer = JObject.Parse(new UTF8Encoding(false, true).GetString(bytes));
            Check(outer["data"].Type == JTokenType.String, "Plugin expects a string in data");
            var inner = JObject.Parse((string)outer["data"]);
            Check((double)inner["speed"] == 5 && (bool)inner["fixed"], "Wrong initial speed or fixed flag");

            const string timestamp = "2026-01-01T00:00:00.000+02:00";
            outer["other"] = "另一项设置";
            inner["extra"] = timestamp;
            outer["data"] = inner.ToString(Formatting.None);
            File.WriteAllText(path, outer.ToString(Formatting.None));
            foreach (double value in new[] { 1, 10, 6.5 })
            {
                CheatMovementSpeed.Set(root, engine, value);
                var stored = CheatMovementSpeed.Load(root, engine);
                Check(stored.IsFixed && stored.Speed == value, "Speed did not persist");
            }
            foreach (double invalid in new[] { 0, 10.5, 4.25, double.NaN })
            {
                try { CheatMovementSpeed.Set(root, engine, invalid); }
                catch (ArgumentOutOfRangeException) { continue; }
                throw new Exception("Unsupported speed accepted");
            }
            byte[] previous = File.ReadAllBytes(path);
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                Fails(() => CheatMovementSpeed.Set(root, engine, 7), "");
            Check(File.ReadAllBytes(path).SequenceEqual(previous), "Locked settings changed");

            CheatMovementSpeed.Set(root, engine, null);
            outer = JObject.Parse(File.ReadAllText(path));
            string payload = (string)outer["data"];
            inner = JObject.Parse(payload);
            Check((double)inner["speed"] == 6.5 && !(bool)inner["fixed"], "Releasing fixed speed changed the selected level");
            Check((string)outer["other"] == "另一项设置" && payload.Contains(timestamp), "Unrelated settings lost");
            Check(File.ReadAllText(other) == "untouched", "Changed settings in the wrong engine directory");

            string released = File.ReadAllText(path);
            foreach (string invalid in new[] { "{", "{\"data\":\"{\"}", "{\"data\":\"{\\\"fixed\\\":true}\"}" })
            {
                File.WriteAllText(path, invalid);
                Fails(() => CheatMovementSpeed.Set(root, engine, 5), path);
                Check(File.ReadAllText(path) == invalid, "Malformed settings overwritten");
            }
            File.WriteAllText(path, released);
            Check(Restore(root, GameFeature.Cheat).Complete, "Menu rollback failed with speed settings");
            Write(root, "cheat/js/CheatHelper.js", "leftover helper");
            Write(root, "cheat/init/import.js", "leftover loader");
            Check(CheatMovementSpeed.Load(root, engine) == null && File.ReadAllText(path) == released,
                "Restored game still appears to have active speed control or lost its preferences");
        }
    }
}

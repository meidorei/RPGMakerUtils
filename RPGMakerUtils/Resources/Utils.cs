using Newtonsoft.Json;
using RPGMakerUtils.Models;
using System.Collections.Generic;
using System.IO;

namespace RPGMakerUtils.Resources
{
    internal class Utils
    {
        public static RPGMakerVersion GetGameVersion(string gamePath)
        {
            if (string.IsNullOrWhiteSpace(gamePath))
                return RPGMakerVersion.Unknown;
            if (Directory.Exists(Path.Combine(gamePath, "www", "js")))
                return RPGMakerVersion.MV;
            if (Directory.Exists(Path.Combine(gamePath, "js")))
                return RPGMakerVersion.MZ;
            return RPGMakerVersion.Unknown;
        }

        public static bool IsJsonDictionary(string json)
        {
            try
            {
                var doc = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
                if (doc == null)
                    return false;
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}

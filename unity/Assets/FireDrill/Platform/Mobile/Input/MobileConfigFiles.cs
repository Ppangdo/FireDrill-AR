using System;
using System.IO;
using FireDrill.Core;
using FireDrill.Runtime;
using UnityEngine;
using UnityEngine.Networking;

namespace FireDrill.Platform.Mobile.Input
{
    /// <summary>Reads the phone settings (mobile_lens.json, mobile_input.json) from the same directory as the other
    /// config files (ConfigSet.DefaultDirectory). On Android StreamingAssets lives inside the APK, so it is read through
    /// UnityWebRequest. A field-tuned copy saved under persistentDataPath wins over the packaged file.</summary>
    public static class MobileConfigFiles
    {
        public const string LensFile = "mobile_lens.json";
        public const string InputFile = "mobile_input.json";

        public static string OverridePath(string file) => Path.Combine(Application.persistentDataPath, file);

        public static MobileLensConfig LoadLens(string directory = null, bool allowOverride = true) =>
            Load<MobileLensConfig>(LensFile, directory, allowOverride);

        public static MobileInputConfig LoadInput(string directory = null) => Load<MobileInputConfig>(InputFile, directory, false);

        public static T Load<T>(string file, string directory, bool allowOverride)
        {
            string text = null;
            var over = OverridePath(file);
            if (allowOverride && File.Exists(over))
            {
                try { return FireDrillJson.Deserialize<T>(File.ReadAllText(over)); }
                catch (Exception e) { Debug.LogWarning($"[Mobile] ignoring saved {over}: {e.Message}"); }
            }
            var path = Path.Combine(directory ?? ConfigSet.DefaultDirectory, file);
            try
            {
                text = ReadText(path);
                return FireDrillJson.Deserialize<T>(text);
            }
            catch (ConfigException) { throw; }
            catch (Exception e) { throw new ConfigException(file, e.Message); }
        }

        /// <summary>Saves a tuned copy (lens calibration). Returns the path written.</summary>
        public static string SaveOverride(string file, object value)
        {
            var path = OverridePath(file);
            File.WriteAllText(path, FireDrillJson.Serialize(value, true));
            return path;
        }

        public static void DeleteOverride(string file)
        {
            var path = OverridePath(file);
            if (File.Exists(path)) File.Delete(path);
        }

        private static string ReadText(string path)
        {
            if (!path.Contains("://")) // plain file (editor, standalone)
            {
                if (!File.Exists(path)) throw new ConfigException(Path.GetFileName(path), "file not found: " + path);
                return File.ReadAllText(path);
            }
            using (var req = UnityWebRequest.Get(path)) // jar:file:// inside the APK
            {
                var op = req.SendWebRequest();
                while (!op.isDone) { }
                if (req.result != UnityWebRequest.Result.Success)
                    throw new ConfigException(Path.GetFileName(path), $"cannot read {path}: {req.error}");
                return req.downloadHandler.text;
            }
        }
    }
}

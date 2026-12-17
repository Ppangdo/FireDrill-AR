using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace FireDrill.Runtime
{
    /// <summary>Android keeps StreamingAssets inside the APK, where System.IO cannot read. The mobile build writes
    /// <see cref="IndexFile"/> next to the config files; at start-up they are copied to persistentDataPath, which
    /// ConfigSet then reads like any folder. Every launch copies again: the APK is the source of truth.</summary>
    public static class PackedConfig
    {
        public const string IndexFile = "files.txt";

        public static bool NeedsUnpack => !Application.isEditor && Application.platform == RuntimePlatform.Android;

        /// <summary>Copies the packed config set and returns the folder to load from.</summary>
        public static string Unpack()
        {
            var source = ConfigSet.DefaultDirectory;
            var target = Path.Combine(Application.persistentDataPath, "config");
            Directory.CreateDirectory(target);
            foreach (var line in Read(source + "/" + IndexFile).Split('\n'))
            {
                var name = line.Trim();
                if (name.Length == 0) continue;
                if (name != Path.GetFileName(name)) throw new ConfigException(IndexFile, "bad entry " + name);
                File.WriteAllText(Path.Combine(target, name), Read(source + "/" + name));
            }
            return target;
        }

        private static string Read(string url)
        {
            using (var req = UnityWebRequest.Get(url))
            {
                var op = req.SendWebRequest();
                while (!op.isDone) { } // jar:file:// reads are local and short
                if (req.result != UnityWebRequest.Result.Success)
                    throw new ConfigException(Path.GetFileName(url), $"cannot read packed config {url}: {req.error}");
                return req.downloadHandler.text;
            }
        }
    }
}

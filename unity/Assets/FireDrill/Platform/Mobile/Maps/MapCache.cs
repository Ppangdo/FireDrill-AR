using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FireDrill.Core;
using Newtonsoft.Json;

namespace FireDrill.Platform.Mobile.Maps
{
    public sealed class CachedMap
    {
        public string FloorMapId { get; set; }
        public int Version { get; set; }
        public string Name { get; set; }
        public string CachedAt { get; set; }
    }

    public sealed class MapChoice
    {
        public string FloorMapId { get; set; }
        public int Version { get; set; }
        public string ScenarioId { get; set; }
    }

    /// <summary>
    /// Downloaded map versions on the phone (L4 4.9, 5.1), under persistentDataPath/maps:
    ///   index.json                                  last choice, names
    ///   {floor_map_id}/v{version}/bundle.json       I4 answer as sent
    ///   {floor_map_id}/v{version}/files/{name}      A/B guide photos
    /// A version is written to a temporary folder and renamed, so a folder with a bundle.json is always complete. The
    /// folders are the truth: index.json is rebuilt from them when it is missing or damaged. Main thread only.
    /// </summary>
    public sealed class MapCache
    {
        sealed class Index
        {
            public int SchemaVersion { get; set; } = 1;
            public MapChoice Last { get; set; }
            public List<CachedMap> Entries { get; set; } = new List<CachedMap>();
        }

        const string TempPrefix = ".tmp-";
        readonly string _root;
        readonly int _keepVersions;
        Index _index;

        public MapCache(string root, int keepVersions)
        {
            _root = root;
            _keepVersions = Math.Max(1, keepVersions);
            Directory.CreateDirectory(root);
            foreach (var left in Directory.GetDirectories(root, TempPrefix + "*")) TryDelete(left); // an interrupted write
            Load();
        }

        /// <summary>By name, newest version first.</summary>
        public IReadOnlyList<CachedMap> Entries => _index.Entries;
        /// <summary>The map chosen last, or null when it is not cached any more.</summary>
        public MapChoice Last => _index.Last;

        public bool Has(string floorMapId, int version) => File.Exists(BundlePath(floorMapId, version));
        public string ReadBundle(string floorMapId, int version) => File.ReadAllText(BundlePath(floorMapId, version));
        public string PhotoPath(string floorMapId, int version, string name) => Path.Combine(Folder(floorMapId, version), "files", name);

        /// <summary>Add a checked version, or replace the same one. Nothing changes when writing fails.</summary>
        /// <param name="inUse">Versions of this map that must stay (runs not sent yet), beyond the newest keep_versions.</param>
        public void Store(string floorMapId, int version, string name, string bundleJson,
                          IEnumerable<KeyValuePair<string, byte[]>> photos, ICollection<int> inUse = null)
        {
            if (!MapBundle.IsMapId(floorMapId)) throw new ArgumentException("bad floor_map_id: " + floorMapId);
            var temp = Path.Combine(_root, TempPrefix + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(temp, "files"));
                foreach (var photo in photos) File.WriteAllBytes(Path.Combine(temp, "files", photo.Key), photo.Value);
                File.WriteAllText(Path.Combine(temp, "bundle.json"), bundleJson);
                var folder = Folder(floorMapId, version);
                Directory.CreateDirectory(Path.GetDirectoryName(folder));
                string old = null;
                if (Directory.Exists(folder))
                {
                    old = Path.Combine(_root, TempPrefix + "old-" + Guid.NewGuid().ToString("N"));
                    Directory.Move(folder, old);
                }
                try { Directory.Move(temp, folder); }
                catch
                {
                    if (old != null) Directory.Move(old, folder);
                    throw;
                }
                if (old != null) TryDelete(old);
            }
            catch
            {
                TryDelete(temp);
                throw;
            }
            _index.Entries.RemoveAll(e => e.FloorMapId == floorMapId && e.Version == version);
            _index.Entries.Add(new CachedMap { FloorMapId = floorMapId, Version = version, Name = name, CachedAt = DateTimeOffset.Now.ToString("o") });
            Prune(floorMapId, inUse);
            Save();
        }

        /// <summary>Same version with other button pairs: pairs are not part of a version (I4), the photos stay.</summary>
        public void ReplaceBundle(string floorMapId, int version, string bundleJson) =>
            WriteAtomic(BundlePath(floorMapId, version), bundleJson);

        public void Choose(string floorMapId, int version, string scenarioId)
        {
            _index.Last = new MapChoice { FloorMapId = floorMapId, Version = version, ScenarioId = scenarioId };
            Save();
        }

        void Prune(string floorMapId, ICollection<int> inUse)
        {
            var extra = _index.Entries.Where(e => e.FloorMapId == floorMapId).OrderByDescending(e => e.Version).Skip(_keepVersions)
                .Where(e => inUse == null || !inUse.Contains(e.Version)).ToList();
            foreach (var e in extra)
            {
                TryDelete(Folder(e.FloorMapId, e.Version));
                if (!Has(e.FloorMapId, e.Version)) _index.Entries.Remove(e);
            }
        }

        void Load()
        {
            var file = Path.Combine(_root, "index.json");
            Index saved = null;
            try { if (File.Exists(file)) saved = FireDrillJson.Deserialize<Index>(File.ReadAllText(file)); }
            catch (Exception e) when (e is JsonException || e is IOException) { UnityEngine.Debug.LogWarning("[FireDrill] map index rebuilt: " + e.Message); }
            _index = new Index { Last = saved?.Last };
            foreach (var mapDir in Directory.GetDirectories(_root))
            {
                var id = Path.GetFileName(mapDir);
                if (!MapBundle.IsMapId(id)) continue;
                foreach (var dir in Directory.GetDirectories(mapDir, "v*"))
                {
                    if (!int.TryParse(Path.GetFileName(dir).Substring(1), out int version) || !Has(id, version)) continue;
                    _index.Entries.Add(saved?.Entries?.FirstOrDefault(e => e.FloorMapId == id && e.Version == version)
                                       ?? new CachedMap { FloorMapId = id, Version = version, Name = id });
                }
            }
            Sort();
        }

        void Sort()
        {
            _index.Entries = _index.Entries.OrderBy(e => e.Name, StringComparer.Ordinal).ThenBy(e => e.FloorMapId, StringComparer.Ordinal)
                .ThenByDescending(e => e.Version).ToList();
            if (_index.Last != null && !Has(_index.Last.FloorMapId, _index.Last.Version)) _index.Last = null;
        }

        void Save()
        {
            Sort();
            WriteAtomic(Path.Combine(_root, "index.json"), FireDrillJson.Serialize(_index, true));
        }

        string Folder(string floorMapId, int version) => Path.Combine(_root, floorMapId, "v" + version);
        string BundlePath(string floorMapId, int version) => Path.Combine(Folder(floorMapId, version), "bundle.json");

        static void WriteAtomic(string path, string text)
        {
            var temp = path + ".tmp";
            File.WriteAllText(temp, text);
            if (!File.Exists(path)) { File.Move(temp, path); return; }
            try { File.Replace(temp, path, null); }
            catch (Exception e) when (e is PlatformNotSupportedException || e is IOException)
            {
                File.Copy(temp, path, true);
                File.Delete(temp);
            }
        }

        static void TryDelete(string folder)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                UnityEngine.Debug.LogWarning($"[FireDrill] could not delete {folder}: {e.Message}");
            }
        }
    }
}

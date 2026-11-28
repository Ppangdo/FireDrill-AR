using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FireDrill.Core;

namespace FireDrill.Platform.Mobile.Instructor
{
    /// <summary>
    /// On-device floor map files (SPEC_MOBILE 4.3): edits go to a draft, a save runs the reference checks and
    /// only then replaces the current map. A failed save leaves the current map and its zone graph untouched.
    /// Layout under the root folder:
    ///   floor_map.json         current map (what alignment and training read)
    ///   floor_zone_graph.json  current map converted for the fire engine, evaluator and NPCs
    ///   floor_map.draft.json   work in progress, written after every edit
    ///   floor_map.v{n}.json    previous versions, kept on every replace
    ///   photos/                anchor guide photos
    /// </summary>
    public sealed class FloorMapStore
    {
        public readonly string Root;
        public string CurrentPath => Path.Combine(Root, "floor_map.json");
        public string ZoneGraphPath => Path.Combine(Root, "floor_zone_graph.json");
        public string DraftPath => Path.Combine(Root, "floor_map.draft.json");
        public string PhotoDir => Path.Combine(Root, "photos");
        public string BackupPath(int version) => Path.Combine(Root, $"floor_map.v{version}.json");

        public FloorMapStore(string root)
        {
            Root = root;
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(PhotoDir);
        }

        /// <summary>Current map, or null when none is saved. A corrupt file is reported, never overwritten silently.</summary>
        public FloorMap LoadCurrent(out string error) => Load(CurrentPath, out error);

        public FloorMap LoadDraft(out string error) => Load(DraftPath, out error);

        static FloorMap Load(string path, out string error)
        {
            error = null;
            if (!File.Exists(path)) return null;
            try { return FloorMap.Parse(File.ReadAllText(path)); }
            catch (FloorMapException e) { error = $"{Path.GetFileName(path)}: {e.Message}"; return null; }
            catch (IOException e) { error = $"{Path.GetFileName(path)}: {e.Message}"; return null; }
        }

        public void SaveDraft(FloorMap draft) => WriteAtomic(DraftPath, draft.ToJson());

        public void DiscardDraft()
        {
            if (File.Exists(DraftPath)) File.Delete(DraftPath);
        }

        /// <summary>Validate the draft and, if it passes, replace the current map with it as the next version.</summary>
        public bool Commit(FloorMap draft, Scenario scenario, float minAnchorToDoor, string device, out FloorMap saved, out List<FloorMapIssue> issues)
        {
            saved = null;
            var current = LoadCurrent(out _);
            var next = draft.Clone();
            next.Version = Math.Max(current?.Version ?? 0, draft.Version - 1) + 1;
            next.CreatedAt = DateTime.Now.ToString("o");
            next.Device = string.IsNullOrEmpty(device) ? "unknown" : device;
            issues = FloorMapConverter.CheckForSave(next, scenario, minAnchorToDoor, out string zoneGraph);
            if (issues.Count > 0) return false;

            if (current != null && File.Exists(CurrentPath)) File.Copy(CurrentPath, BackupPath(current.Version), true);
            WriteAtomic(CurrentPath, next.ToJson());
            WriteAtomic(ZoneGraphPath, zoneGraph);
            DiscardDraft();
            saved = next;
            return true;
        }

        public static string IssueSummary(IEnumerable<FloorMapIssue> issues, int max)
        {
            var list = issues.ToList();
            var shown = list.Take(max).Select(i => i.ToString());
            return string.Join("\n", shown) + (list.Count > max ? $"\n... {list.Count - max} more" : "");
        }

        static void WriteAtomic(string path, string text)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text);
            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            try { File.Replace(tmp, path, null); }
            catch (Exception e) when (e is PlatformNotSupportedException || e is IOException)
            {
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }
        }
    }
}

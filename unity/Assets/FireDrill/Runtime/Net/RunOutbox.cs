using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FireDrill.Core;
using Newtonsoft.Json;
using UnityEngine;

namespace FireDrill.Runtime
{
    /// <summary>
    /// Phone runs whose data has not all reached the server (v2 L4 4.11). The events themselves are in runs/{run_id}.jsonl
    /// (RunRecorder); runs/pending.json says how far each run has been sent, so a restarted app carries on where it
    /// stopped. Order per run: events, then finish, then the report request. Nothing is dropped: a run the server refuses
    /// (4xx) stops, stays on disk and is tried again after the next start. Main thread only.
    /// </summary>
    public sealed class RunOutbox
    {
        public const string FileName = "pending.json";

        public sealed class Entry
        {
            public string RunId { get; set; }
            public string SessionId { get; set; }
            /// <summary>The map version this run was on: the map cache keeps it (L4 4.9).</summary>
            public string FloorMapId { get; set; }
            public int FloorMapVersion { get; set; }
            /// <summary>Events up to this seq are on the server.</summary>
            public int LastSeq { get; set; }
            /// <summary>Set when the run ended: the POST /finish body.</summary>
            public FinishRunRequest Finish { get; set; }
            /// <summary>finish is on the server, only the report sentences are still to be asked for.</summary>
            public bool ReportRequested { get; set; }

            [JsonIgnore] internal List<LogEvent> Events = new List<LogEvent>();
            /// <summary>The run is on: more events will come.</summary>
            [JsonIgnore] public bool Open { get; internal set; }
            /// <summary>Why the server refused it; null = not refused.</summary>
            [JsonIgnore] public string Rejected { get; internal set; }
            /// <summary>Events not on the server yet.</summary>
            [JsonIgnore] public int Unsent => Events.Count(e => e.Seq > LastSeq);
        }

        readonly string _dir;
        readonly List<Entry> _entries = new List<Entry>();

        public IReadOnlyList<Entry> Entries => _entries;
        public Entry Find(string runId) => _entries.FirstOrDefault(e => e.RunId == runId);

        /// <param name="runsDir">Folder of RunRecorder's {run_id}.jsonl files.</param>
        public RunOutbox(string runsDir)
        {
            _dir = runsDir;
            Load();
        }

        /// <summary>Something is left in this folder from an earlier start.</summary>
        public static bool AnyIn(string runsDir) => File.Exists(Path.Combine(runsDir, FileName));

        // ---- written by the run --------------------------------------------------------------------

        /// <summary>Just before the run starts.</summary>
        public void Begin(string runId, string sessionId, string floorMapId, int floorMapVersion)
        {
            _entries.Add(new Entry { RunId = runId, SessionId = sessionId, FloorMapId = floorMapId, FloorMapVersion = floorMapVersion, Open = true });
            Save();
        }

        /// <summary>The run did not start after all.</summary>
        public void Drop(string runId)
        {
            if (_entries.RemoveAll(e => e.RunId == runId) > 0) Save();
        }

        public void Append(LogEvent e) => Find(e.RunId)?.Events.Add(e);

        /// <summary>The run ended. <paramref name="finish"/> null: it could not be evaluated, only its events are sent.</summary>
        public void Close(string runId, FinishRunRequest finish)
        {
            var entry = Find(runId);
            if (entry == null) return;
            entry.Open = false;
            entry.Finish = finish;
            RemoveIfDone(entry);
            Save();
        }

        // ---- read by ServerClient ------------------------------------------------------------------

        public enum Kind { Events, Finish, Report }

        public readonly struct Item
        {
            public readonly Entry Entry;
            public readonly Kind Kind;
            public readonly List<LogEvent> Batch;
            public Item(Entry entry, Kind kind, List<LogEvent> batch = null) { Entry = entry; Kind = kind; Batch = batch; }
        }

        /// <summary>The next thing to send, the newest run first (the instructor is watching that one); null = nothing.</summary>
        public Item? Next(int batchMax)
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                var e = _entries[i];
                if (e.Rejected != null) continue;
                var batch = e.Events.Where(x => x.Seq > e.LastSeq).Take(batchMax).ToList();
                if (batch.Count > 0) return new Item(e, Kind.Events, batch);
                if (e.Open) continue;
                if (e.Finish != null && !e.ReportRequested) return new Item(e, Kind.Finish);
                if (e.ReportRequested) return new Item(e, Kind.Report);
            }
            return null;
        }

        /// <summary>More to send than the running run's fresh events: no need to wait for the next upload interval.</summary>
        public bool Backlog => _entries.Any(e => !e.Open && e.Rejected == null);

        /// <summary>The server took it. <paramref name="lastSeq"/>: its last_seq, for events.</summary>
        public void Sent(Item item, int lastSeq = 0)
        {
            var e = item.Entry;
            switch (item.Kind)
            {
                case Kind.Events: e.LastSeq = Math.Max(lastSeq, item.Batch[item.Batch.Count - 1].Seq); break;
                // No report for a stopped run (명세서 8장), as on the PC.
                case Kind.Finish when e.Finish.Outcome != Outcome.Aborted: e.ReportRequested = true; break;
                default: e.Finish = null; e.ReportRequested = false; break;
            }
            RemoveIfDone(e);
            Save();
        }

        /// <summary>The server refused it (4xx): this run stops, the others go on.</summary>
        public void Reject(Item item, string why) => item.Entry.Rejected = why;

        void RemoveIfDone(Entry e)
        {
            if (!e.Open && e.Finish == null && e.Unsent == 0) _entries.Remove(e);
        }

        // ---- pending.json --------------------------------------------------------------------------

        void Load()
        {
            var path = Path.Combine(_dir, FileName);
            if (!File.Exists(path)) return;
            List<Entry> saved;
            try { saved = FireDrillJson.Deserialize<List<Entry>>(File.ReadAllText(path)); }
            catch (Exception e) when (e is JsonException || e is IOException)
            {
                // Keep the damaged file for a person; the event files are still there as well.
                Debug.LogError($"[FireDrill] {FileName} cannot be read, kept as {FileName}.bad: {e.Message}");
                try { File.Copy(path, path + ".bad", true); } catch (IOException) { }
                return;
            }
            foreach (var e in saved ?? new List<Entry>())
            {
                if (e?.RunId == null) continue;
                e.Events = ReadEvents(e.RunId);
                _entries.Add(e);
                RemoveIfDone(e);
            }
            if (_entries.Count > 0) Debug.Log($"[FireDrill] {_entries.Count} run(s) still to send");
            Save();
        }

        List<LogEvent> ReadEvents(string runId)
        {
            var events = new List<LogEvent>();
            var path = Path.Combine(_dir, runId + ".jsonl");
            if (!File.Exists(path)) return events;
            foreach (var line in File.ReadAllLines(path))
            {
                if (line.Trim().Length == 0) continue;
                try { events.Add(FireDrillJson.Deserialize<LogEvent>(line)); }
                catch (JsonException) { break; } // the app died while writing this line
            }
            return events;
        }

        void Save()
        {
            var path = Path.Combine(_dir, FileName);
            try
            {
                if (_entries.Count == 0) { if (File.Exists(path)) File.Delete(path); return; }
                Directory.CreateDirectory(_dir);
                var temp = path + ".tmp";
                File.WriteAllText(temp, FireDrillJson.Serialize(_entries));
                File.Copy(temp, path, true);
                File.Delete(temp);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogError($"[FireDrill] {FileName} not saved: {e.Message}"); // sending goes on from memory
            }
        }
    }
}

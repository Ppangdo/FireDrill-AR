using System;
using System.Collections.Generic;
using System.Linq;
using FireDrill.Core;
using UnityEngine;

namespace FireDrill.Runtime
{
    /// <summary>I14: L4 prepares, begins and resets runs here; the scene and the AR session are never reloaded. Owns the
    /// <see cref="TrainingEngine"/> of the current map and evaluates every finished run.</summary>
    public sealed class TrainingLifecycle : ITrainingLifecycle, IDisposable
    {
        private readonly ConfigSet _config;
        private readonly Scenario _defaultScenario; // scenario.json, for a map source that brings none (PC)
        private readonly IPlatform _platform;
        private readonly Func<IFloorMapSource, TrainingEngine> _makeEngine;
        private readonly Action<IFloorMapSource> _rebuild;
        private RunContext _prepared;
        private EvaluationResult _result;
        private bool _networkConnected = true;

        public TrainingEngine Engine { get; private set; }
        public IFloorMapSource Map { get; private set; }
        /// <summary>L4 runs the training through this interface: the shell's own start (PC start button, stage 1 phone) is off.</summary>
        public bool Driven { get; private set; }

        /// <summary>A new engine for another map: the shell subscribes to its modules again.</summary>
        public event Action<TrainingEngine> EngineChanged;
        public event Action<Intent, IntentResult> IntentHandled;
        public event Action<Outcome, EvaluationResult> RunEnded;

        /// <param name="config">Graph and Scenario already those of <paramref name="map"/>, the building already built.</param>
        /// <param name="rebuild">Builds another map on the same building root.</param>
        public TrainingLifecycle(ConfigSet config, Scenario defaultScenario, IPlatform platform, IFloorMapSource map,
                                 Func<IFloorMapSource, TrainingEngine> makeEngine, Action<IFloorMapSource> rebuild)
        {
            _config = config;
            _defaultScenario = defaultScenario;
            _platform = platform;
            _makeEngine = makeEngine;
            _rebuild = rebuild;
            Use(map);
        }

        private void Use(IFloorMapSource map)
        {
            Map = map;
            Engine = _makeEngine(map);
            Engine.Gate.Handled += (intent, result) => IntentHandled?.Invoke(intent, result);
            Engine.Recorder.RunFinished += Evaluate;
            Engine.Flow.RunEnded += outcome => RunEnded?.Invoke(outcome, _result);
        }

        // ---- I14 -------------------------------------------------------------

        public FlowState State => Engine.Flow.State;
        public bool InputEnabled => (State == FlowState.PreFire || State == FlowState.Fire) && Pause == null;

        public PauseReason? Pause
        {
            get
            {
                var held = Engine.Flow.PauseReasons;
                foreach (var reason in new[] { PauseReason.AbortConfirm, PauseReason.TrackingHold, PauseReason.ServerDisconnected })
                    if ((held & reason) != 0) return reason;
                return null;
            }
        }

        public IReadOnlyList<string> HeldKinds =>
            Engine.Items.Inventory.All.Select(Engine.Items.KindOf).Where(k => k != null).ToList();
        public bool TowelEquipped => Engine.Items.Inventory.TowelEquipped;
        public bool NetworkConnected { set => _networkConnected = value; }

        public LifecycleResult Prepare(IFloorMapSource map, RunContext ctx)
        {
            if (State != FlowState.Calibration || Engine.Flow.StartingRun) return Refuse("Prepare", "wrong_state", "state " + State);
            _prepared = null; // a refusal must not leave the last student's run ready to begin
            if (map?.Graph == null || ctx == null) return Refuse("Prepare", "map_invalid", "no map or no run context");
            var scenario = map.Scenario ?? _defaultScenario;
            if (ctx.ScenarioId != scenario.Id)
                return Refuse("Prepare", "scenario_missing", $"asked for {ctx.ScenarioId}, the map has {scenario.Id}");
            var problems = Check(map.Graph, scenario, ctx.CheckableEdges);
            if (problems.Count > 0) return Refuse("Prepare", "map_invalid", string.Join("; ", problems));
            if (!ReferenceEquals(map, Map) && !SwitchTo(map, scenario))
                return Refuse("Prepare", "map_invalid", "the building could not be built (see the error above)");
            _prepared = ctx;
            Driven = true;
            Debug.Log($"[FireDrill] prepared run {ctx.RunId} attempt {ctx.Attempt} on {ctx.FloorMapId} v{ctx.FloorMapVersion}, {scenario.Id}");
            return new LifecycleResult(true);
        }

        public LifecycleResult Begin()
        {
            if (State != FlowState.Calibration || Engine.Flow.StartingRun) return Refuse("Begin", "wrong_state", "state " + State);
            if (_prepared == null) return Refuse("Begin", "not_prepared", "Prepare first");
            if (!_platform.Space.Ready) return Refuse("Begin", "not_ready", "the space is not aligned and tracked");
            var ctx = _prepared;
            _prepared = null; // a run_id is used once
            Engine.Flow.Begin(ctx);
            return new LifecycleResult(true);
        }

        public void ResetForNextRun()
        {
            _prepared = null;
            Engine.Flow.Reset();
        }

        public void RequestPause(PauseReason reason)
        {
            if (Allowed(reason)) Engine.Flow.SetPaused(reason, true);
        }

        public void ReleasePause(PauseReason reason)
        {
            if (Allowed(reason)) Engine.Flow.SetPaused(reason, false);
        }

        /// <summary>TrackingHold is L5's own: L4 may only ask for AbortConfirm.</summary>
        private static bool Allowed(PauseReason reason)
        {
            if (reason == PauseReason.AbortConfirm) return true;
            Debug.LogWarning("[FireDrill] pause " + reason + " is not L4's to set: ignored");
            return false;
        }

        // ---- shell -------------------------------------------------------------

        public void Update(float dt) => Engine.Update(dt, _networkConnected);

        private static LifecycleResult Refuse(string call, string reason, string detail)
        {
            Debug.LogWarning($"[FireDrill] {call} refused, {reason}: {detail}");
            return new LifecycleResult(false, reason);
        }

        /// <summary>The engine can only run a scenario whose ids are all in the graph (L5 4.8). The full check is L2's.</summary>
        public static List<string> Check(ZoneGraph graph, Scenario s, IReadOnlyList<string> checkableEdges)
        {
            var bad = new List<string>();
            var zones = new HashSet<string>(graph.Zones.Select(z => z.Id));
            var doors = new HashSet<string>(graph.Edges.Where(e => e.Type == EdgeType.Door).Select(e => e.Id));
            var edges = new HashSet<string>(graph.Edges.Select(e => e.Id));
            void Need(HashSet<string> known, string what, string id)
            {
                if (id == null || !known.Contains(id)) bad.Add($"{what} {id ?? "(none)"}");
            }

            if (s.BuildingId != graph.Data.BuildingId) bad.Add($"building_id {s.BuildingId}, the map is {graph.Data.BuildingId}");
            if (s.PlayerSpawn == null) bad.Add("no player_spawn");
            Need(zones, "fire.origin_zone", s.Fire?.OriginZone);
            foreach (var id in s.InitialDoors?.Keys ?? Enumerable.Empty<string>()) Need(doors, "initial_doors", id);
            foreach (var e in s.DoorEvents ?? new List<Scenario.DoorEvent>()) Need(doors, "door_events", e.Edge);
            foreach (var id in s.BlockedEdges ?? new List<string>()) Need(edges, "blocked_edges", id); // an opening can be blocked too
            foreach (var n in s.Npcs ?? new List<Scenario.NpcSetup>())
            {
                Need(zones, n.Id + " home_zone", n.HomeZone);
                if (graph.ZoneAt(n.Spawn) == null) bad.Add($"{n.Id} spawn is outside every zone");
            }
            foreach (var id in checkableEdges) Need(doors, "checkable_edges", id);
            return bad;
        }

        /// <summary>Another map: new building on the same root, new engine. On an error the old map comes back.</summary>
        private bool SwitchTo(IFloorMapSource map, Scenario scenario)
        {
            var (oldMap, oldGraph, oldScenario) = (Map, _config.Graph, _config.Scenario);
            try
            {
                Swap(map, map.Graph, scenario);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("[FireDrill] map change failed, back to the last map: " + e);
                Swap(oldMap, oldGraph, oldScenario);
                return false;
            }
        }

        private void Swap(IFloorMapSource map, ZoneGraph graph, Scenario scenario)
        {
            Engine.Dispose();
            _config.UseFloorMap(graph, scenario, scenario.Id);
            _rebuild(map);
            Use(map);
            Engine.Flow.BootDone(); // straight to Calibration: the app booted long ago
            EngineChanged?.Invoke(Engine);
        }

        private void Evaluate(string runId, IReadOnlyList<LogEvent> events)
        {
            _result = null;
            try { _result = Evaluator.Evaluate(events, _config.Graph, _config.Scenario, _config.Evaluation); }
            catch (Exception e) { Debug.LogError("[FireDrill] evaluation failed: " + e); }
        }

        public void Dispose() => Engine.Recorder.Dispose();
    }
}

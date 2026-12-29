using System;
using System.Collections.Generic;
using FireDrill.Core;
using UnityEngine;

namespace FireDrill.Runtime
{
    /// <summary>The trainee body. PC: character controller. Quest: headset. ScriptedPlayer: tests (명세서 14.3, 15.2).</summary>
    public interface IPlayerRig
    {
        /// <summary>Head position in building coordinates.</summary>
        Vec3 Head { get; }
        Vec3 Forward { get; }
        /// <summary>Standing head height measured at calibration (PC: 1.65 fixed).</summary>
        float StandingHeight { get; }
        /// <summary>Retry spawn. Quest shows guidance only.</summary>
        void Teleport(Vec3 feet, float yawDeg);
    }

    /// <summary>ToggleDoor, SwapBag1/2: PC and tests only. The phone does not raise ToggleDoor (v2 I7).</summary>
    public enum IntentKind { Use, Grab, Drop, HandleCheck, ToggleDoor, TalkTo, TowelToggle, Abort, SwapBag1, SwapBag2 }

    /// <summary>Where an intent came from (v2 I7). Log value: data.source = local / button / staff (I8).</summary>
    public enum InputSource { Local, Button, Staff }

    /// <summary>Who ended the run (v2 I7). Log value: ABORT data.by = trainee / staff / system (I8).</summary>
    public enum AbortBy { Trainee, Staff, System }

    /// <summary>Why the run was ended (v2 I7). Log value: ABORT data.reason = trainee_request / staff_request / network / tracking_lost (I8).</summary>
    public enum AbortReason { TraineeRequest, StaffRequest, Network, TrackingLost }

    /// <summary>A resolved player intention: target already chosen by the platform adapter (I7).</summary>
    public readonly struct Intent
    {
        public readonly IntentKind Kind;
        /// <summary>Object (o_), edge (e_) or NPC (npc_) id; null for TowelToggle/Abort/Drop.</summary>
        public readonly string TargetId;
        /// <summary>How long the input was held (s). Local: as before (faucet 2 s, handle check 0.5 s).
        /// Button: I6 held_s. Staff: null = the hold condition is already met.</summary>
        public readonly float? HoldSeconds;
        /// <summary>Default Local. Button and Staff skip the range check and the pickup wait (L5).</summary>
        public readonly InputSource Source;
        /// <summary>I6 press_id. Button and Staff only. One press can raise two intents (towel: Grab, then TowelToggle),
        /// so L5 detects a duplicate by (PressId, Kind), never by PressId alone.</summary>
        public readonly string PressId;
        /// <summary>I6 server_time (ISO 8601). Button and Staff only.</summary>
        public readonly string ServerTime;
        /// <summary>Kind == Abort only.</summary>
        public readonly AbortBy? By;
        /// <summary>Kind == Abort only.</summary>
        public readonly AbortReason? Reason;

        public Intent(IntentKind kind, string targetId = null, float? holdSeconds = 0f,
                      InputSource source = InputSource.Local, string pressId = null, string serverTime = null,
                      AbortBy? by = null, AbortReason? reason = null)
        {
            Kind = kind; TargetId = targetId; HoldSeconds = holdSeconds;
            Source = source; PressId = pressId; ServerTime = serverTime; By = by; Reason = reason;
        }
    }

    /// <summary>PC: keyboard + centre raycast. Quest: hand tracking. Tests: ScriptedPlayer.</summary>
    public interface IInteractionSource
    {
        event Action<Intent> IntentRaised;
        /// <summary>Target under the crosshair/hand for the interaction prompt, or null.</summary>
        string FocusedTargetId { get; }
    }

    /// <summary>Optional progress feedback for a platform's held-use gesture.</summary>
    public interface IHeldUseFeedback
    {
        float HeldUseSeconds { get; }
    }

    /// <summary>The spray aims at the screen centre (v2 I13).</summary>
    public static class SprayAim
    {
        public static bool TryResolve(Camera camera, out Ray ray)
        {
            ray = camera != null ? camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)) : default;
            return camera != null;
        }
    }

    public interface IContinuousSprayInput
    {
        bool SprayHeld { get; }
    }

    /// <summary>Maps building coordinates to world coordinates. PC: identity, always ready.</summary>
    public interface ISpaceProvider
    {
        bool Ready { get; }
        Matrix4x4 BuildingToWorld { get; }
    }

    /// <summary>Game flow states (명세서 5장).</summary>
    public enum FlowState { Boot, Calibration, Tutorial, PreFire, Fire, Ending, Report, Aborted }

    /// <summary>Pause reasons, held together as flags. I14 Pause reports one: AbortConfirm before TrackingHold.
    /// v2: L4 sets AbortConfirm (RequestPause/ReleasePause); L5 sets TrackingHold from ISpaceProvider.Ready.
    /// ServerDisconnected: PC only (명세서 10장). On the phone a lost server never pauses the run.</summary>
    [Flags]
    public enum PauseReason { None = 0, ServerDisconnected = 1, AbortConfirm = 16, TrackingHold = 32 }

    // ── I14 training lifecycle (v2, L4 <-> L5). Declarations only: L5 implements, L4 calls. ──

    // ── I15 smoke values (v1.4). The smoke calculator on the server PC computes; the phone only receives. ──

    /// <summary>What the calculator needs from the engine (I15 fire_input). Always the whole state, never a change.</summary>
    public sealed class FireInput
    {
        /// <summary>Seconds since ignition without pauses; null before it.</summary>
        public float? FireT { get; }
        /// <summary>False before ignition and while the run is paused.</summary>
        public bool Running { get; }
        /// <summary>Every door of the map: open in the engine?</summary>
        public IReadOnlyDictionary<string, bool> Doors { get; }
        public bool Extinguished { get; }

        public FireInput(float? fireT, bool running, IReadOnlyDictionary<string, bool> doors, bool extinguished)
        {
            FireT = fireT; Running = running; Doors = doors ?? throw new ArgumentNullException(nameof(doors)); Extinguished = extinguished;
        }
    }

    /// <summary>Smoke values from the server for one run (I15). L4 implements, L5 builds its IFireEngine on it.
    /// When values stop coming the last ones stay; the phone never computes smoke itself.</summary>
    public interface ISmokeSource
    {
        /// <summary>The last smoke_ready said the calculator can serve this run.</summary>
        bool Ready { get; }
        /// <summary>no_calculator, preparing, busy or map_failed; null when Ready or nothing came yet.</summary>
        string NotReadyReason { get; }
        /// <summary>fire_t of the last smoke_state; null before the first.</summary>
        float? FireT { get; }
        /// <summary>Last value of a zone; false before the first smoke_state or for an unknown zone.</summary>
        bool TryGet(string zoneId, out ZoneState state);
        /// <summary>A new smoke_state came in (main thread).</summary>
        event Action Received;
        /// <summary>Sent at once, never queued: while offline only the last one counts.</summary>
        void Send(FireInput input);
    }

    /// <summary>One run handed from L4 to L5. run_id is the one L4 got from the server (I12).</summary>
    public sealed class RunContext
    {
        public string RunId { get; }
        public int Attempt { get; }
        public string FloorMapId { get; }
        public int FloorMapVersion { get; }
        public string ScenarioId { get; }
        /// <summary>Doors the trainee can check by waiting in front of them: every door of the map (I14, v1.3).</summary>
        public IReadOnlyList<string> CheckableEdges { get; }
        /// <summary>Smoke values from the server (I15). Null: PC demo and tests without a server, FireEngine computes.</summary>
        public ISmokeSource Smoke { get; }

        public RunContext(string runId, int attempt, string floorMapId, int floorMapVersion, string scenarioId,
                          IReadOnlyList<string> checkableEdges, ISmokeSource smoke = null)
        {
            RunId = runId; Attempt = attempt; FloorMapId = floorMapId; FloorMapVersion = floorMapVersion;
            ScenarioId = scenarioId; CheckableEdges = checkableEdges ?? Array.Empty<string>(); Smoke = smoke;
        }
    }

    /// <summary>Result of Prepare/Begin. Failures are returned, never thrown. Reason when not Ok:
    /// wrong_state (not in Calibration), scenario_missing (ctx scenario is not the bundle's),
    /// map_invalid (an id not in the graph, or a checkable edge that is not a door),
    /// not_prepared (Begin without Prepare), not_ready (Begin while ISpaceProvider.Ready is false),
    /// smoke_not_ready (Begin while RunContext.Smoke is set and not Ready, I15).</summary>
    public readonly struct LifecycleResult
    {
        public readonly bool Ok;
        public readonly string Reason;
        public LifecycleResult(bool ok, string reason = null) { Ok = ok; Reason = reason; }
    }

    /// <summary>What the engine did with an intent. Applied = false -> I6 ack rejected with this Reason.
    /// Reason: not_training, paused, duplicate, unknown_target, wrong_target, already_done, no_towel,
    /// hold_too_short, too_far, extinguisher_empty. T: run time it was handled at, null outside a run.</summary>
    public readonly struct IntentResult
    {
        public readonly bool Applied;
        public readonly string Reason;
        public readonly float? T;
        public IntentResult(bool applied, string reason = null, float? t = null) { Applied = applied; Reason = reason; T = t; }
    }

    /// <summary>I14: one app shell keeps the AR session; L5 starts, ends and resets runs without reloading the scene.</summary>
    public interface ITrainingLifecycle
    {
        /// <summary>Map and scenario for the next run (scene not reloaded).</summary>
        LifecycleResult Prepare(IFloorMapSource map, RunContext ctx);
        /// <summary>After the briefing: RUN_START -> PreFire.</summary>
        LifecycleResult Begin();
        /// <summary>Next student: engine, objects, NPCs and smoke back to their first state.</summary>
        void ResetForNextRun();
        /// <summary>Pause set by L4 (AbortConfirm only).</summary>
        void RequestPause(PauseReason reason);
        /// <summary>Cancelled: carry on.</summary>
        void ReleasePause(PauseReason reason);
        /// <summary>Server connection state from L4; offline longer than network.lost_abort_s ends the run (ABORT system, network).</summary>
        bool NetworkConnected { set; }
        /// <summary>-> I6 ack.</summary>
        event Action<Intent, IntentResult> IntentHandled;
        /// <summary>-> I9 upload, end screen.</summary>
        event Action<Outcome, EvaluationResult> RunEnded;
        FlowState State { get; }
        bool InputEnabled { get; }
        PauseReason? Pause { get; }
        /// <summary>For the spray key.</summary>
        IReadOnlyList<string> HeldKinds { get; }
        bool TowelEquipped { get; }
    }
}

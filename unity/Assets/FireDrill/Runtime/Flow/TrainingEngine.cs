using System;
using FireDrill.Core;
using UnityEngine;

namespace FireDrill.Runtime
{
    /// <summary>Everything that knows one map and its scenario: flow, log, fire, doors, items, NPCs and their effects.
    /// TrainingLifecycle makes a new one only when the map changes; between runs on the same map GameFlow.Reset puts the
    /// modules back to their first state. The platform, the AR session and the building root live longer than this.</summary>
    public sealed class TrainingEngine : IDisposable
    {
        private readonly ConfigSet _config;
        private readonly IFloorMapSource _map;
        private readonly BuildingView _building;
        private readonly IPlatform _platform;
        private readonly Action<string> _say;
        private GameObject _effects;
        private LineRenderer _sprayStream;
        private bool _nearActiveFire;

        public GameFlow Flow { get; }
        public RunRecorder Recorder { get; }
        public IntentGate Gate { get; }
        public RunWatchdogs Watchdogs { get; }
        public FireDirector Fire { get; }
        public DoorInteractions Doors { get; }
        public ItemInteractions Items { get; }
        public NpcDirector Npcs { get; }
        public PlayerExposure Exposure { get; }
        public DialogueRunner Dialogue { get; }
        public SmokeRenderer Smoke { get; private set; }
        public FireVfx FireView { get; private set; }
        public BodyEffects Body { get; private set; }
        public AudioFx Audio { get; private set; }

        /// <param name="config">Graph and Scenario already those of <paramref name="map"/>.</param>
        /// <param name="say">One-line subtitle; null clears it.</param>
        public TrainingEngine(ConfigSet config, IFloorMapSource map, BuildingView building, IPlatform platform,
                              ServerClient server, string logDir, Action<string> say)
        {
            _config = config;
            _map = map;
            _building = building;
            _platform = platform;
            _say = say;
            var rt = config.Runtime;
            var engine = new FireEngine();
            GameFlow flow = null;
            Recorder = new RunRecorder(config.Graph, engine, platform.Rig, () => flow.T, () => Exposure?.Fed ?? 0f,
                                       config.Evaluation, rt.Flow, logDir);
            Flow = flow = new GameFlow(config.Scenario, rt.Flow, Recorder, server);
            Gate = new IntentGate(platform.Input, Flow);
            Watchdogs = new RunWatchdogs(Flow, platform.Space, rt, watchNetwork: !config.App.Offline);
            Fire = new FireDirector(engine, config.Graph, config.Fire, config.Scenario, Flow, Recorder, rt.Flow.TickS)
            {
                SmokeCueD = rt.Effects.SmokeCueD,
                TraineeZone = () => Recorder.CurrentZone,
            };
            Doors = new DoorInteractions(building, config.Graph, config.Scenario, Fire, Recorder, platform.Rig, Flow, rt.Pc,
                                         Gate, config.Evaluation);
            if (platform is IDoorStateConsumer doorAware) doorAware.IsDoorOpen = Doors.IsOpen;
            Items = new ItemInteractions(building, config.Graph, config.Scenario, config.Fire, rt, Fire, Recorder, platform.Rig,
                                         Flow, Gate);
            Npcs = new NpcDirector(config, engine, Doors, new NpcBrain(config.NpcCache, server), Recorder, platform.Rig, Flow, Fire,
                                   Gate, building.transform);
            Npcs.Said += (npc, line) => _say($"{npc.Name}: {line}");
            Exposure = new PlayerExposure(config.Fire, Fire, platform.Rig, Items.Inventory, Recorder, Flow);
            BuildEffects(engine, rt);
            Dialogue = new DialogueRunner(config.Dialogue, config.Scenario, Flow, Items.Inventory, config.Graph, platform.Rig, rt.Ui);
            Flow.RunStarting += PlaceTrainee;
            PlaceTrainee(1);
        }

        private void PlaceTrainee(int attempt)
        {
            // A second attempt starts at the retry spawn on the PC only; a v2 run always starts at player_spawn.
            var spawn = attempt > 1 && Flow.Context == null ? _config.Scenario.RetrySpawn : _config.Scenario.PlayerSpawn;
            _platform.Rig.Teleport(spawn.Pos, spawn.Yaw);
        }

        private void BuildEffects(IFireEngine engine, RuntimeConfig rt)
        {
            _effects = new GameObject("Effects");
            _effects.transform.SetParent(_building.transform, false);
            Smoke = _effects.AddComponent<SmokeRenderer>();
            Smoke.Init(_config.Graph, engine, _platform.Rig, _config.Fire, rt);
            var fireGo = new GameObject("Fire");
            fireGo.transform.SetParent(_effects.transform, false);
            FireView = fireGo.AddComponent<FireVfx>();
            FireView.Init(_config.Graph, _config.Scenario.Fire.OriginZone, engine, rt, _map.FirePos);
            Body = _effects.AddComponent<BodyEffects>();
            Body.Init(_platform, rt);
            Audio = _effects.AddComponent<AudioFx>();
            Audio.Init(FireView.transform.localPosition, rt);
            var spray = new GameObject("ExtinguisherStream");
            spray.transform.SetParent(_effects.transform, false);
            _sprayStream = spray.AddComponent<LineRenderer>();
            _sprayStream.sharedMaterial = Materials.Transparent(new Color(0.96f, 0.98f, 1f, 0.64f));
            _sprayStream.useWorldSpace = false;
            _sprayStream.positionCount = 2;
            _sprayStream.startWidth = 0.055f;
            _sprayStream.endWidth = 0.34f;
            _sprayStream.enabled = false;

            var subs = rt.Effects.Subtitles;
            Fire.Ticked += (t, dt) => Smoke.OnTick();
            Fire.CueExposed += cue =>
            {
                var key = cue.ToString().ToLowerInvariant();
                if (subs.TryGetValue(key, out var text)) _say(text);
                if (cue == CueKind.Alarm) Audio.SetAlarm(true);
            };
            Exposure.StageChanged += stage =>
            {
                Body.SetStage(Mathf.Min(stage, 3));
                if (subs.TryGetValue("stage_" + stage, out var text)) _say(text);
            };
            Doors.HandleChecked += (edge, hot) =>
            {
                if (hot) { Body.HotHandle(); Audio.HotHandle(); }
                _say(subs[hot ? "hot_handle" : "cool_handle"]);
            };
            Items.AlarmPressed += () =>
            {
                if (Flow.State == FlowState.Fire)
                {
                    _say(subs["alarm"]);
                    Audio.SetAlarm(true);
                }
                else
                {
                    _say("화재경보 발신기를 눌렀습니다. 지금은 화재 상황이 아닙니다.");
                    Audio.ConfirmAlarmPress();
                }
            };
            Items.TowelWetted += () => _say("수건을 적셨습니다. T로 코·입에 댈 수 있습니다.");
            Items.Sprayed += success =>
            {
                if (success) _say("초기 화재를 진화했습니다. 남은 연기를 피해 대피하세요.");
            };
            Flow.Resetting += () =>
            {
                Smoke.Snap();
                FireView.ResetFire();
                Body.SetStage(0);
                Audio.StopAll();
                _say(null);
                _nearActiveFire = false;
            };
            Flow.StateChanged += (from, to) =>
            {
                if (to == FlowState.Ending || to == FlowState.Report || to == FlowState.Aborted)
                    SetEffects(false);
                else if (to == FlowState.PreFire) SetEffects(true);
            };
            Flow.PausedChanged += paused => SetEffects(!paused && Flow.RunActive);
        }

        /// <summary>Aborted or paused: every effect off (명세서 5장, 10장).</summary>
        private void SetEffects(bool on)
        {
            Smoke.SetVisible(on);
            FireView.SetVisible(on);
            Body.SetVisible(on);
            if (!on)
            {
                Audio.StopAll();
                _sprayStream.enabled = false;
            }
        }

        /// <summary>One frame (v2 L5 4.2): GameFlow → watchdogs → fire → NPCs → recorder → exit.</summary>
        public void Update(float dt, bool networkConnected)
        {
            UpdateExtinguisher(dt);
            Flow.Tick(dt);
            Watchdogs.NetworkConnected = networkConnected;
            Watchdogs.Tick(dt);
            Fire.Update();
            var phase = Fire.Engine.Phase;
            bool nearActiveFire = Flow.State == FlowState.Fire && !Flow.Paused &&
                phase != FirePhase.None && phase != FirePhase.Extinguished &&
                _config.Graph.ZoneAt(_platform.Rig.Head) == _config.Scenario.Fire.OriginZone;
            if (nearActiveFire && !_nearActiveFire) _say("화점 가까이입니다. 즉시 안전한 쪽으로 물러나세요.");
            _nearActiveFire = nearActiveFire;
            Npcs.Update(dt);
            Dialogue.Update(dt);
            if (!Flow.Paused) Recorder.Update(); // ZONE_ENTER into the exit is logged before the run ends
            phase = Fire.Engine.Phase;
            Audio.SetFire(Flow.State == FlowState.Fire && !Flow.Paused &&
                (phase == FirePhase.Initial || phase == FirePhase.Growing || phase == FirePhase.Full));
            if (Flow.State == FlowState.Fire)
            {
                var zone = Recorder.CurrentZone;
                if (zone != null && _config.Graph.IsExit(zone)) Flow.ReachedExit();
            }
        }

        private void UpdateExtinguisher(float dt)
        {
            var camera = _platform.Camera;
            Ray ray = default;
            bool held = _platform.Input is IContinuousSprayInput input && input.SprayHeld &&
                Items.Inventory.HandKind == "extinguisher" && SprayAim.TryResolve(camera, out ray);
            bool aimedAtFire = false;
            Vector3 end = default;
            if (held)
            {
                float range = _config.Fire.ExtinguishRangeM;
                end = ray.GetPoint(range);
                if (Physics.Raycast(ray, out var hit, range, ~0, QueryTriggerInteraction.Collide))
                {
                    end = hit.point;
                    aimedAtFire = hit.collider.GetComponentInParent<InteractTarget>()?.TargetId == ItemInteractions.FireTarget;
                }
            }

            Items.UpdateSpray(held, aimedAtFire, dt);
            Audio.SetSpray(Items.IsSpraying);
            _sprayStream.enabled = Items.IsSpraying;
            if (!Items.IsSpraying) return;
            // The stream leaves a nozzle held lower right of the eye.
            var start = camera.transform.TransformPoint(new Vector3(0.23f, -0.22f, 0.35f));
            _sprayStream.SetPosition(0, _sprayStream.transform.InverseTransformPoint(start));
            _sprayStream.SetPosition(1, _sprayStream.transform.InverseTransformPoint(end));
        }

        /// <summary>The map changes: let go of the platform and take what this engine put into the building out.</summary>
        public void Dispose()
        {
            Gate.Dispose();
            SetEffects(false);
            Recorder.Dispose();
            Npcs.Dispose();
            _effects.SetActive(false); // Destroy waits for the end of the frame
            UnityEngine.Object.Destroy(_effects);
        }
    }
}

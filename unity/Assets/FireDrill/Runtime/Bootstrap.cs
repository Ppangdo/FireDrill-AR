using System;
using System.Collections.Generic;
using System.Linq;
using FireDrill.Core;
using UnityEngine;

namespace FireDrill.Runtime
{
    /// <summary>Overrides for tests and command-line runs. Set before the Bootstrap component wakes.</summary>
    public static class BootstrapOptions
    {
        public static string ConfigDir;
        public static string LogDir;
        public static string Platform;              // default: app_config.platform
        public static string ServerUrl;             // default: app_config.server_url
        public static string DeviceId, DeviceToken; // default: app_config (the phone's server.json, set by the start menu)
        public static bool? Offline;                // default: app_config.offline
        public static string ParticipantCode;       // set → start without waiting for the start button
        public static bool DebugOverlay;            // developer overlay visible from the start (F1 toggles it)
        public static ScenePresentation? Presentation; // default: visible on PC, mobile_runtime.json on "mobile"
        public static Func<ConfigSet, MobileRuntimeConfig, IFloorMapSource> MapSource; // default: zone_graph.json
        public static Dictionary<string, string> PlatformArgs = new Dictionary<string, string>();

        public static void Reset()
        {
            ConfigDir = LogDir = Platform = ServerUrl = DeviceId = DeviceToken = ParticipantCode = null;
            Offline = null;
            DebugOverlay = false;
            Presentation = null;
            MapSource = null;
            PlatformArgs = new Dictionary<string, string>();
        }
    }

    /// <summary>The only object in Bootstrap.unity (명세서 16.2, 14.4), the app shell: loads config, picks the platform
    /// adapter, builds the building and the <see cref="TrainingLifecycle"/>, and connects them to the server, the report
    /// and the screens. The engine modules of the current map live in <see cref="TrainingEngine"/>.</summary>
    public sealed class Bootstrap : MonoBehaviour
    {
        public ConfigSet Config { get; private set; }
        public string ConfigError { get; private set; }
        public BuildingView Building { get; private set; }
        public IFloorMapSource Map => Lifecycle?.Map ?? _firstMap;
        /// <summary>mobile_runtime.json when the platform is "mobile", else null.</summary>
        public MobileRuntimeConfig Mobile { get; private set; }
        public IPlatform Platform { get; private set; }
        /// <summary>I14: how L4 prepares, begins and resets runs.</summary>
        public TrainingLifecycle Lifecycle { get; private set; }
        // Modules of the current map; a map change (Lifecycle.Prepare) replaces them, so read them here every time.
        private TrainingEngine Engine => Lifecycle?.Engine;
        public GameFlow Flow => Engine?.Flow;
        public RunRecorder Recorder => Engine?.Recorder;
        public FireDirector Fire => Engine?.Fire;
        public DoorInteractions Doors => Engine?.Doors;
        public ItemInteractions Items => Engine?.Items;
        public NpcDirector Npcs => Engine?.Npcs;
        public PlayerExposure Exposure => Engine?.Exposure;
        public SmokeRenderer Smoke => Engine?.Smoke;
        public FireVfx FireView => Engine?.FireView;
        public BodyEffects Body => Engine?.Body;
        public AudioFx Audio => Engine?.Audio;
        public DialogueRunner Dialogue => Engine?.Dialogue;
        public ReportController Report { get; private set; }
        public ReportView ReportScreen { get; private set; }
        public UiRoot Ui { get; private set; }
        private DebugOverlay _overlay;
        /// <summary>Current one-line subtitle and when it disappears (realtime).</summary>
        public string Subtitle { get; private set; }
        private float _subtitleUntil;
        public ServerClient Server { get; private set; }
        public EvaluationResult LastEvaluation { get; private set; }
        public string LastRunFile { get; private set; }
        public int LastRunEventCount { get; private set; }

        private IFloorMapSource _firstMap;
        private int _startRequest;        // a cancelled start's late server answer is ignored
        private bool _waitingForStart;
        private bool _bootReady;
        private bool _autoBegin;
        private bool _beginWhenCalibrated; // the platform runs Calibration itself (mobile alignment + standing height)

        private void Awake()
        {
            var platformName = BootstrapOptions.Platform;
            Scenario defaultScenario;
            try
            {
                var configDir = BootstrapOptions.ConfigDir ?? (PackedConfig.NeedsUnpack ? PackedConfig.Unpack() : null);
                Config = ConfigSet.Load(configDir);
                defaultScenario = Config.Scenario;
                platformName ??= Config.App.Platform;
                if (platformName == "mobile") Mobile = MobileRuntimeConfig.Load(Config.Directory);
                _firstMap = BootstrapOptions.MapSource?.Invoke(Config, Mobile) ?? new ConfigFloorMapSource(Config, Mobile?.Alignment);
                // Every module reads Config.Graph and Config.Scenario: a registered floor map replaces them there.
                if (!ReferenceEquals(_firstMap.Graph, Config.Graph) || _firstMap.Scenario != null)
                    Config.UseFloorMap(_firstMap.Graph, _firstMap.Scenario, _firstMap.Scenario?.Id);
            }
            catch (Exception e)
            {
                ConfigError = e.Message;
                Debug.LogError("[FireDrill] config error: " + e.Message);
                gameObject.AddComponent<DebugOverlay>().Init(this);
                return;
            }
            var app = Config.App;
            if (BootstrapOptions.ServerUrl != null) app.ServerUrl = BootstrapOptions.ServerUrl;
            if (BootstrapOptions.DeviceId != null) app.DeviceId = BootstrapOptions.DeviceId;
            if (BootstrapOptions.DeviceToken != null) app.DeviceToken = BootstrapOptions.DeviceToken;
            if (BootstrapOptions.Offline.HasValue) app.Offline = BootstrapOptions.Offline.Value;
            var rt = Config.Runtime;

            Font signFont = null;
            if (Font.GetOSInstalledFontNames().Contains(rt.Ui.FallbackOsFont))
                signFont = Font.CreateDynamicFontFromOSFont(rt.Ui.FallbackOsFont, rt.Ui.FontSamplingPt);
            var presentation = BootstrapOptions.Presentation ?? Mobile?.Presentation ?? ScenePresentation.Visible;
            Building = SceneBuilder.Build(_firstMap.Graph, rt.Scene, transform, signFont, presentation, _firstMap.DoorGapSnapM);
            Platform = PlatformRegistry.Create(platformName, new PlatformContext
            {
                Config = Config, Parent = transform, Building = Building, Map = _firstMap, Mobile = Mobile,
                Args = BootstrapOptions.PlatformArgs,
            });
            Server = new ServerClient(app, rt.Network, rt.Flow.RunCreateWaitS);
            Lifecycle = new TrainingLifecycle(Config, defaultScenario, Platform, _firstMap,
                map => new TrainingEngine(Config, map, Building, Platform, Server, BootstrapOptions.LogDir, Say),
                map => SceneBuilder.Rebuild(Building, map.Graph, rt.Scene, signFont, presentation, map.DoorGapSnapM));
            BuildReport();
            var uiGo = new GameObject("UiRoot");
            uiGo.transform.SetParent(transform, false);
            Ui = uiGo.AddComponent<UiRoot>();
            Ui.Init(this);
            Platform.ChoiceKey += i =>
            {
                if (Npcs.Talking != null) Npcs.ChooseIndex(i);
                else Dialogue?.ChooseIndex(i);
            };
            Platform.DebugToggle += () => { if (_overlay != null) _overlay.enabled = !_overlay.enabled; };

            Server.AbortReceived += (by, reason) => Engine.Gate.Raise(new Intent(IntentKind.Abort, by: by, reason: reason));
            // PC (명세서 10장): a silent server pauses the run. On the phone it never does (v2 L5 4.7): see Update.
            Server.WatchdogChanged += silent => { if (Mobile == null) Flow.SetPaused(PauseReason.ServerDisconnected, silent); };
            Server.StatusProvider = Status;
            Lifecycle.RunEnded += OnRunEnded;
            Lifecycle.EngineChanged += Connect;
            Connect(Engine);

            _overlay = gameObject.AddComponent<DebugOverlay>();
            _overlay.Init(this);
            _overlay.enabled = BootstrapOptions.DebugOverlay; // F1 shows it (developer view)

            Server.CheckHealth(online =>
            {
                Debug.Log($"[FireDrill] server {(online ? "online" : "offline")} ({app.ServerUrl}) llm={Server.Llm}");
                _bootReady = true; // continue in Update so every component has run Start()
            });
        }

        /// <summary>The shell's side of an engine: log upload, state changes, report screen.</summary>
        private void Connect(TrainingEngine engine)
        {
            engine.Recorder.Appended += Server.Enqueue;
            engine.Flow.StateChanged += OnStateChanged;
            engine.Flow.StartCancelled += () =>
            {
                _startRequest++;
                if (!(Platform is IPlatformCalibration)) _waitingForStart = true; // PC: back to the start screen
            };
        }

        private void BuildReport()
        {
            Report = new ReportController(Config.Evaluation, Server);
            var go = new GameObject("ReportView");
            go.transform.SetParent(transform, false);
            ReportScreen = go.AddComponent<ReportView>();
            ReportScreen.Init(Config);
            Report.Changed += ReportScreen.OnModelChanged;
            ReportScreen.RetryClicked += () => Flow.Retry();
            ReportScreen.QuitClicked += Quit;
        }

        public static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// <summary>One-line subtitle for subtitle_s (16.11); null clears it.</summary>
        public void Say(string text)
        {
            Subtitle = text;
            _subtitleUntil = Time.realtimeSinceStartup + Config.Runtime.Effects.SubtitleS;
        }

        private void OnStateChanged(FlowState from, FlowState to)
        {
            Debug.Log($"[FireDrill] {from} -> {to} (t={Flow.T:0.0})");
            if (to == FlowState.Report && Report.Current != null) ReportScreen.Show(Report.Current);
            else if (from == FlowState.Report || to == FlowState.Aborted) ReportScreen.Hide();
            if (from == FlowState.Boot && to == FlowState.Calibration)
            {
                if (BootstrapOptions.ParticipantCode != null) _autoBegin = true; // next frame: no nested state changes
                else if (Platform is IPlatformCalibration) _beginWhenCalibrated = true;
                else _waitingForStart = true;
            }
        }

        /// <summary>Start button (or test option): participant code → session → first run.</summary>
        public void Begin(string participantCode, bool startAtPreFire = false)
        {
            _waitingForStart = false;
            int request = ++_startRequest;
            Server.CreateSession(participantCode, _ =>
            {
                if (request != _startRequest) return; // stopped meanwhile
                if (startAtPreFire || (BootstrapOptions.PlatformArgs.TryGetValue("start", out var s) && s == "prefire"))
                    Flow.StartAtPreFire();
                else Flow.CalibrationDone();
            });
        }

        public bool WaitingForStart => _waitingForStart;

        /// <summary>Right after RUN_END: result to the server, score and template report on screen.</summary>
        private void OnRunEnded(Outcome outcome, EvaluationResult result)
        {
            LastRunFile = Recorder.FilePath;
            LastRunEventCount = Recorder.Events.Count;
            LastEvaluation = result;
            var npcResults = Npcs.FinishRun(outcome);
            if (result == null) { Server.Outbox?.Close(Flow.RunId, null); Server.Flush(); return; }
            Server.Finish(Flow.RunId, result.Outcome, result);
            if (Server.Outbox != null) return; // phone app: its own result screen, and the outbox asks for the sentences
            // Server sentences replace the template when they arrive (명세서 8장). No report after an abort.
            if (result.Outcome == Outcome.Aborted) return;
            Report.Start(Flow.RunId, Flow.Attempt, result, Flow.FireT);
            Report.Current.NpcResults = npcResults.Select(kv => (Npcs.Agents[kv.Key].Name, kv.Value)).ToList();
        }

        private DeviceStatus? Status()
        {
            if (Flow == null) return null;
            var head = Platform.Rig.Head;
            return new DeviceStatus(Flow.RunActive ? Flow.RunId : null, Flow.State.ToString(), Flow.T,
                                    Recorder.CurrentZone ?? Config.Graph.ZoneAt(head), Exposure.Fed, Exposure.Stage);
        }

        private void Update()
        {
            if (Flow == null) return;
            Server.Update(Time.unscaledDeltaTime);
            if (_bootReady && Flow.State == FlowState.Boot) Flow.BootDone();
            else if (Lifecycle.Driven) _waitingForStart = _autoBegin = _beginWhenCalibrated = false; // L4 starts the runs
            else if (_autoBegin) { _autoBegin = false; Begin(BootstrapOptions.ParticipantCode); }
            else if (_beginWhenCalibrated && Flow.State == FlowState.Calibration &&
                     Platform is IPlatformCalibration cal && cal.CalibrationDone)
            {
                _beginWhenCalibrated = false;
                Begin(cal.ParticipantCode);
            }
            // Until the phone app shell reports its own connection (I14): a run the server does not know has none to lose.
            if (Mobile != null && !Lifecycle.Driven)
                Lifecycle.NetworkConnected = Server.IsLocalRun(Flow.RunId) || Server.LinkAlive;
            Lifecycle.Update(Time.deltaTime);
            bool playing = Flow.State == FlowState.Tutorial || Flow.State == FlowState.PreFire || Flow.State == FlowState.Fire;
            Platform.UiFocus = !playing || Flow.Paused || Ui.WantsCursor;
            if (Subtitle != null && Time.realtimeSinceStartup > _subtitleUntil) Subtitle = null;
            Platform.InputEnabled = playing && !Flow.Paused;
        }

        private void OnDestroy()
        {
            Lifecycle?.Dispose();
            Server?.Dispose();
        }
    }
}

using System;
using System.IO;
using System.Linq;
using FireDrill.Core;
using FireDrill.Platform.Mobile.Maps;
using FireDrill.Platform.Mobile.Net;
using FireDrill.Runtime;
using UnityEngine;

namespace FireDrill.Platform.Mobile.App
{
    /// <summary>
    /// The phone app on a downloaded map (L4 4.1, 4.2): menu, A/B alignment, student number, run reservation, wearing
    /// checks, training, end, result, next student. The scene and the AR session stay, so the alignment is kept from one
    /// student to the next. Only here are sessions and runs made (I12), the engine's lifecycle driven (I14) and smoke
    /// values received (I15). MobilePlatform keeps the wearing checks and tells this class what happened; the screens in
    /// the instructor's hand are HandheldScreens.
    /// </summary>
    public sealed class PhoneShell : MonoBehaviour
    {
        /// <summary>A run reserved on the server for the student who is about to train.</summary>
        sealed class Reservation
        {
            public string RunId, SessionId;
            public ServerSmokeSource Smoke;
            public double Deadline;   // the calculator must be ready by then
            public bool Started;      // RUN_START is logged: it can only be ended now, not cancelled
        }

        public enum Check { Walk, Lens, Doors }

        /// <summary>What the result screen shows about the last run.</summary>
        public sealed class RunResult
        {
            public string RunId;
            public Outcome Outcome;
            /// <summary>Null when the run could not be evaluated.</summary>
            public EvaluationResult Evaluation;
            /// <summary>Template sentences, replaced by the server's when they come.</summary>
            public ReportText Text;
        }

        MobilePlatform _platform;
        Bootstrap _boot;
        MobileRuntimeConfig _cfg;
        SmokeLink _link;
        HandheldScreens _screens;
        internal HandheldScreens Screens => _screens;
        Reservation _run;
        int _request;                 // answers of an older request are ignored
        Check? _afterAlign;           // what the alignment was started for; null = training
        Check? _check;                // the field check that is on
        int _doorsAlignment;          // the alignment Doors was measured on
        float _lostS;                 // tracking lost in the case before the run (s)
        bool _wasLinked;

        public PhoneFlow Flow { get; } = new PhoneFlow();
        public PhoneState State => Flow.State;
        public StudentNumber Student { get; set; }
        /// <summary>Why the last step did not work, for the screen in the hand ("" = nothing).</summary>
        public string Message { get; private set; } = "";
        public RunResult Result { get; private set; }
        /// <summary>The door position check that is on or was last on.</summary>
        public DoorErrorCheck Doors { get; private set; }
        public string RunId => _run?.RunId;
        /// <summary>I15 values of the reserved or running run.</summary>
        public ServerSmokeSource Smoke => _run?.Smoke;
        public ServerClient Server => _boot.Server;
        public MobileRuntimeConfig Config => _cfg;
        public Bootstrap Boot => _boot;
        public MobilePlatform Platform => _platform;
        public BundleFloorMapSource Map => _boot.Map as BundleFloorMapSource;
        /// <summary>Phone battery 0..1, below 0 = unknown (tests replace it).</summary>
        public Func<float> Battery { get; set; } = () => SystemInfo.batteryLevel;

        internal void Init(MobilePlatform platform, MobileRuntimeConfig cfg)
        {
            _platform = platform;
            _cfg = cfg;
            Flow.Changed += (from, to) =>
            {
                Debug.Log($"[FireDrill] phone {from} -> {to}");
                _platform.Diag?.Write("phase", new { From = FireDrillJson.EnumName(from), To = FireDrillJson.EnumName(to) });
            };
        }

        void Start()
        {
            _boot = GetComponentInParent<Bootstrap>();
            var runs = Path.Combine(BootstrapOptions.LogDir ?? Application.persistentDataPath, "runs"); // RunRecorder's folder
            Server.UseOutbox(new RunOutbox(runs));
            Server.StatusProvider = Status;
            Server.AbortReceived += OnServerAbort;
            Server.Reported += OnReported;
            _boot.Lifecycle.RunEnded += OnRunEnded;
            _link = new SmokeLink(Server);
            _screens = new HandheldScreens(this);
        }

        void OnDestroy() => _link?.Dispose();

        // ---- in the hand -----------------------------------------------------------------------------------------

        public bool Aligned => _platform.AlignmentState != AlignmentState.None;

        /// <summary>Menu: "training", or "next student" on the result screen.</summary>
        public void StartTraining()
        {
            _afterAlign = null;
            Go(Aligned ? PhoneState.Student : PhoneState.Align);
        }

        public void StartCheck(Check check)
        {
            _afterAlign = check;
            if (Aligned) BeginCheck();
            else Go(PhoneState.Align);
        }

        public void Realign()
        {
            _platform.DropAlignment();
            _afterAlign = null;
            Go(PhoneState.Align);
        }

        public void ToMenu()
        {
            Message = "";
            Go(PhoneState.Menu);
        }

        /// <summary>Another map: back to the map list. Unsent runs stay on disk and are sent from there.</summary>
        public void ChangeMap()
        {
            if (State == PhoneState.Menu) _platform.GoToMenu?.Invoke();
        }

        public void NextStudent()
        {
            Student = Student.Next(_cfg.Participant);
            StartTraining();
        }

        /// <summary>A and B were accepted (MobilePlatform).</summary>
        internal void OnPlaced()
        {
            if (State != PhoneState.Align) return;
            if (_afterAlign.HasValue) BeginCheck();
            else Go(PhoneState.Student);
        }

        /// <summary>Why no training can start now, or null (L4 7.1).</summary>
        public string Blocked()
        {
            if (!_platform.VolumeKeysAvailable) return "볼륨 키를 읽을 수 없습니다. 멈출 방법이 없어 훈련을 시작하지 않습니다.";
            float battery = Battery();
            int min = _cfg.Device?.MinBatteryPct ?? 0;
            if (battery >= 0 && battery * 100f < min) return $"배터리가 {battery * 100f:0}%입니다. {min}% 이상 충전하세요.";
            if (!Server.Online) return "서버 없음: 훈련은 서버가 있어야 시작합니다.";
            return null;
        }

        /// <summary>The instructor confirmed the student number: session, run, engine, smoke calculator (I12, I14, I15).</summary>
        public void Reserve()
        {
            if (State != PhoneState.Student) return;
            Message = !Student.InRange(_cfg.Participant) ? "학년, 반, 번호를 모두 고르세요." : Blocked() ?? "";
            if (Message.Length > 0) return;
            if (!Go(PhoneState.Reserve)) return;
            int request = ++_request;
            Message = "서버에 훈련을 예약하는 중…";
            var map = Map;
            var body = new CreateSessionRequestV2
            {
                FloorMapId = map.Map.FloorMapId, FloorMapVersion = map.Map.Version,
                ParticipantCode = Student.Code, DeviceId = _boot.Config.App.DeviceId,
            };
            Server.CreateSession(body, (session, failure) =>
            {
                if (request != _request) return;
                if (failure != null) { BackToStudent(failure.Message); return; }
                string sid = session.SessionId.ToString();
                Server.CreateRun(sid, map.Scenario.Id, 1, (run, refused) =>
                {
                    if (request != _request)
                    {
                        if (run != null) Server.CancelRun(run.RunId.ToString(), "cancelled_on_phone"); // the answer came after "cancel"
                        return;
                    }
                    if (refused != null) { BackToStudent(refused.Message); return; }
                    Reserved(run.RunId.ToString(), sid, map);
                });
            });
        }

        void Reserved(string runId, string sessionId, BundleFloorMapSource map)
        {
            _run = new Reservation
            {
                RunId = runId, SessionId = sessionId, Smoke = _link.Open(runId),
                Deadline = Time.realtimeSinceStartupAsDouble + _cfg.Smoke.ReadyTimeoutS,
            };
            var doors = map.Graph.Edges.Where(e => e.Type == EdgeType.Door).Select(e => e.Id).ToList();
            var ready = _boot.Lifecycle.Prepare(map, new RunContext(runId, 1, map.Map.FloorMapId, map.Map.Version, map.Scenario.Id, doors, _run.Smoke));
            if (!ready.Ok) GiveBack("prepare_" + ready.Reason, $"이 맵으로 훈련을 준비하지 못했습니다 ({ready.Reason}).");
            else Message = "연기 계산기가 준비되기를 기다리는 중…";
        }

        /// <summary>"Cancel" on the reservation screen.</summary>
        public void CancelReserve()
        {
            if (State == PhoneState.Reserve) GiveBack("cancelled_on_phone", "예약을 취소했습니다.");
        }

        void GiveBack(string reason, string message)
        {
            CancelRun(reason);
            BackToStudent(message);
        }

        void BackToStudent(string message)
        {
            Message = message;
            Go(PhoneState.Student);
        }

        /// <summary>The reservation is given back: the map is free again. Not after RUN_START.</summary>
        void CancelRun(string reason)
        {
            _request++;
            if (_run == null || _run.Started) return;
            Server.CancelRun(_run.RunId, reason);
            _link.Close();
            _run = null;
        }

        /// <summary>I15 smoke_ready.reason in words.</summary>
        static string SmokeProblem(string reason)
        {
            switch (reason)
            {
                case "no_calculator": return "서버 PC에서 연기 계산기를 켜 주세요.";
                case "preparing": return "연기 계산기가 맵을 읽는 중입니다.";
                case "busy": return "연기 계산기가 다른 훈련을 계산하고 있습니다.";
                case "map_failed": return "연기 계산기가 이 맵을 계산하지 못합니다. 맵을 확인하세요.";
                default: return "연기 계산기가 준비되지 않았습니다.";
            }
        }

        void UpdateReserve()
        {
            if (_run == null) return; // still asking the server
            var smoke = _run.Smoke;
            if (smoke.Ready)
            {
                Message = "";
                _platform.NewWearer();
                Go(PhoneState.PutOn);
                _platform.BeginWearing();
            }
            else if (smoke.NotReadyReason != null && smoke.NotReadyReason != "preparing")
                GiveBack("smoke_" + smoke.NotReadyReason, SmokeProblem(smoke.NotReadyReason));
            else if (Time.realtimeSinceStartupAsDouble > _run.Deadline)
                GiveBack("smoke_timeout", Server.WsConnected
                    ? $"연기 계산기가 {_cfg.Smoke.ReadyTimeoutS:0}초 안에 준비되지 않았습니다."
                    : "서버와 실시간 연결(WebSocket)이 되지 않습니다. Wi-Fi를 확인하세요.");
        }

        // ---- in the case (called by MobilePlatform) ----------------------------------------------------------------

        internal void OnWearStep(WearStep step)
        {
            if (_check.HasValue) { if (step == WearStep.Off && _platform.Wearing) Go(PhoneState.AlignLost); return; }
            if (!Flow.WornBeforeRun) return;
            switch (step)
            {
                case WearStep.Off:
                    if (!_platform.Wearing) return;
                    CancelRun(_lostS > 0 ? "tracking_lost" : "align_lost");
                    Go(PhoneState.AlignLost);
                    break;
                case WearStep.LensFit: Go(PhoneState.LensFit); break;
                case WearStep.Standing: Go(PhoneState.Standing); break;
                case WearStep.DoorCheck: Go(PhoneState.DoorCheck); break;
                case WearStep.Briefing: Go(PhoneState.Briefing); break;
            }
        }

        /// <summary>Volume + on the briefing: RUN_START. False = not now, <see cref="BriefingNote"/> says why.</summary>
        internal bool BeginTraining()
        {
            if (State != PhoneState.Briefing || _run == null) return false;
            BriefingNote = !Server.LinkAlive ? "서버 연결을 기다리는 중입니다. 잠시 뒤 다시 누르세요."
                         : !_run.Smoke.Ready ? SmokeProblem(_run.Smoke.NotReadyReason) + " 잠시 뒤 다시 누르세요." : "";
            if (BriefingNote.Length > 0) return false;
            var map = Map.Map;
            Server.Outbox.Begin(_run.RunId, _run.SessionId, map.FloorMapId, map.Version); // before RUN_START is logged
            var begun = _boot.Lifecycle.Begin();
            if (!begun.Ok)
            {
                Server.Outbox.Drop(_run.RunId);
                BriefingNote = begun.Reason == "not_ready" ? "위치를 다시 찾는 중입니다. 잠시 뒤 다시 누르세요." : $"시작하지 못했습니다 ({begun.Reason}).";
                return false;
            }
            _run.Started = true;
            Result = null;
            Go(PhoneState.Training);
            return true;
        }

        /// <summary>Why volume + did not start the run ("" = nothing).</summary>
        public string BriefingNote { get; private set; } = "";

        void OnRunEnded(Outcome outcome, EvaluationResult evaluation)
        {
            if (_run == null || !_run.Started) return;
            Result = new RunResult
            {
                RunId = _run.RunId, Outcome = outcome, Evaluation = evaluation,
                Text = evaluation != null && outcome != Outcome.Aborted ? Evaluator.TemplateReport(evaluation, _boot.Config.Evaluation) : null,
            };
        }

        void OnReported(string runId, ReportResponse report)
        {
            if (Result?.Text == null || Result.RunId != runId || report.Report == null) return;
            if (ReportController.SameItems(report.Report, Result.Text)) Result.Text = report.Report;
        }

        /// <summary>The instructor's page, or the server closing the run. A run on is ended by the engine (Bootstrap raises
        /// the intent); before RUN_START the reservation ends here, without a question.</summary>
        void OnServerAbort(AbortBy by, AbortReason reason)
        {
            if (_check.HasValue) return;
            if (State == PhoneState.Reserve) GiveBack("staff_request", "교관 화면에서 훈련을 멈췄습니다.");
            else if (Flow.WornBeforeRun) { CancelRun(by == AbortBy.Staff ? "staff_request" : "network"); _platform.ShowEnd(); }
        }

        /// <summary>The end screen came up: the run ended, or the trainee or the instructor stopped.</summary>
        internal void OnEnd()
        {
            CancelRun("trainee_request"); // not after RUN_START
            Go(PhoneState.End);
            // The engine gave up waiting for the tracking: the map is not trusted any more (L4 4.6).
            if (HasResult && !_platform.TrackedSpace.Tracking) _platform.DropAlignment();
        }

        /// <summary>Walk check or lens tuning, no training.</summary>
        public bool CheckOn => _check.HasValue;
        /// <summary>The run had begun, so there is something to show after the end screen.</summary>
        public bool HasResult => _run != null && _run.Started;

        /// <summary>The phone is out of the case again.</summary>
        internal void OnEndLeft()
        {
            _boot.Lifecycle.ResetForNextRun(); // engine, objects, NPCs and smoke back to their first state
            if (_check.HasValue)
            {
                _platform.EndWalkCheck();
                _check = null;
                Go(PhoneState.Menu);
                return;
            }
            bool result = HasResult;
            _link.Close();
            _run = null;
            if (result) Go(PhoneState.Result);
            else { Message = "훈련을 시작하기 전에 멈췄습니다."; StartTraining(); } // the same student again
        }

        internal void OnAlignLostLeft() => Go(PhoneState.Align);

        /// <summary>A touch may leave the alignment-lost screen only when it is really that screen: with a run on, the
        /// engine ends it first.</summary>
        internal bool AlignLostOpen => State == PhoneState.AlignLost;

        // ---- field check -------------------------------------------------------------------------------------------

        void BeginCheck()
        {
            _check = _afterAlign;
            if (!Go(PhoneState.FieldCheck)) { _check = null; return; }
            Message = "";
            if (_check == Check.Doors) { BeginDoors(); return; }
            _platform.NewWearer();
            if (_check == Check.Walk) _platform.BeginWalkCheck();
            _platform.BeginWearing(tuneLens: _check == Check.Lens);
        }

        /// <summary>Door positions, phone in the hand. Another alignment starts a new file.</summary>
        void BeginDoors()
        {
            if (Doors == null || _doorsAlignment != _platform.Alignment)
            {
                Doors = new DoorErrorCheck(Map.Map, _cfg.Alignment.MinAnchorToDoorM, _platform.Alignment, SystemInfo.deviceModel,
                    Path.Combine(BootstrapOptions.LogDir ?? Application.persistentDataPath, "field_checks"), DateTime.Now);
                _doorsAlignment = _platform.Alignment;
            }
            _platform.SwallowTouch(); // the finger is still on the menu's button
            var root = _platform.BuildingRoot.InverseTransformPoint(_platform.Aim.origin);
            Doors.ChooseNearest(new Vec3(root.x, root.y, root.z));
        }

        public bool DoorsOn => _check == Check.Doors;

        public void EndDoors()
        {
            if (!DoorsOn) return;
            _check = null;
            _platform.ShowDoorErrors(false, false);
            ToMenu();
        }

        void UpdateDoors()
        {
            if (!Aligned)
            {
                _check = null;
                _afterAlign = Check.Doors;
                _platform.ShowDoorErrors(false, false);
                Go(PhoneState.Align);
                return;
            }
            var next = Doors.Next;
            _platform.ShowDoorErrors(true, next == null || next == FloorCheckPoint.JambLeft);
            if (_platform.TappedBesideButtons()) MeasureDoor(_platform.Aim);
        }

        /// <summary>The crosshair is on the asked point of the real door. <paramref name="aim"/> is a ray in the world.</summary>
        internal void MeasureDoor(Ray aim)
        {
            if (!DoorsOn || !Doors.Next.HasValue) return;
            if (!_platform.TrackedSpace.Tracking) { Message = "위치를 다시 찾는 중입니다. 폰을 천천히 움직이세요."; return; }
            var root = _platform.BuildingRoot;
            var (door, point) = (Doors.Door, Doors.Next.Value);
            Vector3 World(Vec3 v) => root.TransformPoint(new Vector3(v.X, v.Y, v.Z));
            bool upright = DoorErrorCheck.OnDoorPlane(point);
            var left = World(door.JambLeft);
            var plane = upright ? new Plane(Vector3.Cross(World(door.JambRight) - left, Vector3.up).normalized, left) : new Plane(Vector3.up, left);
            if (!plane.Raycast(aim, out float range) || range > _cfg.Camera.FarClipM)
            {
                Message = upright ? "문을 정면으로 보고 다시 겨누세요." : "문틀이 바닥에 닿는 곳에 + 를 맞추세요.";
                return;
            }
            var p = root.InverseTransformPoint(aim.GetPoint(range));
            var mark = Doors.Measure(new Vec3(p.x, p.y, p.z), DateTime.Now);
            Message = Doors.SaveProblem.Length > 0 ? Doors.SaveProblem : $"{FloorMapLabels.Of(point)}: {mark.ErrorCm:F1} cm";
            _platform.Diag?.Write("door_error", new { Alignment = _platform.Alignment, Target = mark.Target, Point = point, mark.ErrorCm, mark.NearAnchor });
        }

        // ---- every frame -------------------------------------------------------------------------------------------

        void Update()
        {
            if (_boot == null || _boot.Lifecycle == null) return;
            _boot.Lifecycle.NetworkConnected = Server.LinkAlive;
            if (Server.WsConnected != _wasLinked)
            {
                _wasLinked = Server.WsConnected;
                _platform.Diag?.Write("net", new { Ws = _wasLinked, Server = FireDrillJson.EnumName(Server.Mode), Error = _wasLinked ? null : Server.LastError });
            }
            if (State == PhoneState.Reserve) UpdateReserve();
            else if (DoorsOn) UpdateDoors();
            else if (_check == Check.Lens && State == PhoneState.FieldCheck && _platform.Wearing && !_platform.LensTuning.Active)
                _platform.ShowEnd(); // saved: out of the case
            UpdateTrackingBeforeRun();
        }

        /// <summary>L4 4.6: before RUN_START nobody else watches how long the tracking is lost.</summary>
        void UpdateTrackingBeforeRun()
        {
            if (!Flow.WornBeforeRun || _platform.TrackedSpace.Tracking) { _lostS = 0; return; }
            _lostS += Time.unscaledDeltaTime;
            if (_lostS > _boot.Config.Runtime.Tracking.LostGraceS) _platform.DropAlignment();
        }

        DeviceStatus? Status()
        {
            var flow = _boot.Flow;
            // The run id goes out from the reservation on, so the server knows the run is still wanted (runs.stale_s).
            string run = _run == null || (_run.Started && !flow.RunActive) ? null : _run.RunId;
            return new DeviceStatus(run, flow.State.ToString(), flow.T,
                                    _boot.Recorder.CurrentZone ?? _boot.Config.Graph.ZoneAt(_platform.Head), _boot.Exposure.Fed, _boot.Exposure.Stage,
                                    PhoneFlow.Phase(State, _platform.AbortConfirmOpen, !_platform.TrackedSpace.Tracking));
        }

        /// <summary>Small line in the corner of the worn view: the run goes on, but something is not connected.</summary>
        public string Corner
        {
            get
            {
                if (State != PhoneState.Training) return "";
                if (!Server.LinkAlive) return "서버 연결 끊김";
                var last = Smoke?.LastStateAt;
                return _boot.Flow.State == FlowState.Fire && !_boot.Flow.Paused && last.HasValue &&
                       Time.realtimeSinceStartupAsDouble - last.Value > _boot.Config.Runtime.Network.WsPingTimeoutS ? "연기 연결 끊김" : "";
            }
        }

        /// <summary>Where the last run's data is, for the result screen.</summary>
        public string UploadLine
        {
            get
            {
                var left = Result == null ? null : Server.Outbox.Find(Result.RunId);
                if (left == null) return "서버에 저장했습니다.";
                if (left.Rejected != null) return "서버가 결과를 받지 않았습니다. 폰에 그대로 있습니다. 선생님이 확인하세요.";
                if (left.ReportRequested) return "서버에 저장했습니다. 총평 문장을 기다리는 중…";
                return (Server.Online ? "서버로 보내는 중…" : "서버에 닿지 않습니다. 다시 이어지면 보냅니다.") + $" (남은 기록 {left.Unsent}개)";
            }
        }

        bool Go(PhoneState to)
        {
            if (Flow.Go(to))
            {
                if (to == PhoneState.Briefing) BriefingNote = "";
                if (to == PhoneState.Align) _platform.SwallowTouch(); // the finger is still on a button
                return true;
            }
            Debug.LogError($"[FireDrill] phone: {State} cannot be followed by {to}");
            return false;
        }

        void OnGUI()
        {
            if (_platform.Wearing || _screens == null) return;
            _screens.Draw(Screen.width, Screen.height);
        }

        /// <summary>A point (GUI units) on one of this screen's buttons: no floor tap.</summary>
        internal bool OnButton(Vector2 gui) => _screens != null && _screens.OnButton(gui);
    }
}

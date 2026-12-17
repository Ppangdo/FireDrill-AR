using System;
using System.IO;
using FireDrill.Core;
using FireDrill.Core.Hands;
using FireDrill.Runtime;
using UnityEngine;

namespace FireDrill.Platform.Mobile
{
    /// <summary>Diagnostic log and the walk accuracy check (SPEC_MOBILE 8, 4.6; contracts/schemas/diag_event.schema.json).
    ///  - Log: persistentDataPath/diag/{session}.jsonl (PlatformArgs["diag_dir"] overrides the folder). Alignment,
    ///    door checks, tracking changes, wearing steps and flow/pause changes as they happen; a walking sample every
    ///    diag.sample_interval_s (camera pose in building and tracking coordinates, walked distance); hand values every
    ///    diag.hand_sample_interval_s while a hand is seen in training, and every hand action. Never read by the
    ///    evaluation.
    ///  - Walk check (PlatformArgs["walk_check"] = "on", the menu's "Walk accuracy" button): the wearing checks run as
    ///    usual but training never starts. Once aligned, every registered door outline and handle dot stays on, and a
    ///    short VOL+ (worn) or the Record button (in the hand) writes a "mark": time, pose and distance walked at that
    ///    point. A helper measures the outline-to-real-corner distances with a tape at each mark;
    ///    scripts/walk_accuracy_summary.py joins them with the marks (4.6: 3 places × 3 points, mean ≤ 30 cm).</summary>
    public sealed partial class MobilePlatform
    {
        private DiagLog _diag;
        private WalkMeter _walk;
        private double _nextSample, _nextHandSample;
        private bool _diagTracking;
        private string _lossWhy = "";
        private bool _flowHooked;
        private bool _walkCheck;
        private int _marks;
        private double _confirmWalkedM, _confirmT;
        // Frame rate between samples (SPEC_MOBILE 11: mean 30 fps or more over the whole run).
        private int _frames;
        private double _framesSince = -1;
        private float _slowestFrameS;
        private bool _frameStatsStale; // set while the app was paused: restart the count at the next frame

        /// <summary>The open diagnostic log, or null (diag disabled, or the file could not be made).</summary>
        public DiagLog Diag => _diag != null && _diag.Open ? _diag : null;
        /// <summary>Path of the diagnostic log file, or null.</summary>
        public string DiagPath { get; private set; }
        /// <summary>Walk accuracy check (no training run, marks instead).</summary>
        public bool WalkCheck => _walkCheck;
        /// <summary>Marks recorded in this walk check.</summary>
        public int Marks => _marks;
        /// <summary>Metres walked since the app started this scene (horizontal, sway and jumps left out).</summary>
        public double WalkedM => _walk?.TotalM ?? 0.0;

        private static double Now => Time.realtimeSinceStartupAsDouble;

        private void InitDiag(PlatformContext ctx)
        {
            _walkCheck = ctx.Args != null && ctx.Args.TryGetValue("walk_check", out var wc) && wc == "on";
            if (_walkCheck) _briefed = true; // no training follows: the safety briefing is for the run
            var cfg = _cfg.Diag;
            _walk = new WalkMeter(cfg?.WalkMinStepM ?? 0f, _cfg.DoorCrossing.MaxStepM, _cfg.DoorCrossing.MaxSpeedMps);
            if (cfg == null || !cfg.Enabled) return;
            string session = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            try
            {
                string dir = ctx.Args != null && ctx.Args.TryGetValue("diag_dir", out var d) && !string.IsNullOrEmpty(d)
                    ? d : Path.Combine(Application.persistentDataPath, "diag");
                Directory.CreateDirectory(dir);
                DiagPath = Path.Combine(dir, session + ".jsonl");
                // Two scenes started within one second (menu → walk check → menu → training) get their own files.
                string stamp = session;
                for (int n = 2; File.Exists(DiagPath); n++)
                {
                    session = stamp + "-" + n;
                    DiagPath = Path.Combine(dir, session + ".jsonl");
                }
                var writer = new StreamWriter(DiagPath, append: false, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
                _diag = new DiagLog(writer, session, () => Now);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[FireDrill] diagnostic log off: " + e.Message);
                DiagPath = null;
                return;
            }
            int doors = 0, handles = 0;
            foreach (var e in _map.Graph.Edges)
            {
                if (e.Type == EdgeType.Door) doors++;
                if (e.Handle.HasValue) handles++;
            }
            _diag.Write("session", new
            {
                AppVersion = Application.version,
                Device = SystemInfo.deviceModel,
                BuildingId = _map.Graph.Data.BuildingId, // Scenario is null for the packaged demo building
                Wearable = _wearable,
                WalkCheck = _walkCheck,
                MountOffsetM = MountOffsetM,
                Doors = doors,
                Handles = handles,
                SampleIntervalS = cfg.SampleIntervalS,
            });
            Debug.Log($"[FireDrill] diagnostic log {DiagPath}" + (_walkCheck ? " (walk check)" : ""));
        }

        /// <summary>Every frame from Update: tracking edges, walked distance, the timed walking sample, flow hooks and the
        /// walk check outlines. <paramref name="world"/> = tracked camera pose, null while not tracking.</summary>
        private void DiagTick(Pose? world)
        {
            bool tracking = world.HasValue;
            if (tracking != _diagTracking)
            {
                _diagTracking = tracking;
                Diag?.Write("track", new { Tracking = tracking, Reason = tracking ? "tracking" : _lossWhy });
            }
            if (tracking)
            {
                var p = world.Value.position;
                var jump = _walk.Observe(new Vec3(p.x, p.y, p.z), Now);
                if (jump.HasValue)
                {
                    Debug.Log($"[FireDrill] mobile tracking jump {jump.Value:0.00} m");
                    Diag?.Write("jump", new { DistM = R(jump.Value), World = R(p), WalkedM = R(WalkedM) });
                }
            }
            else _walk.Break();

            HookFlow();
            if (_walkCheck && _space.Ready && _outlines != null && !_outlines.activeSelf) _outlines.SetActive(true);

            if (_frameStatsStale)
            {
                // First frame after a pause: its delta is the time away, not a slow frame.
                _frameStatsStale = false;
                _frames = 0;
                _framesSince = Now;
                _slowestFrameS = 0f;
            }
            else
            {
                _frames++;
                _slowestFrameS = Mathf.Max(_slowestFrameS, Time.unscaledDeltaTime);
            }
            if (Diag == null || Now < _nextSample) return;
            _nextSample = Now + Mathf.Max(0.05f, _cfg.Diag.SampleIntervalS);
            var sample = PoseData(world);
            if (_framesSince >= 0 && Now > _framesSince)
            {
                sample["fps"] = R((float)(_frames / (Now - _framesSince)));
                sample["max_frame_ms"] = R(_slowestFrameS * 1000f);
            }
            _frames = 0;
            _framesSince = Now;
            _slowestFrameS = 0f;
            Diag.Write("sample", sample);
        }

        /// <summary>Camera pose, alignment and walking state shared by samples and marks.</summary>
        private System.Collections.Generic.Dictionary<string, object> PoseData(Pose? world)
        {
            Vec3? cam = null, w = null;
            float? yaw = null;
            if (world.HasValue)
            {
                w = R(world.Value.position);
                if (_alignment > 0)
                {
                    var b = _building.ToBuildingPose(world.Value);
                    cam = R(b.position);
                    yaw = R(b.rotation.eulerAngles.y);
                }
            }
            var flow = Boot?.Flow;
            return new System.Collections.Generic.Dictionary<string, object>
            {
                ["alignment"] = _alignment,
                ["tracking"] = world.HasValue,
                ["ready"] = _space.Ready,
                ["cam"] = cam,
                ["yaw_deg"] = yaw,
                ["world"] = w,
                ["walked_m"] = R(WalkedM),
                ["jumps"] = _walk.Jumps,
                ["wear"] = FireDrillJson.EnumName(WearStep),
                ["flow"] = flow != null ? FireDrillJson.EnumName(flow.State) : null,
                ["paused"] = flow != null ? FireDrillJson.EnumName(flow.PauseReasons) : null,
            };
        }

        private Bootstrap Boot => _boot != null ? _boot : (_boot = GetComponentInParent<Bootstrap>());

        private void HookFlow()
        {
            if (_flowHooked || Diag == null || Boot == null || Boot.Flow == null) return;
            _flowHooked = true;
            var flow = Boot.Flow;
            void Log() => Diag?.Write("flow", new
            {
                State = FireDrillJson.EnumName(flow.State),
                Paused = FireDrillJson.EnumName(flow.PauseReasons),
            });
            flow.StateChanged += (_, __) => Log();
            flow.PausedChanged += _ => Log();
            Log();
        }

        private void DiagLoss(string why)
        {
            _lossWhy = why;
            _walk?.Break();
        }

        private void DiagAlign(bool ok, string status, Vector3 a, Vector3 b, float baseline, float expected)
        {
            Diag?.Write("align", new
            {
                Alignment = _alignment, Ok = ok, Status = status, A = R(a), B = R(b),
                BaselineM = R(baseline), ExpectedM = R(expected), WalkedM = R(WalkedM),
            });
        }

        private void DiagConfirm(string how)
        {
            _confirmWalkedM = WalkedM;
            _confirmT = Now;
            Diag?.Write("confirm", new { Alignment = _alignment, How = how, WalkedM = R(WalkedM) });
        }

        private void DiagReject(string how) => Diag?.Write("reject", new { Alignment = _alignment, How = how });

        private void DiagWear(WearStep step) => Diag?.Write("wear", new { Step = FireDrillJson.EnumName(step) });

        /// <summary>Walk check: record this point (4.6: right after the alignment, at the corridor end, back at the start).</summary>
        public bool Mark()
        {
            if (!_walkCheck || !_space.Ready || !SessionTracking) return false;
            _marks++;
            var t = _camera.transform;
            var data = PoseData(PoseProbe?.Invoke() ?? new Pose(t.position, t.rotation));
            data["index"] = _marks;
            data["since_confirm_m"] = R(WalkedM - _confirmWalkedM);
            data["since_confirm_s"] = R(Now - _confirmT);
            Diag?.Write("mark", data);
            Debug.Log($"[FireDrill] walk check mark {_marks}: walked {WalkedM:0.0} m, {WalkedM - _confirmWalkedM:0.0} m since the confirmed alignment #{_alignment}");
            return true;
        }

        /// <summary>From the hand module on every observation in training: one "hand" sample per
        /// diag.hand_sample_interval_s while a hand is seen, and every action.</summary>
        public void DiagHand(HandFrame frame, HandInteraction gestures, HandContext ctx, HandAction? action)
        {
            if (Diag == null) return;
            if (action.HasValue)
            {
                var a = action.Value;
                Diag.Write("hand_action", new { Kind = FireDrillJson.EnumName(a.Kind), a.Target, HoldS = R(a.HoldS) });
            }
            if (!frame.Found || frame.Landmarks == null || frame.Landmarks.Length < 21 || Now < _nextHandSample) return;
            _nextHandSample = Now + Mathf.Max(0.05f, _cfg.Diag.HandSampleIntervalS);
            string nearest = null;
            float? nearestM = null;
            if (frame.Palm.HasValue && ctx.Targets != null)
                foreach (var t in ctx.Targets)
                {
                    float d = Vec3.Distance(t.Pos, frame.Palm.Value);
                    if (nearestM == null || d < nearestM) { nearestM = d; nearest = t.Id; }
                }
            var cfg = _input.HandInteraction;
            Diag.Write("hand", new
            {
                Ratios = HandInteraction.FingerRatios(frame.Landmarks),
                Curled = HandInteraction.CurledFingers(frame.Landmarks, cfg.GrabCurlRatio),
                Span = R(HandInteraction.Span(frame.Landmarks, frame.Aspect)),
                Palm = frame.Palm.HasValue ? R(frame.Palm.Value) : (Vec3?)null,
                Nearest = nearest,
                NearestM = nearestM.HasValue ? R(nearestM.Value) : (float?)null,
                gestures.Grabbing,
                gestures.AtFace,
                gestures.Spraying,
                Held = ctx.HandKind.HasValue ? FireDrillJson.EnumName(ctx.HandKind.Value) : null,
            });
        }

        // ---- walk check prompts --------------------------------------------------------------------------------

        private Rect RecordRect => new Rect(10, Screen.height / GuiScale - 70, 340, 60);

        /// <summary>Worn prompt once every wearing check is done (low on the view so the outlines stay visible).</summary>
        private string WalkCheckPrompt()
        {
            return $"보행 정확도 측정 · 기록 {_marks}회 · 정렬 뒤 {WalkedM - _confirmWalkedM:0.0} m 걸음\n" +
                   "볼륨 + 짧게: 지금 기록 (① 정렬 직후 ② 복도 끝 ③ 출발점)";
        }

        /// <summary>Instructor's view of the walk check: the record button and where the log goes.</summary>
        private void DrawWalkCheck(float w)
        {
            if (!_space.Ready) return;
            string file = DiagPath != null ? Path.GetFileName(DiagPath) : "진단 로그 꺼짐 (mobile_runtime.diag)";
            GUI.Box(new Rect(10, Screen.height / GuiScale - 160, w - 20, 84),
                $"보행 정확도 측정 (모바일 명세 4.6): 기록 {_marks}회, 정렬 #{_alignment} 뒤 {WalkedM - _confirmWalkedM:0.0} m 걸음\n" +
                "① 정렬 직후 ② 복도 끝 ③ 출발점에서 기록하고, 그때마다 윤곽 모서리·손잡이 3곳을 줄자로 잽니다.\n" +
                "로그: " + file);
            if (GUI.Button(RecordRect, $"{_marks + 1}번째 지점 기록")) Mark();
        }

        private static float R(float v) => (float)Math.Round(v, 3);
        private static double R(double v) => Math.Round(v, 3);
        private static Vec3 R(Vector3 v) => new Vec3(R(v.x), R(v.y), R(v.z));
        private static Vec3 R(Vec3 v) => new Vec3(R(v.X), R(v.Y), R(v.Z));
    }
}

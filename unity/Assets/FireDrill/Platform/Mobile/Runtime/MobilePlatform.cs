using System;
using System.Collections.Generic;
using FireDrill.Core;
using FireDrill.Platform.Mobile.Input;
using FireDrill.Platform.Mobile.Maps;
using FireDrill.Runtime;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace FireDrill.Platform.Mobile
{
    /// <summary>Phone AR platform (app_config.platform = "mobile", 모바일 명세 4~7장). ARCore session and camera →
    /// <see cref="TrackedBuildingSpace"/>; head = tracked camera − mount offset; walking through a registered door
    /// width → ToggleDoor; a long volume-key press aborts. The instructor aligns A/B by touch with the phone in hand;
    /// with mobile_runtime.wearable.enabled the phone then goes into the head case and the wearing checks run without
    /// touch (MobilePlatform.Wearable.cs: lens view, standing height, door check, briefing, gaze choices, volume +
    /// held = spray). Handheld view (instructor, or wearable off): touching a virtual object grabs or uses it, on-screen
    /// buttons toggle the towel, drop and abort, holding the screen sprays a held extinguisher. No camera hand input
    /// (v2 L4 6): objects are used with IoT buttons; the spray aims at the screen centre.</summary>
    public sealed partial class MobilePlatform : MonoBehaviour, IPlatform, IPlayerRig, IInteractionSource,
                                         IPlatformCalibration, IDoorStateConsumer, IContinuousSprayInput
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Register() => PlatformRegistry.Register("mobile", Create);

        public static IPlatform Create(PlatformContext ctx)
        {
            if (ctx.Mobile == null) throw new InvalidOperationException("platform 'mobile' needs Config/mobile_runtime.json");
            var go = new GameObject("MobilePlatform");
            go.transform.SetParent(ctx.Parent, false);
            var p = go.AddComponent<MobilePlatform>();
            p.Init(ctx);
            return p;
        }

        private MobileRuntimeConfig _cfg;
        private MobileInputConfig _input;
        private RuntimeConfig _rt;
        private BuildingView _building;
        private IFloorMapSource _map;
        private TrackedBuildingSpace _space;
        private DoorCrossingDetector _doors;
        private StandingHeightMeter _standing;
        private Camera _camera;
        private ARRaycastManager _rays;
        private readonly List<ARRaycastHit> _hits = new List<ARRaycastHit>();
        private GameObject _outlines;
        private ArDoors _arDoors;         // closed doors drawn over the open real ones (Space/ArDoors.cs)

        private long? _frameNs;           // capture time of the newest camera frame
        private bool _appPaused;
        private Vec3 _head, _forward = new Vec3(0, 0, 1);
        private AbAlignment _align;       // A/B taps, placement and its state (Space/AbAlignment.cs)
        private IAnchorGuide _guide;      // A/B photos and notes of a downloaded map, or null
        private readonly Texture2D[] _guidePhotos = new Texture2D[2];
        private readonly bool[] _guideLoaded = new bool[2];
        private string _feedback = "";
        private bool _lost;               // tracking stopped after it had been seen; the next tracked frame is a regain
        private string _lostShown = "";   // why, in words for the screen

        // handheld touch state
        private string _touchTarget;
        private float _touchHeld;
        private bool _touchFired, _touchOnButton, _touchSpray;
        private float _abortHeld;
        private bool _abortFired;

        // ---- IPlatform -----------------------------------------------------

        public IPlayerRig Rig => this;
        public IInteractionSource Input => this;
        public ISpaceProvider Space => _space;
        public bool InputEnabled { get; set; }
        public Camera Camera => _camera;
        /// <summary>No view shake on the phone (모바일 명세 6장: 화면 흔들림 금지).</summary>
        public void SetShake(float amplitudeDeg, float hz) { }
        public event Action<int> ChoiceKey;
        public bool UiFocus { get; set; }
#pragma warning disable 67 // no developer overlay toggle on the phone yet
        public event Action DebugToggle;
#pragma warning restore 67

        // ---- IPlayerRig ----------------------------------------------------

        public Vec3 Head => _head;
        public Vec3 Forward => _forward;
        public float StandingHeight => _standing.Height;
        /// <summary>The phone cannot move the trainee: remember the spawn for guidance until the first alignment.</summary>
        public void Teleport(Vec3 feet, float yawDeg)
        {
            TeleportTarget = feet;
            if (Alignment == 0) _head = new Vec3(feet.X, _standing.Height, feet.Z);
        }

        public Vec3 TeleportTarget { get; private set; }

        // ---- IInteractionSource / IContinuousSprayInput ---------------------

        public event Action<Intent> IntentRaised;
        public string FocusedTargetId { get; set; }
        /// <summary>Screen held (handheld) or, worn, volume + held (I13 IContinuousSprayInput; Bootstrap sprays only
        /// while an extinguisher is in hand, aimed at the screen centre).</summary>
        public bool SprayHeld => _touchSpray || KeySprayHeld;

        /// <summary>Intents from the touch or volume-key modules. Dropped while input is disabled (paused).</summary>
        public void Raise(Intent intent)
        {
            if (intent.Kind == IntentKind.Abort || InputEnabled) IntentRaised?.Invoke(intent);
        }

        /// <summary>A dialogue choice made by gaze, volume key or touch (0-based).</summary>
        public void Choose(int index) => ChoiceKey?.Invoke(index);

        // ---- IPlatformCalibration / IDoorStateConsumer ----------------------

        /// <summary>Aligned, standing height measured and, worn, every wearing check passed with the phone in the case.
        /// Never in the walk check (MobilePlatform.Diag.cs): no training run follows it.</summary>
        public bool CalibrationDone => Shell == null && !_walkCheck && _space.Ready && _standing.Done &&
                                       (!_wearable || (Wearing && WearStep == WearStep.Done));
        public string ParticipantCode => _cfg.ParticipantCode;
        public Func<string, bool> IsDoorOpen { private get; set; }

        /// <summary>Alignment generation (0 = never aligned).</summary>
        public int Alignment => _align?.Generation ?? 0;
        public AlignmentState AlignmentState => _align.State;
        public string Feedback => _feedback;
        public int AlignmentStep => _align.WaitingForB ? 1 : 0;
        public bool AwaitingDoorConfirm => !_wearable && _align.State == AlignmentState.Placed;
        public TrackedBuildingSpace TrackedSpace => _space;
        public BuildingView Building => _building;
        public ZoneGraph Graph => _map.Graph;
        public RuntimeConfig Runtime => _rt;
        public MobileInputConfig InputConfig => _input;
        public string ConfigDirectory { get; private set; }

        private void Init(PlatformContext ctx)
        {
            _cfg = ctx.Mobile;
            _rt = ctx.Config.Runtime;
            _building = ctx.Building;
            _map = ctx.Map;
            ConfigDirectory = ctx.Config.Directory;
            _input = MobileConfigFiles.LoadInput(ctx.Config.Directory);
            _space = new TrackedBuildingSpace(_building, _cfg.Tracking?.MaxRegainJumpM ?? float.PositiveInfinity);
            _doors = new DoorCrossingDetector(_map.Graph, _cfg.DoorCrossing);
            _standing = new StandingHeightMeter(_cfg.Rig.StandingAverageS, _cfg.Rig.DefaultStandingM);
            if (!_map.TryGetAnchors(out var anchorA, out var anchorB))
                throw new InvalidOperationException("the floor map has no A/B anchors");
            _align = new AbAlignment(_building.transform, _space, anchorA, anchorB,
                                     new AlignmentLimits(_cfg.Alignment.MinBaselineM, _cfg.Alignment.HeightToleranceM));
            _guide = _map as IAnchorGuide;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            BuildArRig(ctx.Parent);
            BuildDoorOutlines();
            if (_cfg.ArDoor != null) _arDoors = new ArDoors(_building, _map, _cfg.ArDoor);
            BuildVolumeAbort();
            InitWearable(ctx);
            InitDiag(ctx);
            InitShell(ctx);
        }

        /// <summary>AR Session and XR Origin made at run time (no hand-made scenes, 명세서 16.2). The camera stays
        /// outside BuildingRoot; its pose is mapped into building coordinates by TrackedBuildingSpace.</summary>
        private void BuildArRig(Transform parent)
        {
            var sessionGo = new GameObject("AR Session");
            sessionGo.transform.SetParent(parent, false);
            sessionGo.AddComponent<ARSession>();
            sessionGo.AddComponent<ARInputManager>();

            var originGo = new GameObject("XR Origin");
            originGo.transform.SetParent(parent, false);
            var offset = new GameObject("Camera Offset");
            offset.transform.SetParent(originGo.transform, false);
            var camGo = new GameObject("AR Camera");
            camGo.SetActive(false); // configure before OnEnable
            camGo.transform.SetParent(offset.transform, false);
            camGo.tag = "MainCamera";
            _camera = camGo.AddComponent<Camera>();
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Color.black;
            _camera.nearClipPlane = _cfg.Camera.NearClipM;
            _camera.farClipPlane = _cfg.Camera.FarClipM;
            camGo.AddComponent<AudioListener>();
            var cameraManager = camGo.AddComponent<ARCameraManager>();
            // Depth occluders are drawn as opaques: the camera image must be drawn before them.
            cameraManager.requestedBackgroundRenderingMode = CameraBackgroundRenderingMode.BeforeOpaques;
            cameraManager.frameReceived += OnFrame;
            camGo.AddComponent<ARCameraBackground>();
            var driver = camGo.AddComponent<TrackedPoseDriver>();
            var position = new InputAction("Position", binding: "<XRHMD>/centerEyePosition", expectedControlType: "Vector3");
            position.AddBinding("<HandheldARInputDevice>/devicePosition");
            var rotation = new InputAction("Rotation", binding: "<XRHMD>/centerEyeRotation", expectedControlType: "Quaternion");
            rotation.AddBinding("<HandheldARInputDevice>/deviceRotation");
            driver.positionInput = new InputActionProperty(position);
            driver.rotationInput = new InputActionProperty(rotation);

            var origin = originGo.AddComponent<XROrigin>();
            origin.Camera = _camera;
            origin.CameraFloorOffsetObject = offset;
            originGo.AddComponent<ARPlaneManager>();
            _rays = originGo.AddComponent<ARRaycastManager>();
            camGo.SetActive(true);
        }

        /// <summary>Green outlines of every registered door and a dot on each handle, under BuildingRoot so they follow
        /// the alignment. Shown while the instructor checks an independent door after A/B (모바일 명세 4.4 step 4), and
        /// throughout the walk check (4.6).</summary>
        private void BuildDoorOutlines()
        {
            _outlines = new GameObject("DoorOutlines");
            _outlines.transform.SetParent(_building.transform, false);
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
            var mat = new Material(shader) { color = Color.green };
            float top = _rt.Scene.DoorTopM, w = _cfg.Handheld.OutlineWidthM;
            foreach (var e in _map.Graph.Edges)
            {
                if (e.Type != EdgeType.Door) continue;
                Vector3 left, right;
                float lintel = top;
                if (_map.TryGetDoorFrame(e.Id, out var jl, out var jr, out var topY))
                {
                    // Registered map: the jamb points and lintel as the instructor tapped them, not the axis-aligned doorway.
                    left = new Vector3(jl.X, jl.Y, jl.Z);
                    right = new Vector3(jr.X, jr.Y, jr.Z);
                    lintel = topY;
                }
                else
                {
                    var half = e.WallAxis == WallAxis.X ? new Vector3(e.Width / 2f, 0, 0) : new Vector3(0, 0, e.Width / 2f);
                    var c = new Vector3(e.Center.X, 0, e.Center.Z);
                    left = c - half;
                    right = c + half;
                }
                var line = new GameObject("Outline_" + e.Id).AddComponent<LineRenderer>();
                line.transform.SetParent(_outlines.transform, false);
                line.useWorldSpace = false;
                line.loop = true;
                line.sharedMaterial = mat;
                line.startWidth = line.endWidth = w;
                line.positionCount = 4;
                line.SetPositions(new[] { left, right, new Vector3(right.x, lintel, right.z), new Vector3(left.x, lintel, left.z) });
                if (e.Handle.HasValue && _cfg.Handheld.HandleMarkerM > 0f)
                {
                    var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    dot.name = "Handle_" + e.Id;
                    Destroy(dot.GetComponent<Collider>()); // never in the way of aim or touch rays
                    dot.transform.SetParent(_outlines.transform, false);
                    dot.transform.localPosition = new Vector3(e.Handle.Value.X, e.Handle.Value.Y, e.Handle.Value.Z);
                    dot.transform.localScale = Vector3.one * _cfg.Handheld.HandleMarkerM;
                    dot.GetComponent<Renderer>().sharedMaterial = mat;
                }
            }
            _outlines.SetActive(false);
        }

        /// <summary>Volume − held abort_hold_s opens the abort confirmation, in every state (L4 4.4,
        /// MobilePlatform.Abort.cs).</summary>
        private void BuildVolumeAbort()
        {
            _hub = VolumeKeyHub.Get(_input.CaptureVolumeKeys);
            _abort = gameObject.AddComponent<VolumeAbort>();
            _abort.Init(_hub, _input);
            _abort.LongPressed += OnAbortHold;
        }

        private void OnFrame(ARCameraFrameEventArgs args)
        {
            if (args.timestampNs.HasValue) _frameNs = args.timestampNs.Value;
        }

        private void OnApplicationPause(bool paused)
        {
            _appPaused = paused;
            if (!paused) return;
            _frameStatsStale = true; // the time away is not screen time
            LoseTracking("app paused", "앱이 잠시 멈췄음");
        }

        /// <summary>Why ARCore stopped tracking, in words for the instructor screen (the diag log keeps the enum name).</summary>
        private static string TrackingLossLabel(NotTrackingReason reason) => reason switch
        {
            NotTrackingReason.InsufficientLight => "너무 어두움",
            NotTrackingReason.InsufficientFeatures => "카메라에 보이는 무늬가 적음 (흰 벽 등)",
            NotTrackingReason.ExcessiveMotion => "너무 빨리 움직임",
            NotTrackingReason.Initializing => "추적 준비 중",
            NotTrackingReason.Relocalizing => "위치를 다시 찾는 중",
            NotTrackingReason.CameraUnavailable => "카메라를 쓸 수 없음",
            _ => "카메라가 주변을 놓침",
        };

        /// <summary>Test seams (PlayMode, no ARCore in the editor): session tracking and the camera world pose.</summary>
        internal Func<bool> TrackingProbe;
        internal Func<Pose> PoseProbe;

        private bool SessionTracking =>
            !_appPaused && (TrackingProbe?.Invoke() ?? ARSession.state == ARSessionState.SessionTracking);

        private void Update()
        {
            _touchSpray = false;
            UpdateEnd();
            UpdateCaseTouch();
            UpdateWearUi();
            if (TouchControls && !Wearing) UpdateAbortButton();
            if (!SessionTracking)
            {
                if (_space.Tracking)
                    LoseTracking("tracking lost: " + ARSession.notTrackingReason, TrackingLossLabel(ARSession.notTrackingReason));
                else DiagLoss(_appPaused ? "app paused" : "not tracking: " + ARSession.notTrackingReason);
                DiagTick(null);
                return;
            }
            var t = _camera.transform;
            long ns = _frameNs ?? (long)(Time.realtimeSinceStartupAsDouble * 1e9);
            var world = PoseProbe?.Invoke() ?? new Pose(t.position, t.rotation);
            bool regaining = !_space.Tracking && _lost, wasAligned = _space.Aligned;
            _space.Observe(ns, world);
            if (regaining && _space.Tracking) Regained(wasAligned);
            DiagTick(world);
            if (Wearing) UpdateWearing(world);

            if (!_space.Ready)
            {
                if (_align.State == AlignmentState.None && !Wearing && AlignmentTouch) HandleAlignmentTouch();
                return;
            }
            if (!_space.TryReadHead(out var pose, out long stamp)) return;
            var p = pose.position;
            _head = new Vec3(p.x, p.y - MountOffsetM, p.z);
            var f = pose.rotation * Vector3.forward;
            _forward = new Vec3(f.x, f.y, f.z);
            if (!_wearable) _standing.Add(_head.Y, Time.unscaledDeltaTime); // worn: measured in the Standing step

            if (!InputEnabled)
            {
                _doors.Reset(); // paused or outside a run: re-seed instead of counting the walk meanwhile
                ResetTouch();
                return;
            }
            var crossing = _doors.Observe(_head, stamp * 1e-9, Alignment);
            if (crossing.HasValue && IsDoorOpen != null && !IsDoorOpen(crossing.Value.EdgeId))
            {
                Debug.Log($"[FireDrill] mobile door crossing {crossing.Value}");
                IntentRaised?.Invoke(new Intent(IntentKind.ToggleDoor, crossing.Value.EdgeId));
            }
            if (TouchControls && !Wearing) HandleWorldTouch();
        }

        /// <summary>After Update, so the doors follow this frame's head. Hidden while outlines are compared with the real frames.</summary>
        private void LateUpdate() =>
            _arDoors?.Update(_space.Aligned && !_outlines.activeSelf && !_walkCheck && !_doorErrors, _space.Ready ? _head : (Vec3?)null);

        /// <param name="why">Reason for the log and diag file (English, stable).</param>
        /// <param name="shown">The same reason in words for the screen.</param>
        private void LoseTracking(string why, string shown)
        {
            // L4 4.6 (D7, I13): only tracking stops. The alignment, the A/B step and the wearing step stay; the
            // trainee stands still ("멈추세요") until tracking returns. Regained() decides whether the map still fits.
            if (_space.Tracking) Debug.Log("[FireDrill] mobile " + why + ": stop and wait (alignment kept)");
            DiagLoss(why);
            _space.LoseTracking();
            _lost = true;
            _lostShown = shown;
            _doors.Reset();
            ResetTouch();
        }

        /// <summary>First tracked frame after a loss. The camera came back within tracking.max_regain_jump_m of where it
        /// was lost: everything goes on. Farther: the map no longer sits on the floor, A/B again.</summary>
        private void Regained(bool wasAligned)
        {
            _lost = false;
            float jump = _space.LastRegainJumpM;
            bool placing = _align.State == AlignmentState.Placed || _align.WaitingForB; // A/B in progress: the tapped world points moved too
            bool broken = (wasAligned && !_space.Aligned) || (placing && jump > _space.MaxRegainJumpM);
            DiagRegain(jump, !broken);
            if (!broken)
            {
                Debug.Log($"[FireDrill] mobile tracking back, moved {jump:0.00} m: alignment kept");
                return;
            }
            Debug.Log($"[FireDrill] mobile tracking back {jump:0.00} m away (> {_space.MaxRegainJumpM:0.00} m) → realign A/B");
            AlignmentLost($"위치 추적을 잃었다가 {jump:0.0} m 떨어진 곳에서 다시 잡혔습니다 ({_lostShown}). A부터 다시 짚으세요.");
        }

        /// <summary>The map is off the real floor: drop the alignment and go back to tapping A/B.</summary>
        private void AlignmentLost(string feedback)
        {
            _align.Invalidate();
            if (Wearing) WearStep = WearStep.Off; // the trainee stops; the instructor takes the phone out and realigns
            if (_outlines != null) _outlines.SetActive(false);
            ResetTouch();
            _feedback = feedback;
        }

        // ---- two-point alignment by touch (handheld, before training) ----------------------------

        private void HandleAlignmentTouch()
        {
            var touch = Touchscreen.current?.primaryTouch;
            if (touch == null || !touch.press.wasReleasedThisFrame || _swallowTouch) return;
            if (OnButton(touch.position.ReadValue())) return; // the stop button is not a floor point
            // Capture at the crosshair, wherever the finger lands: the live A-B hint is measured at the screen centre,
            // and a finger tap on the floor point would hide it and land somewhere else (11/29: 2.73 m vs 2.00 m).
            var pixel = new Vector2(Screen.width / 2f, Screen.height / 2f);
            if (!_align.WaitingForB)
            {
                if (!RaycastFloor(pixel, out var tappedA)) { _feedback = "A 아래에서 바닥면을 찾지 못했습니다. 폰을 천천히 움직이며 다시 누르세요."; return; }
                _align.TapA(tappedA);
                _feedback = "";
                return;
            }
            var ray = _camera.ScreenPointToRay(pixel);
            var ground = new Plane(Vector3.up, _align.WorldA);
            if (!ground.Raycast(ray, out float range) || range > _camera.farClipPlane)
            {
                _feedback = "B는 화면에 보이는 바닥에 + 를 맞추고 누르세요.";
                return;
            }
            TryAlign(_align.WorldA, ray.GetPoint(range));
        }

        /// <summary>Place BuildingRoot from the real floor corners A and B (world, tracked). The tapped A–B length must
        /// match the registered anchor distance (Core.TwoPointAlignment). With require_door_confirm the run resumes only
        /// after <see cref="ConfirmDoorCheck"/>. False when the pair is rejected or the session is not tracking.</summary>
        public bool TryAlign(Vector3 worldA, Vector3 worldB)
        {
            float registered = _align.BaselineM;
            if (!_align.TryPlace(worldA, worldB, out var check))
            {
                _feedback = !check.Ok
                    ? $"A·B가 맞지 않습니다 ({FloorMapLabels.Of(check.Status)}: 잰 A-B {check.BaselineM:F2} m, 등록 {registered:F2} m). A부터 다시 누르세요."
                    : "위치 추적 중이 아닙니다.";
                Debug.Log("[FireDrill] mobile " + _feedback);
                DiagAlign(false, check.Ok ? "not_tracking" : FireDrillJson.EnumName(check.Status), worldA, worldB, check.BaselineM, registered);
                return false;
            }
            var root = _building.transform;
            _doors.Reset();
            _feedback = "";
            Debug.Log($"[FireDrill] mobile alignment #{Alignment}: A={worldA} B={worldB} A-B={check.BaselineM:F3} m (error {check.BaselineErrorM:+0.000;-0.000} m) root={root.position} yaw={root.rotation.eulerAngles.y:0.0}");
            DiagAlign(true, FireDrillJson.EnumName(check.Status), worldA, worldB, check.BaselineM, registered);
            if (_wearable) Placed(); // wearing checks next: the door check happens in the case (모바일 명세 7장)
            else if (_cfg.Alignment.RequireDoorConfirm)
                _outlines.SetActive(true);
            else _align.Confirm();
            return true;
        }

        /// <summary>The instructor saw a door outline (not A or B) on the real door: training may resume.</summary>
        public void ConfirmDoorCheck()
        {
            if (!AwaitingDoorConfirm || !_align.Confirm()) return;
            _outlines.SetActive(false);
            DiagConfirm("door outline matches (handheld)");
            Debug.Log($"[FireDrill] mobile alignment #{Alignment} confirmed on a door outline");
        }

        /// <summary>The outline did not match: tap A and B again.</summary>
        public void RejectDoorCheck()
        {
            _outlines.SetActive(false);
            _align.Invalidate();
            _feedback = "문틀 윤곽이 맞지 않았습니다. A와 B를 다시 짚으세요.";
            DiagReject("door outline did not match (handheld)");
            Debug.Log($"[FireDrill] mobile alignment #{Alignment} rejected at the door check");
        }

        private bool RaycastFloor(Vector2 pixel, out Vector3 point)
        {
            point = default;
            if (_rays == null || !_rays.Raycast(pixel, _hits, TrackableType.PlaneWithinPolygon)) return false;
            foreach (var hit in _hits)
                if (hit.trackable is ARPlane plane && plane.alignment == PlaneAlignment.HorizontalUp)
                {
                    point = hit.pose.position;
                    return true;
                }
            return false;
        }

        // ---- handheld touch: grab / use virtual objects, spray, buttons ----------------------------

        private float GuiScale => Mathf.Max(1f, Screen.height / _cfg.Handheld.GuiReferenceHeight);

        // Buttons in GUI units (bottom row). Screen rects are derived for hit tests on raw touches.
        private Rect TowelRect => new Rect(10, Screen.height / GuiScale - 70, 110, 60);
        private Rect DropRect => new Rect(125, Screen.height / GuiScale - 70, 110, 60);
        private Rect Bag1Rect => new Rect(240, Screen.height / GuiScale - 70, 110, 60);
        private Rect Bag2Rect => new Rect(355, Screen.height / GuiScale - 70, 110, 60);
        // Top right, below the alignment prompt: the inventory panel sits bottom right during training.
        private Rect AbortRect => new Rect(Screen.width / GuiScale - 190, 100, 180, 60);

        private bool OnButton(Vector2 screen)
        {
            var gui = new Vector2(screen.x, Screen.height - screen.y) / GuiScale;
            if (Shell != null) return Shell.OnButton(gui);
            if (OnWearButton(gui)) return true;
            if (!TouchControls) return false;
            return TowelRect.Contains(gui) || DropRect.Contains(gui) || Bag1Rect.Contains(gui) || Bag2Rect.Contains(gui) ||
                   AbortRect.Contains(gui);
        }

        private void ResetTouch()
        {
            _touchTarget = null;
            _touchHeld = 0f;
            _touchFired = _touchOnButton = false;
        }

        private void HandleWorldTouch()
        {
            var touch = Touchscreen.current?.primaryTouch;
            if (touch == null) return;
            var pos = touch.position.ReadValue();
            if (touch.press.wasPressedThisFrame)
            {
                ResetTouch();
                _touchOnButton = OnButton(pos) || UiFocus || _swallowTouch;
                if (!_touchOnButton) _touchTarget = RaycastTarget(pos);
            }
            if (!touch.press.isPressed)
            {
                if (touch.press.wasReleasedThisFrame && !_touchOnButton && !_touchFired && _touchTarget != null)
                    RaiseTouchIntent(_touchTarget, _touchHeld);
                ResetTouch();
                return;
            }
            if (_touchOnButton) return;
            _touchSpray = true; // Bootstrap sprays only while an extinguisher is in hand
            _touchHeld += Time.deltaTime;
            if (!_touchFired && IsKind(_touchTarget, ObjectKind.Faucet) && _touchHeld >= _rt.Pc.FaucetHoldS)
            {
                _touchFired = true;
                Raise(new Intent(IntentKind.Use, _touchTarget, _touchHeld));
            }
        }

        private void RaiseTouchIntent(string target, float held)
        {
            if (target == ItemInteractions.FireTarget || _building.Doors.ContainsKey(target)) return;
            if (IsKind(target, ObjectKind.Faucet)) return; // needs the hold above
            if (target.StartsWith("npc_")) Raise(new Intent(IntentKind.TalkTo, target));
            else Raise(new Intent(IsPickable(target) ? IntentKind.Grab : IntentKind.Use, target, held));
        }

        private string RaycastTarget(Vector2 screen)
        {
            var ray = _camera.ScreenPointToRay(screen);
            if (!Physics.Raycast(ray, out var hit, _camera.farClipPlane, ~0, QueryTriggerInteraction.Collide)) return null;
            return hit.collider.GetComponentInParent<InteractTarget>()?.TargetId;
        }

        private bool IsKind(string id, ObjectKind kind) => id != null && _building.Objects.TryGetValue(id, out var o) && o.Kind == kind;

        private bool IsPickable(string id) =>
            _building.Objects.TryGetValue(id, out var o) &&
            (o.Kind == ObjectKind.Towel || o.Kind == ObjectKind.Extinguisher || o.Kind == ObjectKind.Phone ||
             o.Kind == ObjectKind.Document || o.Kind == ObjectKind.Bag);

        private void OnGUI()
        {
            if (Shell != null && Shell.State != App.PhoneState.Align) return; // the app shell draws its own screens
            if (Wearing) return; // IMGUI is the instructor's (handheld) view: it would draw across both lenses unwarped
            float scale = GuiScale;
            var matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float w = Screen.width / scale;
            if (AwaitingWearChecks) DrawWearPanel(w);
            else if (AwaitingDoorConfirm)
            {
                GUI.Box(new Rect(10, 10, w - 20, 54), "확인: 초록 문틀 윤곽(A·B 근처가 아닌 문)이 실제 문에 겹치나요?");
                if (GUI.Button(new Rect(10, 70, 200, 60), "맞음: 시작")) ConfirmDoorCheck();
                if (GUI.Button(new Rect(220, 70, 200, 60), "아님: A·B 다시")) RejectDoorCheck();
            }
            else if (!_space.Ready)
            {
                string prompt = _space.Aligned ? "위치를 다시 찾는 중… 제자리에서 폰을 천천히 움직이세요 (정렬은 그대로)"
                              : !SessionTracking ? "위치를 잡는 중… 폰을 천천히 움직이세요"
                              : !_align.WaitingForB ? "정렬: 바닥 모서리 A에 + 를 맞추고 화면을 누르세요"
                              : "정렬: 바닥 모서리 B에 + 를 맞추고 화면을 누르세요" + BaselineHint();
                string note = _space.Aligned ? "" : GuideNote();
                GUI.Box(new Rect(10, 10, w - 20, note.Length > 0 ? 100 : 80),
                        prompt + (note.Length > 0 ? "\n" + note : "") + (string.IsNullOrEmpty(_feedback) ? "" : "\n" + _feedback));
                if (!_space.Aligned) DrawGuidePhoto(new Rect(10, 120, 240, 180));
            }
            if (_space.Ready && _wearable && Shell == null) DrawWearAgainButton();
            if (_walkCheck) DrawWalkCheck(w);
            if (TouchControls) DrawHandheldButtons();
            GUI.matrix = matrix;
            if (_align.State == AlignmentState.None && SessionTracking)
            {
                // Crosshair: A and B are captured here.
                float cx = Screen.width / 2f, cy = Screen.height / 2f, arm = 24f * scale, thick = 2f * scale;
                var colour = GUI.color;
                GUI.color = Color.yellow;
                GUI.DrawTexture(new Rect(cx - arm, cy - thick / 2f, arm * 2f, thick), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(cx - thick / 2f, cy - arm, thick, arm * 2f), Texture2D.whiteTexture);
                GUI.color = colour;
                if (_align.WaitingForB)
                {
                    var s = _camera.WorldToScreenPoint(_align.WorldA);
                    if (s.z > 0) GUI.Box(new Rect(s.x - 14, Screen.height - s.y - 14, 28, 28), "A");
                }
            }
        }

        /// <summary>The map maker's note for the corner to tap now ("" when the map has none).</summary>
        private string GuideNote()
        {
            if (_guide == null) return "";
            bool b = _align.WaitingForB;
            _guide.Guide(b, out var note, out _);
            return string.IsNullOrEmpty(note) ? "" : $"{(b ? "B" : "A")}: {note}";
        }

        /// <summary>The guide photo of the corner to tap now, under the prompt (left, clear of the crosshair).</summary>
        private void DrawGuidePhoto(Rect area)
        {
            if (_guide == null) return;
            int i = _align.WaitingForB ? 1 : 0;
            if (!_guideLoaded[i])
            {
                _guideLoaded[i] = true;
                _guide.Guide(i == 1, out _, out var path);
                try
                {
                    if (path != null)
                    {
                        var texture = new Texture2D(2, 2);
                        if (texture.LoadImage(System.IO.File.ReadAllBytes(path), true)) _guidePhotos[i] = texture;
                        else Destroy(texture);
                    }
                }
                catch (System.IO.IOException e) { Debug.LogWarning("[FireDrill] guide photo: " + e.Message); }
            }
            if (_guidePhotos[i] != null) GUI.DrawTexture(area, _guidePhotos[i], ScaleMode.ScaleToFit);
        }

        /// <summary>While choosing B: live A-to-screen-centre distance on the A floor plane vs the registered A–B,
        /// so the trainee can see why a B tap would be rejected (A-B must match within height_tolerance_m).</summary>
        private string BaselineHint()
        {
            if (_camera == null) return "";
            float need = _align.BaselineM;
            var ray = _camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            var ground = new Plane(Vector3.up, _align.WorldA);
            if (!ground.Raycast(ray, out float range)) return $"  (A-B {need:F2} m 필요)";
            var p = ray.GetPoint(range);
            float now = new Vector2(p.x - _align.WorldA.x, p.z - _align.WorldA.z).magnitude;
            bool ok = Mathf.Abs(now - need) <= _cfg.Alignment.HeightToleranceM;
            return $"\n화면 가운데는 A에서 {now:F2} m · 필요 {need:F2} ± {_cfg.Alignment.HeightToleranceM:F2} m{(ok ? "  → 맞음" : "")}";
        }

        private void DrawHandheldButtons()
        {
            bool live = _space.Ready && InputEnabled;
            if (!_walkCheck) // no training in the walk check: the bottom row is its Record button
            {
                GUI.enabled = live;
                if (GUI.Button(TowelRect, "수건")) Raise(new Intent(IntentKind.TowelToggle));
                if (GUI.Button(DropRect, "내려놓기")) Raise(new Intent(IntentKind.Drop));
                if (GUI.Button(Bag1Rect, "가방 1")) Raise(new Intent(IntentKind.SwapBag1));
                if (GUI.Button(Bag2Rect, "가방 2")) Raise(new Intent(IntentKind.SwapBag2));
                GUI.enabled = true;
            }
            float progress = Mathf.Clamp01(_abortHeld / _input.AbortHoldS);
            GUI.Box(AbortRect, _abortFired ? "멈췄습니다" : progress > 0f ? $"멈추는 중… {progress:P0}" : $"길게 눌러 멈추기 ({_input.AbortHoldS:0}초)");
        }

        /// <summary>Abort works in every state: hold the stop button for abort_hold_s (same as the volume key).
        /// Read from the raw touch, not IMGUI events, so the hold time is frame based and reliable.</summary>
        private void UpdateAbortButton()
        {
            var touch = Touchscreen.current?.primaryTouch;
            bool holding = false;
            if (touch != null && touch.press.isPressed)
            {
                var pos = touch.position.ReadValue();
                holding = AbortRect.Contains(new Vector2(pos.x, Screen.height - pos.y) / GuiScale);
            }
            if (!holding)
            {
                _abortHeld = 0f;
                _abortFired = false;
                return;
            }
            _abortHeld += Time.unscaledDeltaTime;
            if (_abortFired || _abortHeld < _input.AbortHoldS) return;
            _abortFired = true;
            Raise(new Intent(IntentKind.Abort));
        }

        private void OnDestroy()
        {
            Screen.sleepTimeout = SleepTimeout.SystemSetting;
            foreach (var photo in _guidePhotos) if (photo != null) Destroy(photo);
            _diag?.Dispose();
        }
    }
}

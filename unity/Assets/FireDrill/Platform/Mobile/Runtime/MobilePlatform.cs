using System;
using System.Collections.Generic;
using FireDrill.Core;
using FireDrill.Platform.Mobile.Input;
using FireDrill.Runtime;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace FireDrill.Platform.Mobile
{
    /// <summary>Phone AR platform (app_config.platform = "mobile", 모바일 명세 4~6장). ARCore session and camera →
    /// <see cref="TrackedBuildingSpace"/>; head = tracked camera − mount offset; walking through a registered door
    /// width → ToggleDoor. Handheld demo (PLAN 1-1): touching a virtual object grabs or uses it, on-screen buttons
    /// toggle the towel, drop and abort, holding the screen sprays a held extinguisher, a long volume-key press aborts.
    /// The hand module (Assembly-CSharp) raises handle checks through <see cref="Raise"/>.</summary>
    public sealed class MobilePlatform : MonoBehaviour, IPlatform, IPlayerRig, IInteractionSource,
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

        private long? _frameNs;           // capture time of the newest camera frame
        private bool _appPaused;
        private Vec3 _head, _forward = new Vec3(0, 0, 1);
        private int _alignment;           // alignment generation: every confirmed A/B pair increments it
        private int _step;                // 0: waiting for A, 1: waiting for B
        private bool _awaitConfirm;       // A/B accepted, the instructor still has to confirm a door outline
        private Vector3 _worldA;
        private string _feedback = "";

        // handheld touch state
        private string _touchTarget;
        private float _touchHeld;
        private bool _touchFired, _touchOnButton;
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
            if (_alignment == 0) _head = new Vec3(feet.X, _standing.Height, feet.Z);
        }

        public Vec3 TeleportTarget { get; private set; }

        // ---- IInteractionSource / IContinuousSprayInput ---------------------

        public event Action<Intent> IntentRaised;
        public string FocusedTargetId { get; set; }
        public bool SprayHeld { get; private set; }

        /// <summary>Intents from the hand, touch or volume-key modules. Dropped while input is disabled (paused).</summary>
        public void Raise(Intent intent)
        {
            if (intent.Kind == IntentKind.Abort || InputEnabled) IntentRaised?.Invoke(intent);
        }

        /// <summary>A dialogue choice made by gaze, hand or touch (0-based).</summary>
        public void Choose(int index) => ChoiceKey?.Invoke(index);

        // ---- IPlatformCalibration / IDoorStateConsumer ----------------------

        public bool CalibrationDone => _space.Ready && _standing.Done;
        public string ParticipantCode => _cfg.ParticipantCode;
        public Func<string, bool> IsDoorOpen { private get; set; }

        /// <summary>Alignment generation (0 = never aligned).</summary>
        public int Alignment => _alignment;
        public string Feedback => _feedback;
        public int AlignmentStep => _step;
        public bool AwaitingDoorConfirm => _awaitConfirm;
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
            _space = new TrackedBuildingSpace(_building);
            _doors = new DoorCrossingDetector(_map.Graph, _cfg.DoorCrossing);
            _standing = new StandingHeightMeter(_cfg.Rig.StandingAverageS, _cfg.Rig.DefaultStandingM);
            if (!_map.TryGetAnchors(out _, out _))
                throw new InvalidOperationException("the floor map has no A/B anchors");
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            BuildArRig(ctx.Parent);
            BuildDoorOutlines();
            BuildVolumeAbort();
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

        /// <summary>Green outlines of every registered door, under BuildingRoot so they follow the alignment. Shown
        /// only while the instructor checks an independent door after A/B (모바일 명세 4.4 step 4).</summary>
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
                var half = e.WallAxis == WallAxis.X ? new Vector3(e.Width / 2f, 0, 0) : new Vector3(0, 0, e.Width / 2f);
                var c = new Vector3(e.Center.X, 0, e.Center.Z);
                var line = new GameObject("Outline_" + e.Id).AddComponent<LineRenderer>();
                line.transform.SetParent(_outlines.transform, false);
                line.useWorldSpace = false;
                line.loop = true;
                line.sharedMaterial = mat;
                line.startWidth = line.endWidth = w;
                line.positionCount = 4;
                line.SetPositions(new[] { c - half, c + half, c + half + Vector3.up * top, c - half + Vector3.up * top });
            }
            _outlines.SetActive(false);
        }

        /// <summary>Either volume key held for abort_hold_s aborts (모바일 명세 5.3), in every state.</summary>
        private void BuildVolumeAbort()
        {
            var hub = VolumeKeyHub.Get(_input.CaptureVolumeKeys);
            var abort = gameObject.AddComponent<VolumeAbort>();
            abort.Init(hub, _input);
            abort.LongPressed += () => Raise(new Intent(IntentKind.Abort));
        }

        private void OnFrame(ARCameraFrameEventArgs args)
        {
            if (args.timestampNs.HasValue) _frameNs = args.timestampNs.Value;
        }

        private void OnApplicationPause(bool paused)
        {
            _appPaused = paused;
            if (paused) LoseTracking("app paused");
        }

        /// <summary>Test seams (PlayMode, no ARCore in the editor): session tracking and the camera world pose.</summary>
        internal Func<bool> TrackingProbe;
        internal Func<Pose> PoseProbe;

        private bool SessionTracking =>
            !_appPaused && (TrackingProbe?.Invoke() ?? ARSession.state == ARSessionState.SessionTracking);

        private void Update()
        {
            SprayHeld = false;
            if (_cfg.Handheld.TouchControls) UpdateAbortButton();
            if (!SessionTracking)
            {
                if (_space.Tracking || _awaitConfirm) LoseTracking("tracking lost: " + ARSession.notTrackingReason);
                return;
            }
            var t = _camera.transform;
            long ns = _frameNs ?? (long)(Time.realtimeSinceStartupAsDouble * 1e9);
            _space.Observe(ns, PoseProbe?.Invoke() ?? new Pose(t.position, t.rotation));

            if (!_space.Ready)
            {
                if (!_awaitConfirm) HandleAlignmentTouch();
                return;
            }
            if (!_space.TryReadHead(out var pose, out long stamp)) return;
            var p = pose.position;
            _head = new Vec3(p.x, p.y - _cfg.Rig.MountOffsetM, p.z);
            var f = pose.rotation * Vector3.forward;
            _forward = new Vec3(f.x, f.y, f.z);
            _standing.Add(_head.Y, Time.unscaledDeltaTime);

            if (!InputEnabled)
            {
                _doors.Reset(); // paused or outside a run: re-seed instead of counting the walk meanwhile
                ResetTouch();
                return;
            }
            var crossing = _doors.Observe(_head, stamp * 1e-9, _alignment);
            if (crossing.HasValue && IsDoorOpen != null && !IsDoorOpen(crossing.Value.EdgeId))
            {
                Debug.Log($"[FireDrill] mobile door crossing {crossing.Value}");
                IntentRaised?.Invoke(new Intent(IntentKind.ToggleDoor, crossing.Value.EdgeId));
            }
            if (_cfg.Handheld.TouchControls) HandleWorldTouch();
        }

        private void LoseTracking(string why)
        {
            if (_space.Tracking || _space.Ready || _awaitConfirm) Debug.Log("[FireDrill] mobile " + why + " → realign A/B");
            _space.LoseTracking();
            _doors.Reset();
            _step = 0;
            _awaitConfirm = false;
            if (_outlines != null) _outlines.SetActive(false);
            ResetTouch();
            _feedback = why;
        }

        // ---- two-point alignment by touch (handheld, before training) ----------------------------

        private void HandleAlignmentTouch()
        {
            var touch = Touchscreen.current?.primaryTouch;
            if (touch == null || !touch.press.wasReleasedThisFrame) return;
            if (_cfg.Handheld.TouchControls && OnButton(touch.position.ReadValue())) return; // the stop button is not a floor point
            // Capture at the crosshair, wherever the finger lands: the live A-B hint is measured at the screen centre,
            // and a finger tap on the floor point would hide it and land somewhere else (11/29: 2.73 m vs 2.00 m).
            var pixel = new Vector2(Screen.width / 2f, Screen.height / 2f);
            if (_step == 0)
            {
                if (!RaycastFloor(pixel, out _worldA)) { _feedback = "No floor plane under A. Pan slowly and retry."; return; }
                _step = 1;
                _feedback = "";
                return;
            }
            var ray = _camera.ScreenPointToRay(pixel);
            var ground = new Plane(Vector3.up, _worldA);
            if (!ground.Raycast(ray, out float range) || range > _camera.farClipPlane)
            {
                _feedback = "Tap a visible floor point for B.";
                return;
            }
            TryAlign(_worldA, ray.GetPoint(range));
        }

        /// <summary>Place BuildingRoot from the real floor corners A and B (world, tracked). The tapped A–B length must
        /// match the registered anchor distance (Core.TwoPointAlignment). With require_door_confirm the run resumes only
        /// after <see cref="ConfirmDoorCheck"/>. False when the pair is rejected or the session is not tracking.</summary>
        public bool TryAlign(Vector3 worldA, Vector3 worldB)
        {
            _step = 0;
            _map.TryGetAnchors(out var a, out var b);
            var check = TwoPointAlignment.Solve(new Vec3(worldA.x, worldA.y, worldA.z), new Vec3(worldB.x, worldB.y, worldB.z),
                Vec2.Distance(a, b), new AlignmentLimits(_cfg.Alignment.MinBaselineM, _cfg.Alignment.HeightToleranceM));
            if (!check.Ok || !_space.Tracking)
            {
                _feedback = !check.Ok
                    ? $"A/B rejected ({check.Status}, A-B {check.BaselineM:F2} m vs {Vec2.Distance(a, b):F2} m). Tap A again."
                    : "Not tracking.";
                Debug.Log("[FireDrill] mobile " + _feedback);
                return false;
            }
            var root = RootAlignment.Solve(worldA, worldB, a, b);
            _building.transform.SetPositionAndRotation(root.position, root.rotation);
            _alignment++;
            _doors.Reset();
            _feedback = "";
            Debug.Log($"[FireDrill] mobile alignment #{_alignment}: A={worldA} B={worldB} A-B={check.BaselineM:F3} m (error {check.BaselineErrorM:+0.000;-0.000} m) root={root.position} yaw={root.rotation.eulerAngles.y:0.0}");
            if (_cfg.Alignment.RequireDoorConfirm)
            {
                _awaitConfirm = true;
                _outlines.SetActive(true);
            }
            else _space.ConfirmAlignment();
            return true;
        }

        /// <summary>The instructor saw a door outline (not A or B) on the real door: training may resume.</summary>
        public void ConfirmDoorCheck()
        {
            if (!_awaitConfirm) return;
            _awaitConfirm = false;
            _outlines.SetActive(false);
            _space.ConfirmAlignment();
            Debug.Log($"[FireDrill] mobile alignment #{_alignment} confirmed on a door outline");
        }

        /// <summary>The outline did not match: tap A and B again.</summary>
        public void RejectDoorCheck()
        {
            _awaitConfirm = false;
            _outlines.SetActive(false);
            _step = 0;
            _feedback = "Door outline did not match. Tap A and B again.";
            Debug.Log($"[FireDrill] mobile alignment #{_alignment} rejected at the door check");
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
                _touchOnButton = OnButton(pos) || UiFocus;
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
            SprayHeld = true; // Bootstrap sprays only while an extinguisher is in hand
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
            float scale = GuiScale;
            var matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float w = Screen.width / scale;
            if (_awaitConfirm)
            {
                GUI.Box(new Rect(10, 10, w - 20, 54), "Check: does a green door outline (not at A or B) sit on the real door?");
                if (GUI.Button(new Rect(10, 70, 200, 60), "Matches: start")) ConfirmDoorCheck();
                if (GUI.Button(new Rect(220, 70, 200, 60), "No: tap A/B again")) RejectDoorCheck();
            }
            else if (!_space.Ready)
            {
                string prompt = !SessionTracking ? "Tracking... move the phone slowly"
                              : _step == 0 ? "Align: put + on floor corner A, then tap anywhere"
                              : "Align: put + on floor corner B, then tap anywhere" + BaselineHint();
                GUI.Box(new Rect(10, 10, w - 20, 80), prompt + (string.IsNullOrEmpty(_feedback) ? "" : "\n" + _feedback));
            }
            if (_cfg.Handheld.TouchControls) DrawHandheldButtons();
            GUI.matrix = matrix;
            if (!_space.Ready && !_awaitConfirm && SessionTracking)
            {
                // Crosshair: A and B are captured here.
                float cx = Screen.width / 2f, cy = Screen.height / 2f, arm = 24f * scale, thick = 2f * scale;
                var colour = GUI.color;
                GUI.color = Color.yellow;
                GUI.DrawTexture(new Rect(cx - arm, cy - thick / 2f, arm * 2f, thick), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(cx - thick / 2f, cy - arm, thick, arm * 2f), Texture2D.whiteTexture);
                GUI.color = colour;
                if (_step == 1)
                {
                    var s = _camera.WorldToScreenPoint(_worldA);
                    if (s.z > 0) GUI.Box(new Rect(s.x - 14, Screen.height - s.y - 14, 28, 28), "A");
                }
            }
        }

        /// <summary>While choosing B: live A-to-screen-centre distance on the A floor plane vs the registered A–B,
        /// so the trainee can see why a B tap would be rejected (A-B must match within height_tolerance_m).</summary>
        private string BaselineHint()
        {
            if (_camera == null) return "";
            _map.TryGetAnchors(out var a, out var b);
            float need = Vec2.Distance(a, b);
            var ray = _camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            var ground = new Plane(Vector3.up, _worldA);
            if (!ground.Raycast(ray, out float range)) return $"  (need A-B {need:F2} m)";
            var p = ray.GetPoint(range);
            float now = new Vector2(p.x - _worldA.x, p.z - _worldA.z).magnitude;
            bool ok = Mathf.Abs(now - need) <= _cfg.Alignment.HeightToleranceM;
            return $"  | screen centre is {now:F2} m from A, need {need:F2} ± {_cfg.Alignment.HeightToleranceM:F2} m{(ok ? "  OK" : "")}";
        }

        private void DrawHandheldButtons()
        {
            bool live = _space.Ready && InputEnabled;
            GUI.enabled = live;
            if (GUI.Button(TowelRect, "Towel")) Raise(new Intent(IntentKind.TowelToggle));
            if (GUI.Button(DropRect, "Drop")) Raise(new Intent(IntentKind.Drop));
            if (GUI.Button(Bag1Rect, "Bag 1")) Raise(new Intent(IntentKind.SwapBag1));
            if (GUI.Button(Bag2Rect, "Bag 2")) Raise(new Intent(IntentKind.SwapBag2));
            GUI.enabled = true;
            float progress = Mathf.Clamp01(_abortHeld / _input.AbortHoldS);
            GUI.Box(AbortRect, _abortFired ? "Stopped" : progress > 0f ? $"Stopping... {progress:P0}" : $"Hold to stop ({_input.AbortHoldS:0}s)");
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
        }
    }
}

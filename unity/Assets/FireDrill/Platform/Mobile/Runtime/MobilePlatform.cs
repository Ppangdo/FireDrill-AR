using System;
using System.Collections.Generic;
using FireDrill.Core;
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
    /// width → ToggleDoor. Hands, the head-case display, the volume key and the instructor editor are separate
    /// modules: they raise intents through <see cref="Raise"/> and choices through <see cref="Choose"/>.</summary>
    public sealed class MobilePlatform : MonoBehaviour, IPlatform, IPlayerRig, IInteractionSource,
                                         IPlatformCalibration, IDoorStateConsumer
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
        private BuildingView _building;
        private IFloorMapSource _map;
        private TrackedBuildingSpace _space;
        private DoorCrossingDetector _doors;
        private StandingHeightMeter _standing;
        private Camera _camera;
        private ARRaycastManager _rays;
        private readonly List<ARRaycastHit> _hits = new List<ARRaycastHit>();

        private long? _frameNs;           // capture time of the newest camera frame
        private bool _appPaused;
        private Vec3 _head, _forward = new Vec3(0, 0, 1);
        private int _alignment;           // alignment generation: every confirmed A/B pair increments it
        private int _step;                // 0: waiting for A, 1: waiting for B
        private Vector3 _worldA;
        private string _feedback = "";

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

        // ---- IInteractionSource --------------------------------------------

        public event Action<Intent> IntentRaised;
        public string FocusedTargetId { get; set; }

        /// <summary>Intents from the hand, gaze or volume-key modules. Dropped while input is disabled (paused).</summary>
        public void Raise(Intent intent)
        {
            if (intent.Kind == IntentKind.Abort || InputEnabled) IntentRaised?.Invoke(intent);
        }

        /// <summary>A dialogue choice made by gaze or hand (0-based).</summary>
        public void Choose(int index) => ChoiceKey?.Invoke(index);

        // ---- IPlatformCalibration / IDoorStateConsumer ----------------------

        public bool CalibrationDone => _space.Ready && _standing.Done;
        public string ParticipantCode => _cfg.ParticipantCode;
        public Func<string, bool> IsDoorOpen { private get; set; }

        /// <summary>Alignment generation (0 = never aligned).</summary>
        public int Alignment => _alignment;
        public string Feedback => _feedback;
        public int AlignmentStep => _step;
        public TrackedBuildingSpace TrackedSpace => _space;

        private void Init(PlatformContext ctx)
        {
            _cfg = ctx.Mobile;
            _building = ctx.Building;
            _map = ctx.Map;
            _space = new TrackedBuildingSpace(_building);
            _doors = new DoorCrossingDetector(_map.Graph, _cfg.DoorCrossing);
            _standing = new StandingHeightMeter(_cfg.Rig.StandingAverageS, _cfg.Rig.DefaultStandingM);
            if (!_map.TryGetAnchors(out _, out _))
                throw new InvalidOperationException("the floor map has no A/B anchors");
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            BuildArRig(ctx.Parent);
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
            _camera.nearClipPlane = 0.05f;
            _camera.farClipPlane = 40f;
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
            if (!SessionTracking)
            {
                if (_space.Tracking) LoseTracking("tracking lost: " + ARSession.notTrackingReason);
                return;
            }
            var t = _camera.transform;
            long ns = _frameNs ?? (long)(Time.realtimeSinceStartupAsDouble * 1e9);
            _space.Observe(ns, PoseProbe?.Invoke() ?? new Pose(t.position, t.rotation));

            if (!_space.Ready)
            {
                HandleAlignmentTouch();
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
                return;
            }
            var crossing = _doors.Observe(_head, stamp * 1e-9, _alignment);
            if (crossing.HasValue && IsDoorOpen != null && !IsDoorOpen(crossing.Value.EdgeId))
            {
                Debug.Log($"[FireDrill] mobile door crossing {crossing.Value}");
                IntentRaised?.Invoke(new Intent(IntentKind.ToggleDoor, crossing.Value.EdgeId));
            }
        }

        private void LoseTracking(string why)
        {
            if (_space.Tracking || _space.Ready) Debug.Log("[FireDrill] mobile " + why + " → realign A/B");
            _space.LoseTracking();
            _doors.Reset();
            _step = 0;
            _feedback = why;
        }

        // ---- temporary two-point alignment by touch (handheld, before wearing the case) ----------

        private void HandleAlignmentTouch()
        {
            var touch = Touchscreen.current?.primaryTouch;
            if (touch == null || !touch.press.wasReleasedThisFrame) return;
            var pixel = touch.position.ReadValue();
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

        /// <summary>Place BuildingRoot from the real floor corners A and B (world, tracked) and resume.
        /// False when the pair fails the baseline/height check or the session is not tracking.</summary>
        public bool TryAlign(Vector3 worldA, Vector3 worldB)
        {
            _step = 0;
            var check = TwoPointAlignment.Validate(worldA, worldB, _cfg.Alignment.MinBaselineM, _cfg.Alignment.HeightToleranceM);
            if (check != TwoPointAlignment.Check.Ok || !_space.Tracking)
            {
                _feedback = check != TwoPointAlignment.Check.Ok ? $"A/B rejected ({check}). Tap A again." : "Not tracking.";
                return false;
            }
            _map.TryGetAnchors(out var a, out var b);
            var root = TwoPointAlignment.Solve(worldA, worldB, a, b);
            _building.transform.SetPositionAndRotation(root.position, root.rotation);
            _alignment++;
            _doors.Reset();
            _space.ConfirmAlignment();
            _feedback = "";
            Debug.Log($"[FireDrill] mobile alignment #{_alignment}: A={worldA} B={worldB} root={root.position} yaw={root.rotation.eulerAngles.y:0.0}");
            return true;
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

        private void OnGUI()
        {
            if (_space.Ready) return;
            float scale = Mathf.Max(1f, Screen.height / 540f);
            var matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float w = Screen.width / scale;
            string prompt = !SessionTracking ? "Tracking... move the phone slowly"
                          : _step == 0 ? "Align: tap floor corner A" : "Align: tap floor corner B";
            GUI.Box(new Rect(10, 10, w - 20, 54), prompt + (string.IsNullOrEmpty(_feedback) ? "" : "\n" + _feedback));
            GUI.matrix = matrix;
        }

        private void OnDestroy()
        {
            Screen.sleepTimeout = SleepTimeout.SystemSetting;
        }
    }
}

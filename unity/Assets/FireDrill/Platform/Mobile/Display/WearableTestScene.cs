using System;
using FireDrill.Core;
using FireDrill.Platform.Mobile.Input;
using FireDrill.Runtime;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FireDrill.Platform.Mobile.Display
{
    /// <summary>Small device check, separate from the floor probe (built by BuildWearableTest): AR camera view through
    /// the lens composite, a UiRoot panel routed to the UI texture with three dialogue choices picked by gaze dwell,
    /// the volume-key long-press abort, and lens calibration. Gestures: two-finger tap = wearable / handheld view,
    /// three-finger tap = calibration on/off. Reference cubes are test fixtures, not training content.</summary>
    public sealed class WearableTestScene : MonoBehaviour
    {
        public Camera view;
        [TextArea] public string runtimeJson; // runtime.json copied at build time (UI reference resolution, font)
        public float frameDistanceM = 2f, frameWidthM = 0.9f, frameHeightM = 2f, barM = 0.04f;

        private LensCompositor _lens;
        private LensCalibration _calibration;
        private VolumeAbort _abort;
        private VolumeKeyHub _hub;
        private ChoiceGazeInput _choices;
        private UIDocument _doc;
        private Label _speaker, _line;
        private VisualElement _container;
        private int _round, _events, _gestureMax;
        private string _last = "-", _error;
        private bool _aborted;

        private void Start()
        {
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            try { Build(); }
            catch (Exception e) { _error = e.ToString(); Debug.LogException(e); }
        }

        private void Build()
        {
            if (view == null) view = Camera.main;
            var lensCfg = MobileConfigFiles.LoadLens();
            var inputCfg = MobileConfigFiles.LoadInput();
            var rt = FireDrillJson.Deserialize<RuntimeConfig>(runtimeJson);

            _lens = LensCompositor.Create(view, lensCfg);
            _hub = VolumeKeyHub.Get(inputCfg.CaptureVolumeKeys);
            _hub.KeyChanged += _ => _events++;
            _abort = gameObject.AddComponent<VolumeAbort>();
            _abort.Init(_hub, inputCfg);
            _abort.LongPressed += () => _aborted = true;
            _calibration = gameObject.AddComponent<LensCalibration>();
            _calibration.Init(_lens, _hub, _abort);

            var uiGo = new GameObject("UiRoot (test)");
            _doc = UiPanel.Create(uiGo, rt.Ui, "UiRoot", 5, out _);
            var root = _doc.rootVisualElement;
            foreach (var name in new[] { "hud", "start", "ending", "aborted" }) UiPanel.Show(root.Q(name), false);
            UiPanel.Show(root.Q("dialogue"), true);
            _speaker = root.Q<Label>("speaker");
            _line = root.Q<Label>("line");
            _container = root.Q(ChoiceGazeInput.ContainerName);
            _choices = uiGo.AddComponent<ChoiceGazeInput>();
            _choices.Init(_doc, view, inputCfg);
            _choices.Selected += (i, source) => _last = $"choice {i + 1} by {source}";
            NewRound();
            BuildFrame();
        }

        private void NewRound()
        {
            _round++;
            _container.Clear();
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                var b = new Button(() => { _last = $"choice {index + 1} clicked"; NewRound(); }) { text = $"{i + 1}. Option {(char)('A' + i)} (round {_round})" };
                b.AddToClassList(ChoiceGazeInput.ChoiceClass);
                _container.Add(b);
            }
        }

        // A door-sized frame straight ahead of the start pose: compare its size with a real door at the same distance.
        private void BuildFrame()
        {
            var root = new GameObject("Reference frame").transform;
            var fwd = Vector3.ProjectOnPlane(view.transform.forward, Vector3.up).normalized;
            if (fwd.sqrMagnitude < 0.5f) fwd = Vector3.forward;
            root.position = view.transform.position + fwd * frameDistanceM;
            root.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            void Bar(Vector3 localCenter, Vector3 size)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(g.GetComponent<Collider>());
                g.transform.SetParent(root, false);
                g.transform.localPosition = localCenter;
                g.transform.localScale = size;
            }
            // No floor detection here: the frame is centred on the start eye height, compare widths.
            float bottom = -frameHeightM / 2, top = frameHeightM / 2;
            Bar(new Vector3(-frameWidthM / 2, (bottom + top) / 2, 0), new Vector3(barM, frameHeightM, barM));
            Bar(new Vector3(frameWidthM / 2, (bottom + top) / 2, 0), new Vector3(barM, frameHeightM, barM));
            Bar(new Vector3(0, top, 0), new Vector3(frameWidthM + barM, barM, barM));
            Bar(new Vector3(0, bottom, 0), new Vector3(frameWidthM + barM, barM, barM));
            new GameObject("Light").AddComponent<Light>().type = LightType.Directional;
        }

        private void Update()
        {
            if (_line == null) return;
            Gestures();
            _speaker.text = _aborted ? "ABORTED (volume long press)" : "Wearable test";
            var l = _lens.Layout;
            _line.text = $"{_last} · gaze {_choices.GazeIndex + 1} {_choices.GazeProgress:P0}\n" +
                         $"volume events {_events} · aborts {_abort.Fired} · keys {(_hub.Source.Available ? "on" : "off")}\n" +
                         $"{(_lens.enabled ? "wearable" : "handheld")} · scale {_lens.Config.Scale:0.00} · sep {_lens.Config.LensSeparationMm:0.0}mm · " +
                         $"k1 {_lens.Config.K1:0.00} k2 {_lens.Config.K2:0.00} · {l.PxPerMm * 25.4f:0}dpi {Screen.width}x{Screen.height}" +
                         (_calibration.Status.Length > 0 ? "\n" + _calibration.Status : "");
        }

        private void Gestures()
        {
            var screen = Touchscreen.current;
            if (screen == null) return;
            int n = 0;
            foreach (var t in screen.touches) if (t.press.isPressed) n++;
            if (n > 0) { _gestureMax = Mathf.Max(_gestureMax, n); return; }
            if (_gestureMax >= 2) Debug.Log($"[WearableTest] {_gestureMax}-finger tap");
            if (_gestureMax == 2) _lens.enabled = !_lens.enabled;
            else if (_gestureMax == 3)
            {
                if (_calibration.Active) _calibration.End(true);
                else _calibration.Begin();
            }
            _gestureMax = 0;
        }

        private void OnGUI()
        {
            if (_error == null) return;
            GUI.Label(new Rect(20, 20, Screen.width - 40, Screen.height - 40), _error);
        }
    }
}

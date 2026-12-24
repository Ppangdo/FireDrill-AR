using System;
using System.Collections.Generic;
using FireDrill.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace FireDrill.Platform.Mobile.Input
{
    /// <summary>Wearable dialogue choices (SPEC_MOBILE 6): reads the choice buttons of a UI Toolkit document
    /// (container "choices", buttons with class "choice", as UiRoot builds them), finds the one under the screen centre
    /// (gaze) and the one the hand points at, and selects with <see cref="ChoiceSelector"/>. The selection is raised as
    /// <see cref="Selected"/> and, unless <see cref="SubmitToButton"/> is off, sent to the button as a submit so UiRoot's
    /// own click handler runs. The UI texture has the scene camera's aspect, so viewport (0.5, 0.5) is the gaze point.</summary>
    public sealed class ChoiceGazeInput : MonoBehaviour
    {
        public const string ContainerName = "choices";
        public const string ChoiceClass = "choice";

        private UIDocument _doc;
        private Camera _view;
        private MobileInputConfig _cfg;
        private ChoiceSelector _selector;
        private readonly List<Button> _buttons = new List<Button>();
        private VisualElement _dot, _fill;
        private Color _fillColor;

        public IHandPointer Hand { get; set; }
        /// <summary>Observation clock (ns) for the gaze ray. Default: realtime; the AR adapter sets the camera frame time.</summary>
        public Func<long> GazeClock { get; set; } = () => (long)(Time.realtimeSinceStartupAsDouble * 1e9);
        public bool SubmitToButton { get; set; } = true;
        /// <summary>false while paused or outside a run (SPEC_MOBILE 6.1).</summary>
        public bool InputEnabled { get; set; } = true;

        public event Action<int, ChoiceSource> Selected;
        public int GazeIndex => _selector?.GazeIndex ?? -1;
        public double GazeProgress => _selector?.GazeProgress ?? 0;
        public int ChoiceCount => _buttons.Count;

        public void Init(UIDocument doc, Camera view, MobileInputConfig cfg)
        {
            _doc = doc;
            _view = view;
            _cfg = cfg;
            _selector = new ChoiceSelector(cfg.GazeDwellS, cfg.ObservationMaxGapS, cfg.HandMaxAgeS);
            if (!ColorUtility.TryParseHtmlString(cfg.ChoiceUi.FillColor, out _fillColor)) _fillColor = Color.white;
        }

        private void Update() => Step();

        /// <summary>One frame (public for tests).</summary>
        public int Step()
        {
            if (_doc == null || _doc.rootVisualElement == null) return -1;
            var root = _doc.rootVisualElement;
            EnsureDot(root);
            bool changed = Collect(root);
            if (changed) _selector.ChoicesChanged();
            bool active = InputEnabled && _buttons.Count > 0;
            _dot.style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
            if (!active) { ShowFill(null, 0); return -1; }

            var size = PanelSize(root);
            long gazeNs = GazeClock();
            int gaze = Hit(new Vector2(size.x * 0.5f, size.y * 0.5f));

            bool handValid = false, pressed = false;
            int handIndex = -1;
            long handNs = 0;
            if (Hand != null && Hand.TryGetPointer(out var ray, out pressed, out handNs))
            {
                handValid = true;
                if (TryProject(ray, size, out var p)) handIndex = Hit(p);
            }

            int pick = _selector.Update(gaze, gazeNs, handValid, handIndex, pressed, handNs);
            int shown = _selector.GazeIndex;
            ShowFill(shown >= 0 && shown < _buttons.Count ? _buttons[shown] : null, (float)_selector.GazeProgress);
            if (pick < 0 || pick >= _buttons.Count) return -1;

            var button = _buttons[pick];
            Selected?.Invoke(pick, _selector.LastSource);
            if (SubmitToButton) Submit(button);
            return pick;
        }

        /// <summary>Panel point (top-left origin, panel units) for a world ray from the hand: intersect a plane
        /// hand_ui_distance_m in front of the camera, then project with the scene camera.</summary>
        public bool TryProject(Ray ray, Vector2 panelSize, out Vector2 panelPoint)
        {
            panelPoint = default;
            if (_view == null) return false;
            var cam = _view.transform;
            float along = Vector3.Dot(ray.direction, cam.forward);
            if (along <= 1e-4f) return false;
            float t = (_cfg.HandUiDistanceM - Vector3.Dot(ray.origin - cam.position, cam.forward)) / along;
            if (t < 0) return false;
            var vp = _view.WorldToViewportPoint(ray.GetPoint(t));
            if (vp.z <= 0) return false;
            panelPoint = new Vector2(vp.x * panelSize.x, (1f - vp.y) * panelSize.y);
            return true;
        }

        private static Vector2 PanelSize(VisualElement root)
        {
            var r = root.panel?.visualTree.layout ?? root.layout;
            return new Vector2(r.width, r.height);
        }

        private int Hit(Vector2 p)
        {
            for (int i = 0; i < _buttons.Count; i++)
                if (_buttons[i].worldBound.Contains(p)) return i;
            return -1;
        }

        private bool Collect(VisualElement root)
        {
            var container = root.Q(ContainerName);
            int n = 0;
            bool changed = false;
            if (container != null && IsShown(container))
            {
                foreach (var child in container.Children())
                {
                    if (!(child is Button b) || !b.ClassListContains(ChoiceClass)) continue;
                    if (n >= _buttons.Count) { _buttons.Add(b); changed = true; }
                    else if (_buttons[n] != b) { _buttons[n] = b; changed = true; }
                    n++;
                }
            }
            if (_buttons.Count != n) { _buttons.RemoveRange(n, _buttons.Count - n); changed = true; }
            return changed;
        }

        private static bool IsShown(VisualElement e)
        {
            for (; e != null; e = e.parent)
                if (e.resolvedStyle.display == DisplayStyle.None || e.style.display == DisplayStyle.None) return false;
            return true;
        }

        private void EnsureDot(VisualElement root)
        {
            if (_dot != null && _dot.parent == root) return;
            float d = _cfg.ChoiceUi.GazeDotPx;
            _dot = new VisualElement { name = "gaze-dot", pickingMode = PickingMode.Ignore };
            var s = _dot.style;
            s.position = Position.Absolute;
            s.left = Length.Percent(50);
            s.top = Length.Percent(50);
            s.width = d;
            s.height = d;
            s.marginLeft = -d / 2;
            s.marginTop = -d / 2;
            s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = d / 2;
            s.backgroundColor = _fillColor;
            root.Add(_dot);
        }

        private void ShowFill(Button target, float progress)
        {
            if (target == null || progress <= 0)
            {
                _fill?.RemoveFromHierarchy();
                return;
            }
            if (_fill == null)
            {
                _fill = new VisualElement { name = "gaze-fill", pickingMode = PickingMode.Ignore };
                _fill.style.position = Position.Absolute;
                _fill.style.left = 0;
                _fill.style.bottom = 0;
                _fill.style.height = _cfg.ChoiceUi.FillHeightPx;
                _fill.style.backgroundColor = _fillColor;
            }
            if (_fill.parent != target) target.Add(_fill);
            _fill.style.width = Length.Percent(progress * 100f);
        }

        private static void Submit(Button button)
        {
            using (var e = NavigationSubmitEvent.GetPooled())
            {
                e.target = button;
                button.SendEvent(e);
            }
        }
    }
}

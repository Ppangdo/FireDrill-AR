using System.Collections;
using System.IO;
using FireDrill.Core;
using FireDrill.Platform.Mobile.Display;
using FireDrill.Platform.Mobile.Input;
using FireDrill.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace FireDrill.Tests.MobilePlayMode
{
    /// <summary>Wearable display (SPEC_MOBILE 5.1): UI panels routed to the UI texture (PC path unchanged), the lens
    /// composite, and gaze / hand choice selection on real UI Toolkit buttons.</summary>
    public sealed class WearableDisplayTests
    {
        private static string ConfigDir => Path.Combine(Application.dataPath, "FireDrill", "Config");
        private static RuntimeConfig.UiSettings Ui => ConfigSet.Load(ConfigDir).Runtime.Ui;
        private static bool NoGpu => SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null;

        private GameObject _a, _b, _cam;
        private static readonly System.Collections.Generic.List<PanelSettings> Panels = new System.Collections.Generic.List<PanelSettings>();

        [TearDown]
        public void TearDown()
        {
            UiPanel.RouteTo(null);
            foreach (var go in new[] { _a, _b, _cam }) if (go != null) Object.Destroy(go);
            foreach (var p in Panels) if (p != null) Object.DestroyImmediate(p);
            Panels.Clear();
            foreach (var c in Object.FindObjectsByType<LensCompositor>()) Object.Destroy(c.gameObject);
        }

        private static UIDocument Panel(string name, int order, out PanelSettings panel, out GameObject go)
        {
            go = new GameObject(name);
            var doc = UiPanel.Create(go, Ui, "UiRoot", order, out panel);
            Panels.Add(panel);
            doc.rootVisualElement.Clear();
            return doc;
        }

        private static VisualElement Box(VisualElement root, Color color, float left, float width)
        {
            var e = new VisualElement();
            e.style.position = Position.Absolute;
            e.style.left = Length.Percent(left);
            e.style.width = Length.Percent(width);
            e.style.top = 0;
            e.style.bottom = 0;
            e.style.backgroundColor = color;
            root.Add(e);
            return e;
        }

        [UnityTest]
        public IEnumerator Pc_panels_draw_to_the_screen_when_not_routed()
        {
            Panel("pc", 5, out var panel, out _a);
            yield return null;
            Assert.IsNull(UiPanel.RoutedTexture);
            Assert.IsNull(panel.targetTexture, "PC: no target texture");
            Assert.IsFalse(panel.clearColor);
        }

        [UnityTest]
        public IEnumerator Routed_panels_share_the_ui_texture_and_both_render()
        {
            var lower = Panel("lower", 5, out var p1, out _a);
            Box(lower.rootVisualElement, Color.red, 0, 50);
            var rt = new RenderTexture(512, 256, 24, RenderTextureFormat.ARGB32);
            UiPanel.RouteTo(rt);
            var upper = Panel("upper", 10, out var p2, out _b); // created after the route: picks it up too
            Box(upper.rootVisualElement, Color.blue, 50, 50);
            Assert.AreSame(rt, p1.targetTexture);
            Assert.AreSame(rt, p2.targetTexture);
            Assert.IsTrue(p1.clearColor, "bottom panel clears the shared texture");
            Assert.IsFalse(p2.clearColor, "upper panel draws on top");
            for (int i = 0; i < 4; i++) yield return null;

            if (!NoGpu)
            {
                var px = Read(rt);
                var left = px.GetPixel(128, 128);
                var right = px.GetPixel(384, 128);
                Object.Destroy(px);
                Assert.Greater(left.r, 0.5f, "lower panel survives the upper panel's draw: " + left);
                Assert.Greater(right.b, 0.5f, "upper panel visible: " + right);
            }

            UiPanel.RouteTo(null);
            Assert.IsNull(p1.targetTexture);
            Assert.IsNull(p2.targetTexture);
            Assert.IsFalse(p1.clearColor);
            rt.Release();
        }

        [UnityTest]
        public IEnumerator Compositor_routes_scene_and_ui_and_restores_handheld_view()
        {
            _cam = new GameObject("scene cam");
            var cam = _cam.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.red;
            int mask = cam.cullingMask;
            var cfg = MobileConfigFiles.LoadLens(ConfigDir, allowOverride: false);
            var lens = LensCompositor.Create(cam, cfg);
            lens.ScreenOverride = new Vector2Int(2340, 1080);
            lens.DeviceDpi = 500;
            lens.Apply(cfg);
            yield return null;

            Assert.AreSame(lens.SceneTexture, cam.targetTexture);
            Assert.AreSame(lens.UiTexture, UiPanel.RoutedTexture);
            Assert.AreEqual(cfg.RenderWidthPx, lens.SceneTexture.width);
            Assert.AreEqual(Mathf.RoundToInt(cfg.RenderWidthPx * 1080f / 2340f), lens.SceneTexture.height, "screen aspect kept");
            Assert.AreEqual(0, cam.cullingMask & (1 << cfg.DisplayLayer), "scene camera does not see the lens quads");
            Assert.IsTrue(DebugOverlay.HiddenWhileWearing);

            if (!NoGpu)
            {
                var screen = new RenderTexture(2340, 1080, 24, RenderTextureFormat.ARGB32);
                cam.Render();
                lens.DisplayCamera.targetTexture = screen;
                lens.DisplayCamera.Render();
                lens.DisplayCamera.targetTexture = null;
                var px = Read(screen);
                var l = lens.Layout;
                var leftCentre = px.GetPixel((int)l.LeftX, (int)l.CenterY);
                var rightCentre = px.GetPixel((int)l.RightX, (int)l.CenterY);
                var corner = px.GetPixel(2, 2);
                Object.Destroy(px);
                screen.Release();
                Assert.Greater(leftCentre.r, 0.5f, "left eye shows the scene: " + leftCentre);
                Assert.Greater(rightCentre.r, 0.5f, "right eye shows the scene: " + rightCentre);
                Assert.Less(corner.r, 0.1f, "outside the eye image is black: " + corner);
            }

            // Touch mapping: each lens centre is the middle of the UI texture.
            var mid = lens.ScreenToPanel(new Vector2(lens.Layout.RightX, lens.Layout.CenterY));
            Assert.AreEqual(lens.UiTexture.width / 2f, mid.x, 0.5f);
            Assert.AreEqual(lens.UiTexture.height / 2f, mid.y, 0.5f);

            lens.enabled = false;
            Assert.IsNull(cam.targetTexture, "handheld: scene camera back on the screen");
            Assert.AreEqual(mask, cam.cullingMask);
            Assert.IsNull(UiPanel.RoutedTexture);
            Assert.IsFalse(DebugOverlay.HiddenWhileWearing);
        }

        [UnityTest]
        public IEnumerator Gaze_dwell_and_hand_press_click_the_choice_buttons()
        {
            _cam = new GameObject("view");
            var cam = _cam.AddComponent<Camera>();
            var doc = Panel("choices", 5, out _, out _a);
            var container = new VisualElement { name = ChoiceGazeInput.ContainerName };
            container.style.position = Position.Absolute;
            container.style.left = container.style.right = container.style.top = container.style.bottom = 0;
            doc.rootVisualElement.Add(container);
            var clicks = new int[3];
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                var b = new Button(() => clicks[index]++) { text = "choice " + i };
                b.AddToClassList(ChoiceGazeInput.ChoiceClass);
                b.style.flexGrow = 1;
                b.style.marginTop = b.style.marginBottom = 0;
                container.Add(b);
            }
            var input = MobileConfigFiles.LoadInput(ConfigDir);
            var gaze = _a.AddComponent<ChoiceGazeInput>();
            gaze.enabled = false; // stepped by hand below
            gaze.Init(doc, cam, input);
            long now = 0;
            gaze.GazeClock = () => now;
            yield return null;
            yield return null;

            // Gaze: the screen centre is on the middle button.
            int picked = -1;
            for (int frame = 0; frame < 100 && picked < 0; frame++)
            {
                now += 50_000_000;
                picked = gaze.Step();
                if (frame == 10) Assert.AreEqual(1, gaze.GazeIndex);
            }
            Assert.AreEqual(1, picked);
            Assert.AreEqual(1, clicks[1], "submit reached the button's click handler");
            Assert.AreEqual(input.GazeDwellS, (now - 50_000_000) / 1e9, 0.051, "selected after the dwell time");

            // Hand: point at the top button and press.
            var hand = new FakeHandPointer { Visible = true, Ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.85f, 0)) };
            gaze.Hand = hand;
            now += 50_000_000; hand.TimestampNs = now; Assert.AreEqual(-1, gaze.Step());
            now += 50_000_000; hand.TimestampNs = now; hand.Pressed = true;
            Assert.AreEqual(0, gaze.Step());
            Assert.AreEqual(1, clicks[0]);
        }

        private static Texture2D Read(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            return tex;
        }
    }
}

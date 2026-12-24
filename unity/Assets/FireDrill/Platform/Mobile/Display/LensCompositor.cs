using FireDrill.Core;
using FireDrill.Runtime;
using UnityEngine;

namespace FireDrill.Platform.Mobile.Display
{
    /// <summary>Wearable screen (SPEC_MOBILE 5.1, STACK 6). The scene camera (AR background + virtual scene) renders
    /// into <see cref="SceneTexture"/>, every UI Toolkit panel into the transparent <see cref="UiTexture"/>
    /// (UiPanel.RouteTo); a display camera that sees only display_layer draws one quad per eye with
    /// LensComposite.shader, which blends the UI over the scene and applies the radial pre-distortion. Both textures keep
    /// the screen aspect so the AR camera projection stays valid. Disabling the component restores the plain handheld
    /// view (instructor mode): scene camera to the screen, panels to the screen, debug overlay allowed.</summary>
    public sealed class LensCompositor : MonoBehaviour
    {
        public const string ShaderResource = "FireDrillLens/LensComposite";

        public Camera SceneCamera { get; private set; }
        public MobileLensConfig Config { get; private set; }
        public RenderTexture SceneTexture { get; private set; }
        public RenderTexture UiTexture { get; private set; }
        public LensLayout Layout { get; private set; }
        public Camera DisplayCamera => _display;
        /// <summary>Calibration grid over each eye image (straight lines should look straight through the lens).</summary>
        public bool Grid { get; set; }
        /// <summary>Screen size used for the layout; null = Screen.width/height (tests set it).</summary>
        public Vector2Int? ScreenOverride { get; set; }
        public float DeviceDpi { get; set; }

        private Camera _display;
        private Material _material;
        private Mesh _mesh;
        private MeshRenderer _quads;
        private int _sceneMask;
        private Vector2Int _builtFor;
        private bool _routed;

        private static readonly int SceneTex = Shader.PropertyToID("_SceneTex");
        private static readonly int UiTex = Shader.PropertyToID("_UiTex");
        private static readonly int PxPerMm = Shader.PropertyToID("_PxPerMm");
        private static readonly int ImageMm = Shader.PropertyToID("_ImageMm");
        private static readonly int Dist = Shader.PropertyToID("_Dist");
        private static readonly int UiPremul = Shader.PropertyToID("_UiPremul");
        private static readonly int GridId = Shader.PropertyToID("_Grid");

        public static LensCompositor Create(Camera sceneCamera, MobileLensConfig config)
        {
            var go = new GameObject("Lens compositor");
            go.SetActive(false);
            var c = go.AddComponent<LensCompositor>();
            c.SceneCamera = sceneCamera;
            c.Config = config;
            c.DeviceDpi = ScreenDensity.Current.LensDpi; // xdpi on Android (12/08: Screen.dpi was 20 % off)
            go.SetActive(true);
            return c;
        }

        /// <summary>Use new lens values (calibration). The textures are rebuilt only when their size changes.</summary>
        public void Apply(MobileLensConfig config)
        {
            Config = config;
            _builtFor = default;
            if (isActiveAndEnabled) Rebuild();
        }

        private void OnEnable()
        {
            if (SceneCamera == null || Config == null) return;
            var shader = Resources.Load<Shader>(ShaderResource);
            if (shader == null) { Debug.LogError("[Mobile] missing shader " + ShaderResource); enabled = false; return; }
            _material ??= new Material(shader);
            if (_display == null) BuildDisplay();
            _display.enabled = true;
            _sceneMask = SceneCamera.cullingMask;
            SceneCamera.cullingMask &= ~(1 << Config.DisplayLayer);
            _builtFor = default;
            Rebuild();
            DebugOverlay.HiddenWhileWearing = true;
        }

        private void OnDisable()
        {
            if (_routed) { UiPanel.RouteTo(null); _routed = false; }
            DebugOverlay.HiddenWhileWearing = false;
            if (SceneCamera != null)
            {
                SceneCamera.targetTexture = null;
                SceneCamera.cullingMask = _sceneMask;
            }
            if (_display != null) _display.enabled = false;
        }

        private void OnDestroy()
        {
            Release();
            if (_material != null) Destroy(_material);
            if (_mesh != null) Destroy(_mesh);
        }

        private void LateUpdate()
        {
            if (SceneCamera == null) return;
            if (CurrentScreen() != _builtFor) Rebuild();
            UpdateMaterial();
        }

        private Vector2Int CurrentScreen() => ScreenOverride ?? new Vector2Int(Screen.width, Screen.height);

        private void BuildDisplay()
        {
            var go = new GameObject("Lens display camera") { layer = Config.DisplayLayer };
            go.transform.SetParent(transform, false);
            _display = go.AddComponent<Camera>();
            _display.orthographic = true;
            _display.cullingMask = 1 << Config.DisplayLayer;
            _display.clearFlags = CameraClearFlags.SolidColor;
            _display.backgroundColor = Color.black;
            _display.nearClipPlane = 0.01f;
            _display.farClipPlane = 10f;
            _display.depth = SceneCamera.depth + 1;
            _display.allowHDR = false;
            _display.allowMSAA = false;
            _display.useOcclusionCulling = false;

            var quads = new GameObject("Lens quads") { layer = Config.DisplayLayer };
            quads.transform.SetParent(transform, false); // pixel space: bottom-left corner at the compositor origin
            _mesh = new Mesh { name = "Lens quads" };
            quads.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _quads = quads.AddComponent<MeshRenderer>();
            _quads.sharedMaterial = _material;
            _quads.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _quads.receiveShadows = false;
        }

        private void Rebuild()
        {
            var screen = CurrentScreen();
            if (screen.x <= 0 || screen.y <= 0) return;
            _builtFor = screen;
            Layout = new LensLayout(Config, screen.x, screen.y, DeviceDpi);

            int w = Config.RenderWidthPx, h = Mathf.Max(1, Mathf.RoundToInt(w * (float)screen.y / screen.x));
            if (SceneTexture == null || SceneTexture.width != w || SceneTexture.height != h)
            {
                Release();
                SceneTexture = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = "Lens scene" };
                UiTexture = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = "Lens UI" };
                SceneTexture.Create();
                UiTexture.Create();
                var active = RenderTexture.active; // transparent until a panel draws (no panel = no UI)
                RenderTexture.active = UiTexture;
                GL.Clear(true, true, Color.clear);
                RenderTexture.active = active;
            }
            SceneCamera.targetTexture = SceneTexture;
            // Worn, no touch reaches a panel (L4 4.3): every screen point maps outside the UI texture. ScreenToPanel
            // below stays for tests and a future handheld lens view.
            UiPanel.RouteTo(UiTexture, NoTouch);
            _routed = true;

            // Display camera: one world unit = one screen pixel, origin at the bottom-left corner.
            _display.orthographicSize = screen.y / 2f;
            _display.transform.localPosition = new Vector3(screen.x / 2f, screen.y / 2f, -1f);
            _display.transform.localRotation = Quaternion.identity;
            BuildMesh(screen);
            UpdateMaterial();
        }

        private void BuildMesh(Vector2Int s)
        {
            var l = Layout;
            float split = Mathf.Clamp(l.SplitX, 0, s.x);
            var v = new[]
            {
                new Vector3(0, 0, 1), new Vector3(split, 0, 1), new Vector3(split, s.y, 1), new Vector3(0, s.y, 1),
                new Vector3(split, 0, 1), new Vector3(s.x, 0, 1), new Vector3(s.x, s.y, 1), new Vector3(split, s.y, 1),
            };
            var px = new Vector2[8];
            var center = new Vector2[8];
            for (int i = 0; i < 8; i++)
            {
                px[i] = new Vector2(v[i].x, v[i].y);
                center[i] = new Vector2(i < 4 ? l.LeftX : l.RightX, l.CenterY);
            }
            _mesh.Clear();
            _mesh.vertices = v;
            _mesh.uv = px;
            _mesh.uv2 = center;
            _mesh.triangles = new[] { 0, 2, 1, 0, 3, 2, 4, 6, 5, 4, 7, 6 };
            _mesh.bounds = new Bounds(new Vector3(s.x / 2f, s.y / 2f, 1), new Vector3(s.x, s.y, 1));
        }

        private void UpdateMaterial()
        {
            if (_material == null) return;
            var l = Layout;
            _material.SetTexture(SceneTex, SceneTexture);
            _material.SetTexture(UiTex, UiTexture);
            _material.SetFloat(PxPerMm, l.PxPerMm);
            _material.SetVector(ImageMm, new Vector4(l.ImageWmm, l.ImageHmm, 0, 0));
            _material.SetVector(Dist, new Vector4(l.K1, l.K2, l.InvRadius2, 0));
            _material.SetFloat(UiPremul, Config.UiPremultiplied ? 1 : 0);
            var cal = Config.Calibration;
            _material.SetVector(GridId, new Vector4(cal.GridLines, Grid ? cal.GridAlpha : 0, 0, 0));
        }

        private static Vector2 NoTouch(Vector2 screen) => new Vector2(float.NaN, float.NaN);

        /// <summary>Touch on the wearable screen → UI panel point, through the same lens mapping (either eye).</summary>
        public Vector2 ScreenToPanel(Vector2 screen)
        {
            if (UiTexture == null || !LensMath.ScreenToSource(Layout, screen.x, screen.y, out var u, out var v, out _))
                return new Vector2(float.NaN, float.NaN);
            return new Vector2(u * UiTexture.width, (1f - v) * UiTexture.height);
        }

        private void Release()
        {
            if (SceneCamera != null && SceneCamera.targetTexture == SceneTexture) SceneCamera.targetTexture = null;
            if (SceneTexture != null) { SceneTexture.Release(); Destroy(SceneTexture); }
            if (UiTexture != null)
            {
                if (UiPanel.RoutedTexture == UiTexture) { UiPanel.RouteTo(null); _routed = false; }
                UiTexture.Release();
                Destroy(UiTexture);
            }
            SceneTexture = UiTexture = null;
        }
    }
}

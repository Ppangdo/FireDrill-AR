using System;
using System.Collections.Generic;
using FireDrill.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace FireDrill.Runtime
{
    /// <summary>Creates a UIDocument from Resources/FireDrillUI/{uxml}.uxml + {uss}.uss with run-time PanelSettings
    /// (reference resolution from runtime.json) and the Korean font (UiFont). Shared by UiRoot and ReportView.
    /// Phone wearable (SPEC_MOBILE 5.1): <see cref="RouteTo"/> sends every panel to one transparent UI texture that the
    /// lens composite blends over the scene. Without a route (PC) panels draw to the screen as before.</summary>
    public static class UiPanel
    {
        public const string ResourceDir = "FireDrillUI/";

        private static readonly List<PanelSettings> Live = new List<PanelSettings>();
        private static Func<Vector2, Vector2> _screenToPanel;

        /// <summary>UI texture every panel renders into, or null (panels draw to the screen).</summary>
        public static RenderTexture RoutedTexture { get; private set; }

        public static UIDocument Create(GameObject host, RuntimeConfig.UiSettings ui, string uxml, int sortingOrder,
                                        out PanelSettings panel)
        {
            panel = ScriptableObject.CreateInstance<PanelSettings>();
            panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>(ResourceDir + "FireDrillTheme");
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(ui.ReferenceResolution[0], ui.ReferenceResolution[1]);
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 0.5f;
            panel.sortingOrder = sortingOrder;
            Live.RemoveAll(p => p == null);
            Live.Add(panel);
            if (RoutedTexture != null) Apply();

            host.SetActive(false); // UIDocument builds its tree on enable: set everything first
            var doc = host.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            if (uxml != null) doc.visualTreeAsset = Resources.Load<VisualTreeAsset>(ResourceDir + uxml); // null: built in code
            host.SetActive(true);

            var font = UiFont.Load(ui);
            if (font != null) doc.rootVisualElement.style.unityFontDefinition = FontDefinition.FromSDFFont(font);
            return doc;
        }

        /// <summary>Render all panels (existing and later ones) into <paramref name="texture"/>; null restores screen
        /// drawing. <paramref name="screenToPanel"/> maps a screen point (bottom-left origin) to the texture's panel
        /// point (top-left origin, NaN = outside) so touches still reach the UI.</summary>
        public static void RouteTo(RenderTexture texture, Func<Vector2, Vector2> screenToPanel = null)
        {
            var previous = _screenToPanel;
            RoutedTexture = texture;
            _screenToPanel = texture != null ? screenToPanel : null;
            Live.RemoveAll(p => p == null);
            if (texture != null) { Apply(); return; }
            foreach (var p in Live)
            {
                p.targetTexture = null;
                p.clearColor = false;
                // Never null: Unity wraps the function in a closure, and a null one throws on the next pointer event
                // (12/08 NullReferenceException in PanelSettings.SetScreenToPanelSpaceFunction). Identity is the
                // overlay panels' own default.
                if (previous != null) p.SetScreenToPanelSpaceFunction(ScreenIdentity);
            }
        }

        private static Vector2 ScreenIdentity(Vector2 screen) => screen;

        private static void Apply()
        {
            int lowest = int.MaxValue;
            foreach (var p in Live) lowest = Math.Min(lowest, (int)p.sortingOrder);
            bool cleared = false;
            foreach (var p in Live)
            {
                p.targetTexture = RoutedTexture;
                // Panels sharing one texture: only the bottom one clears it, the others draw on top.
                p.clearColor = !cleared && (int)p.sortingOrder == lowest;
                cleared |= p.clearColor;
                p.colorClearValue = Color.clear;
                if (_screenToPanel != null) p.SetScreenToPanelSpaceFunction(_screenToPanel);
            }
        }

        public static void Show(VisualElement e, bool on)
        {
            if (e != null) e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        public static bool Shown(VisualElement e) => e != null && e.style.display.value != DisplayStyle.None;
    }
}

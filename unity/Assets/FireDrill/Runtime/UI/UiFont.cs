using System;
using System.IO;
using System.Linq;
using FireDrill.Core;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;

namespace FireDrill.Runtime
{
    /// <summary>16.11 font: a dynamic font asset made at run time from Fonts/{ui.font_file}. When the file is missing
    /// the OS font ui.fallback_os_font is used with a warning (사람 결정 2026-11-11, instead of 16.1's error screen).
    /// Android has neither the file (StreamingAssets sits inside the APK) nor Malgun Gothic: there the phone's own
    /// CJK font under /system/fonts is used, so the Korean screens do not turn into empty boxes.</summary>
    public static class UiFont
    {
        private static FontAsset _cached;

        /// <summary>Where the font came from: the file path, "os:{name}", or null when nothing loaded.</summary>
        public static string Source { get; private set; }

        /// <summary>Android system font folder and the file names that carry Hangul, most likely first. Any other
        /// file there with one of <see cref="AndroidHints"/> in its name is tried after these.</summary>
        private const string AndroidFontDir = "/system/fonts";
        private static readonly string[] AndroidFonts = { "NotoSansCJK-Regular.ttc", "NotoSansKR-Regular.otf", "NotoSansCJKkr-Regular.otf" };
        private static readonly string[] AndroidHints = { "CJK", "KR", "Korean", "Hangul" };

        public static string FontPath(RuntimeConfig.UiSettings ui) =>
            Application.isEditor
                ? Path.Combine(Application.dataPath, "FireDrill", "Fonts", ui.FontFile)
                : Path.Combine(Application.streamingAssetsPath, "FireDrill", "Fonts", ui.FontFile);

        public static FontAsset Load(RuntimeConfig.UiSettings ui)
        {
            if (_cached != null) return _cached;
            var path = FontPath(ui);
            if (File.Exists(path))
            {
                _cached = FromFile(path, ui);
                if (_cached != null) { Source = path; return _cached; }
                Debug.LogWarning("[FireDrill] could not load font " + path);
            }
            else Debug.LogWarning($"[FireDrill] {path} is missing: using the OS font '{ui.FallbackOsFont}' (add the file for the demo)");
            _cached = FontAsset.CreateFontAsset(ui.FallbackOsFont, "Regular", ui.FontSamplingPt);
            Source = _cached != null ? "os:" + ui.FallbackOsFont : null;
            if (_cached == null && Application.platform == RuntimePlatform.Android) _cached = AndroidSystemFont(ui);
            if (_cached == null) Debug.LogError("[FireDrill] no Korean font available; text will not render");
            else Debug.Log("[FireDrill] UI font " + Source);
            return _cached;
        }

        private static FontAsset FromFile(string path, RuntimeConfig.UiSettings ui) =>
            FontAsset.CreateFontAsset(path, 0, ui.FontSamplingPt, ui.FontSamplingPt / 10, GlyphRenderMode.SDFAA,
                                      ui.FontAtlasPx, ui.FontAtlasPx);

        private static FontAsset AndroidSystemFont(RuntimeConfig.UiSettings ui)
        {
            string[] files;
            try { files = Directory.GetFiles(AndroidFontDir); }
            catch (Exception e) { Debug.LogWarning("[FireDrill] cannot list " + AndroidFontDir + ": " + e.Message); return null; }
            var names = files.Select(Path.GetFileName).ToList();
            var tries = AndroidFonts.Where(names.Contains)
                .Concat(names.Where(n => AndroidHints.Any(h => n.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0)).OrderBy(n => n))
                .Distinct();
            foreach (var name in tries)
            {
                var path = Path.Combine(AndroidFontDir, name);
                FontAsset font = null;
                try { font = FromFile(path, ui); }
                catch (Exception e) { Debug.LogWarning($"[FireDrill] font {path}: {e.Message}"); }
                if (font == null || !font.HasCharacter('가', false, true)) continue;
                Source = path;
                return font;
            }
            Debug.LogWarning("[FireDrill] no Hangul font in " + AndroidFontDir + ": " + string.Join(", ", names));
            return null;
        }
    }
}

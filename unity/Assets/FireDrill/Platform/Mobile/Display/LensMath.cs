using System;
using FireDrill.Core;

namespace FireDrill.Platform.Mobile.Display
{
    /// <summary>Where each eye image sits on the phone screen (pixels, bottom-left origin) for one mobile_lens.json.
    /// The left eye uses the screen up to <see cref="SplitX"/>, the right eye the rest.</summary>
    public readonly struct LensLayout
    {
        public readonly float ScreenW, ScreenH, PxPerMm, LeftX, RightX, CenterY, SplitX, ImageWmm, ImageHmm, K1, K2, InvRadius2;

        public LensLayout(MobileLensConfig c, float screenW, float screenH, float deviceDpi)
        {
            ScreenW = screenW;
            ScreenH = screenH;
            float dpi = c.ScreenDpi > 0 ? c.ScreenDpi : deviceDpi;
            PxPerMm = (dpi > 0 ? dpi : 96f) / 25.4f;
            float mid = screenW / 2f + c.HorizontalOffsetMm * PxPerMm;
            float half = c.LensSeparationMm / 2f * PxPerMm;
            LeftX = mid - half;
            RightX = mid + half;
            SplitX = mid;
            CenterY = screenH / 2f + c.VerticalOffsetMm * PxPerMm;
            ImageWmm = c.ImageWidthMm * c.Scale;
            ImageHmm = ImageWmm * screenH / screenW; // the scene and UI textures keep the screen aspect
            K1 = c.K1;
            K2 = c.K2;
            InvRadius2 = 1f / (c.DistortionRadiusMm * c.DistortionRadiusMm);
        }
    }

    /// <summary>Lens composite math shared by the shader (LensComposite.shader, same formula) and touch mapping:
    /// screen pixel → source texture uv. Offset from the eye's lens centre in mm, radial pre-distortion
    /// f = 1 + k1·r² + k2·r⁴ (r normalised to distortion_radius_mm), divided by the eye image size.</summary>
    public static class LensMath
    {
        /// <summary>Source uv (0..1, bottom-left) for a screen pixel. false when the pixel is outside the eye image.</summary>
        public static bool ScreenToSource(in LensLayout l, float x, float y, out float u, out float v, out bool rightEye)
        {
            rightEye = x >= l.SplitX;
            float cx = rightEye ? l.RightX : l.LeftX;
            float dx = (x - cx) / l.PxPerMm, dy = (y - l.CenterY) / l.PxPerMm;
            float r2 = (dx * dx + dy * dy) * l.InvRadius2;
            float f = 1f + l.K1 * r2 + l.K2 * r2 * r2;
            u = 0.5f + dx * f / l.ImageWmm;
            v = 0.5f + dy * f / l.ImageHmm;
            return u >= 0f && u <= 1f && v >= 0f && v <= 1f;
        }

        /// <summary>Screen pixel where source uv appears in one eye (inverse of <see cref="ScreenToSource"/>, Newton on
        /// the radial factor). Used by the calibration overlay and tests.</summary>
        public static void SourceToScreen(in LensLayout l, float u, float v, bool rightEye, out float x, out float y)
        {
            float sx = (u - 0.5f) * l.ImageWmm, sy = (v - 0.5f) * l.ImageHmm; // distorted offset, mm
            float s = (float)Math.Sqrt(sx * sx + sy * sy);
            float r = s; // solve r·f(r) = s for the undistorted radius r (mm)
            for (int i = 0; i < 20 && s > 0; i++)
            {
                float q = r * r * l.InvRadius2;
                float g = r * (1 + l.K1 * q + l.K2 * q * q) - s;
                float dg = 1 + 3 * l.K1 * q + 5 * l.K2 * q * q;
                if (Math.Abs(dg) < 1e-6f) break;
                r -= g / dg;
            }
            float k = s > 0 ? r / s : 1f;
            x = (rightEye ? l.RightX : l.LeftX) + sx * k * l.PxPerMm;
            y = l.CenterY + sy * k * l.PxPerMm;
        }
    }
}

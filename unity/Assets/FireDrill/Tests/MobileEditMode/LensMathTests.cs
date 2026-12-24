using System.IO;
using FireDrill.Core;
using FireDrill.Platform.Mobile.Display;
using FireDrill.Platform.Mobile.Input;
using NUnit.Framework;
using UnityEngine;

namespace FireDrill.Tests.Mobile
{
    /// <summary>Lens layout and the screen ↔ source mapping that the composite shader uses (SPEC_MOBILE 5.1), and the
    /// phone settings files.</summary>
    public sealed class LensMathTests
    {
        private static string ConfigDir => Path.Combine(Application.dataPath, "FireDrill", "Config");

        private static MobileLensConfig Lens() => MobileConfigFiles.LoadLens(ConfigDir, allowOverride: false);

        [Test]
        public void Settings_files_load_with_the_decided_values()
        {
            var lens = Lens();
            Assert.AreEqual(1, lens.SchemaVersion);
            Assert.Greater(lens.Scale, 0f);
            var input = MobileConfigFiles.LoadInput(ConfigDir);
            Assert.AreEqual(0.15f, input.HandleCheckRadiusM, 1e-6);
            Assert.AreEqual(0.5f, input.HandleHoldS, 1e-6);
            Assert.AreEqual(1.5f, input.GazeDwellS, 1e-6);
            Assert.AreEqual("trainee", input.AbortBy);
        }

        [Test]
        public void Lens_centres_follow_separation_and_offsets()
        {
            var c = Lens();
            c.ScreenDpi = 254; // 10 px per mm
            c.LensSeparationMm = 60;
            c.HorizontalOffsetMm = 2;
            c.VerticalOffsetMm = -3;
            var l = new LensLayout(c, 2000, 1000, 0);
            Assert.AreEqual(10f, l.PxPerMm, 1e-4);
            Assert.AreEqual(1020f - 300f, l.LeftX, 1e-3);
            Assert.AreEqual(1020f + 300f, l.RightX, 1e-3);
            Assert.AreEqual(1020f, l.SplitX, 1e-3);
            Assert.AreEqual(470f, l.CenterY, 1e-3);
            Assert.AreEqual(c.ImageWidthMm * c.Scale / 2f, l.ImageHmm, 1e-4, "image keeps the 2:1 screen aspect");
        }

        [Test]
        public void Lens_centre_shows_texture_centre_in_both_eyes()
        {
            var l = new LensLayout(Lens(), 2340, 1080, 500);
            Assert.IsTrue(LensMath.ScreenToSource(l, l.LeftX, l.CenterY, out var u, out var v, out var right));
            Assert.IsFalse(right);
            Assert.AreEqual(0.5f, u, 1e-5);
            Assert.AreEqual(0.5f, v, 1e-5);
            Assert.IsTrue(LensMath.ScreenToSource(l, l.RightX, l.CenterY, out u, out v, out right));
            Assert.IsTrue(right);
            Assert.AreEqual(0.5f, u, 1e-5);
        }

        [Test]
        public void Barrel_predistortion_pulls_edges_inward_and_inverts()
        {
            var c = Lens();
            c.K1 = 0.3f;
            c.K2 = 0.1f;
            var l = new LensLayout(c, 2340, 1080, 500);
            var flat = c.Clone();
            flat.K1 = flat.K2 = 0;
            var lf = new LensLayout(flat, 2340, 1080, 500);
            float x = l.LeftX + 8 * l.PxPerMm, y = l.CenterY + 5 * l.PxPerMm;
            LensMath.ScreenToSource(l, x, y, out var u, out var v, out _);
            LensMath.ScreenToSource(lf, x, y, out var uf, out var vf, out _);
            Assert.Greater(u, uf, "with k1 > 0 a screen pixel samples further out: the image is drawn smaller towards the edge");
            Assert.Greater(v, vf);

            LensMath.SourceToScreen(l, u, v, false, out var bx, out var by);
            Assert.AreEqual(x, bx, 0.01f);
            Assert.AreEqual(y, by, 0.01f);
        }

        [Test]
        public void Scale_magnifies_the_image()
        {
            var c = Lens();
            c.K1 = c.K2 = 0;
            var big = c.Clone();
            big.Scale = c.Scale * 2;
            var l1 = new LensLayout(c, 2340, 1080, 500);
            var l2 = new LensLayout(big, 2340, 1080, 500);
            LensMath.SourceToScreen(l1, 0.75f, 0.5f, false, out var x1, out _);
            LensMath.SourceToScreen(l2, 0.75f, 0.5f, false, out var x2, out _);
            Assert.AreEqual((x1 - l1.LeftX) * 2, x2 - l2.LeftX, 0.01f);
        }

        [Test]
        public void Pixels_outside_the_eye_image_are_black()
        {
            var l = new LensLayout(Lens(), 2340, 1080, 500);
            Assert.IsFalse(LensMath.ScreenToSource(l, 0, 0, out _, out _, out _), "far corner is outside the image");
        }
    }
}

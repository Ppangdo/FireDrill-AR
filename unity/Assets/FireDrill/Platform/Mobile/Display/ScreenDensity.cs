using UnityEngine;

namespace FireDrill.Platform.Mobile.Display
{
    /// <summary>Physical screen density for the lens layout (L4 5.5, mobile_lens.screen_dpi = 0). Android's
    /// DisplayMetrics.xdpi from getRealMetrics, scaled from the display mode to the pixels Unity draws. 12/08: the S26
    /// reported Screen.dpi 450 (densityDpi, a logical bucket) while xdpi was 375.8 at 1080×2340, so the lens images were
    /// drawn about 20 % too far apart. Off Android, or when xdpi is missing or implausible, Screen.dpi is used.</summary>
    public static class ScreenDensity
    {
        /// <summary>Below or above this an xdpi reading is taken as broken (some devices report 0 or 160).</summary>
        public const float MinPlausibleDpi = 200f, MaxPlausibleDpi = 900f;

        public readonly struct Reading
        {
            /// <summary>Unity's Screen.dpi.</summary>
            public readonly float UnityDpi;
            /// <summary>DisplayMetrics.xdpi (0 off Android or when it could not be read).</summary>
            public readonly float Xdpi;
            /// <summary>Long side of the display mode (getRealMetrics) and of the Unity screen, px.</summary>
            public readonly int MetricsLongPx, ScreenLongPx;
            /// <summary>Density the lens layout uses (px per inch of Unity screen pixels).</summary>
            public readonly float LensDpi;
            /// <summary>"xdpi" or "screen.dpi".</summary>
            public readonly string Source;

            public Reading(float unityDpi, float xdpi, int metricsLongPx, int screenLongPx)
            {
                UnityDpi = unityDpi;
                Xdpi = xdpi;
                MetricsLongPx = metricsLongPx;
                ScreenLongPx = screenLongPx;
                if (Plausible(xdpi))
                {
                    LensDpi = Scale(xdpi, metricsLongPx, screenLongPx);
                    Source = "xdpi";
                }
                else
                {
                    LensDpi = unityDpi;
                    Source = "screen.dpi";
                }
            }
        }

        private static Reading? _cached;

        /// <summary>Read once per app run (the display mode does not change while the app runs).</summary>
        public static Reading Current => _cached ??= Read();

        public static bool Plausible(float dpi) => dpi >= MinPlausibleDpi && dpi <= MaxPlausibleDpi;

        /// <summary>xdpi is per display-mode pixel; Unity may draw at another resolution (render scale).</summary>
        public static float Scale(float xdpi, int metricsLongPx, int screenLongPx) =>
            metricsLongPx > 0 && screenLongPx > 0 ? xdpi * screenLongPx / metricsLongPx : xdpi;

        private static Reading Read()
        {
            int screenLong = Mathf.Max(Screen.width, Screen.height);
            float xdpi = 0f;
            int metricsLong = 0;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var wm = activity.Call<AndroidJavaObject>("getWindowManager");
                using var display = wm.Call<AndroidJavaObject>("getDefaultDisplay");
                using var metrics = new AndroidJavaObject("android.util.DisplayMetrics");
                display.Call("getRealMetrics", metrics);
                xdpi = metrics.Get<float>("xdpi");
                metricsLong = Mathf.Max(metrics.Get<int>("widthPixels"), metrics.Get<int>("heightPixels"));
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[Mobile] could not read DisplayMetrics.xdpi: " + e.Message);
            }
#endif
            var r = new Reading(Screen.dpi, xdpi, metricsLong, screenLong);
            Debug.Log($"[Mobile] screen density: Screen.dpi {r.UnityDpi:0.#}, xdpi {r.Xdpi:0.##} at {r.MetricsLongPx} px, " +
                      $"Unity screen {r.ScreenLongPx} px → lens {r.LensDpi:0.##} dpi ({r.Source})");
            return r;
        }
    }
}

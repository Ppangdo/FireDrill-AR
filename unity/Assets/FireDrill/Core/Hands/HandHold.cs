using System;

namespace FireDrill.Core.Hands
{
    public sealed class HandHold
    {
        string edge;
        int generation;
        long start, last;
        bool fired;
        public float Seconds { get; private set; }
        public void Clear() { edge = null; fired = false; Seconds = 0; }

        public bool Observe(string target, int epoch, long time, long now, long maxGap,
            float distance, float palmDotHandle, float radius, float duration)
        {
            if (target == null || time <= 0 || now < time || now - time > maxGap ||
                !(distance >= 0 && distance <= radius && palmDotHandle < 0))
            { Clear(); return false; }
            if (epoch == generation && time <= last) { Clear(); return false; }
            if (target != edge || epoch != generation || time - last > maxGap)
            { Clear(); edge = target; generation = epoch; start = time; }
            last = time;
            Seconds = (time - start) / 1e9f;
            if (fired || Seconds < duration) return false;
            fired = true;
            return true;
        }

        // Normalized uncropped sensor image, top-left origin in both registered CPU images.
        public static bool Pixel(float u, float v, int width, int height, out int x, out int y)
        {
            x = y = 0;
            if (!(u >= 0 && u < 1 && v >= 0 && v < 1) || width <= 0 || height <= 0) return false;
            x = (int)(u * width); y = (int)(v * height);
            return true;
        }
    }
}

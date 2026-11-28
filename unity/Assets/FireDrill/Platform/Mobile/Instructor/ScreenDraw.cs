using UnityEngine;

namespace FireDrill.Platform.Mobile.Instructor
{
    /// <summary>IMGUI overlay of world points and segments on the live camera view. Same projection as the
    /// FloorProbe outline (camera pixels → GUI units), with each segment clipped to the view frustum first so an
    /// endpoint behind the camera cannot mirror the line.</summary>
    public static class ScreenDraw
    {
        public static void Line(Camera view, Vector3 a, Vector3 b, Color color, float scale)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!Clip(GeometryUtility.CalculateFrustumPlanes(view), ref a, ref b)) return;
            Vector2 start = ToGui(view, a, scale), end = ToGui(view, b, scale);
            var edge = end - start;
            if (edge.sqrMagnitude < 1) return;
            var normal = Vector2.Perpendicular(edge).normalized;
            var local = Matrix4x4.identity;
            local.SetColumn(0, new Vector4(edge.x, edge.y, 0, 0));
            local.SetColumn(1, new Vector4(normal.x, normal.y, 0, 0));
            local.SetColumn(3, new Vector4(start.x, start.y, 0, 1));
            var matrix = GUI.matrix;
            var old = GUI.color;
            GUI.matrix = matrix * local;
            GUI.color = Color.black;
            GUI.DrawTexture(new Rect(0, -2.5f, 1, 5), Texture2D.whiteTexture);
            GUI.color = color;
            GUI.DrawTexture(new Rect(0, -1.2f, 1, 2.4f), Texture2D.whiteTexture);
            GUI.color = old;
            GUI.matrix = matrix;
        }

        public static void Label(Camera view, Vector3 world, string text, float scale)
        {
            if (view.WorldToViewportPoint(world).z <= 0) return;
            var p = ToGui(view, world, scale);
            GUI.Box(new Rect(p.x - 11, p.y - 11, 22, 22), text);
        }

        static Vector2 ToGui(Camera view, Vector3 world, float scale)
        {
            var p = view.WorldToScreenPoint(world);
            return new Vector2(p.x, Screen.height - p.y) / scale;
        }

        static bool Clip(Plane[] planes, ref Vector3 a, ref Vector3 b)
        {
            foreach (var plane in planes)
            {
                float da = plane.GetDistanceToPoint(a), db = plane.GetDistanceToPoint(b);
                if (da < 0 && db < 0) return false;
                if ((da < 0) == (db < 0)) continue;
                var cut = Vector3.Lerp(a, b, da / (da - db));
                if (da < 0) a = cut; else b = cut;
            }
            return true;
        }
    }
}

using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace SmokeLab
{
    /// <summary>The window: runs the smoke at real speed, draws the building, buttons for doors and fire.</summary>
    public sealed class LabApp : MonoBehaviour
    {
        public const float Dt = 0.05f;
        public SimShaders shaders;
        public TextAsset fireData, map, editorMap;
        public Material wall, floor, door, fire, smoke;
        public RoomSmokeSim Sim { get; private set; }
        public int speed = 1;
        public bool paused;

        ZoneSmoke _zones;
        public bool bigFire = true; // start with the chair already burning (second 120 of the test)
        GameObject _building, _fire;
        GameObject[] _leaves;
        public bool useMap = true;
        string _fireZone = "z_storage_303"; // origin_zone of the team's scenario.json
        float _debt, _nextRead;
        bool _reading;
        Vector2 _orbit = new Vector2(-90f, 74f);
        float _distance = 27f;
        Font _font;
        Vector3 Size => new Vector3(Sim.Layout.Nx, Sim.Layout.Ny, Sim.Layout.Nz) * Sim.Layout.Cell;

        void Start()
        {
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 1;
            Camera.main.depthTextureMode = DepthTextureMode.Depth;
            _font = Font.CreateDynamicFontFromOSFont("Malgun Gothic", 18);
            Restart();
        }

        public void Restart()
        {
            Sim?.Dispose();
            var layout = useMap ? FloorMap.Load(map.text, 0.1f, _fireZone) : new RoomLayout(2); // 0.1 m cells
            Sim = new RoomSmokeSim(shaders, layout) { Fire = new FireCurve(fireData.text) { Skip = bigFire ? 120 : 0 } };
            _zones = new ZoneSmoke(layout);
            _debt = 0;
            if (_building != null) Destroy(_building);
            _building = new GameObject("building");
            if (useMap) BuildMap(layout); else BuildRooms();
            _fire = Box("fire", (Vector3)layout.FireLo * layout.Cell, (Vector3)(layout.FireHi + Vector3Int.one) * layout.Cell, fire);
            var volume = Box("smoke", Vector3.zero, Size, smoke);
            volume.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            _leaves = System.Array.ConvertAll(layout.Doors, d => Box("door " + d.Id, Vector3.zero, Vector3.one, door));
            var open = System.Array.ConvertAll(layout.Doors, d => d.StartsOpen || d.Zone == _fireZone);
            SetDoors(open);
        }

        public void ShowMap(bool on)
        {
            useMap = on; speed = 1; _orbit = on ? new Vector2(-90f, 74f) : new Vector2(0f, 52f); _distance = on ? 27f : 14f;
            Restart();
        }

        public void SetDoors(params bool[] open)
        {
            Sim.SetDoors(open);
            for (int k = 0; k < _leaves.Length; k++) Leaf(_leaves[k], Sim.Layout.Doors[k], open[k]);
        }

        void Update()
        {
            if (!paused)
            {
                _debt = Mathf.Min(_debt + Time.deltaTime * speed, 8 * Dt);
                for (; _debt >= Dt; _debt -= Dt) Sim.Step(Dt);
            }
            smoke.SetBuffer("_Density", Sim.Smoke);
            smoke.SetVector("_Size", new Vector4(Sim.Layout.Nx, Sim.Layout.Ny, Sim.Layout.Nz));
            smoke.SetVector("_BoxMin", Vector3.zero);
            smoke.SetVector("_BoxMax", Size);
            smoke.SetFloat("_Extinction", RoomSmokeSim.ExtinctionPerMg);
            _fire.SetActive(Sim.SourceOn);

            var target = new Vector3(Size.x / 2, 0.8f, Size.z / 2);
            var rot = Quaternion.Euler(_orbit.y, _orbit.x, 0);
            Camera.main.transform.SetPositionAndRotation(target - rot * new Vector3(_distance * 0.13f, 0, _distance), rot);

            if (!_reading && Time.unscaledTime > _nextRead)
            {
                _reading = true; _nextRead = Time.unscaledTime + 0.25f;
                var asked = _zones; float ambient = Sim.AmbientK;
                AsyncGPUReadback.Request(Sim.Heat, r => { if (!r.hasError && this != null && asked == _zones) asked.ComputeHeat(r.GetData<float>().ToArray(), ambient); });
                AsyncGPUReadback.Request(Sim.Smoke, r =>
                {
                    _reading = false;
                    if (r.hasError || this == null || asked != _zones) return;
                    asked.Compute(r.GetData<float>().ToArray());
                });
            }
        }

        void BuildRooms()
        {
            float c = RoomLayout.PlanCell, w = Size.x, h = Size.y, d = Size.z;
            Box("floor", new Vector3(0, 0, 0), new Vector3(w, c, d), floor);
            // The near corridor wall and the ceiling are left out of the picture only; the smoke still feels them.
            Box("wall left", new Vector3(0, c, 0), new Vector3(c, h, d), wall);
            Box("wall right", new Vector3(w - c, c, 0), new Vector3(w, h, d), wall);
            Box("wall back", new Vector3(0, c, d - c), new Vector3(w, h, d), wall);
            float z0 = RoomLayout.DoorWallZ * c, z1 = z0 + c, top = (RoomLayout.DoorTop + 1) * c;
            Box("wall rooms", new Vector3(RoomLayout.RoomWallX * c, c, z1), new Vector3((RoomLayout.RoomWallX + 1) * c, h, d), wall);
            float a0 = RoomLayout.DoorAX0 * c, a1 = a0 + RoomLayout.DoorW * c, b0 = RoomLayout.DoorBX0 * c, b1 = b0 + RoomLayout.DoorW * c;
            Box("wall front 1", new Vector3(0, c, z0), new Vector3(a0, h, z1), wall);
            Box("wall front 2", new Vector3(a1, c, z0), new Vector3(b0, h, z1), wall);
            Box("wall front 3", new Vector3(b1, c, z0), new Vector3(w, h, z1), wall);
            Box("lintel A", new Vector3(a0, top, z0), new Vector3(a1, h, z1), wall);
            Box("lintel B", new Vector3(b0, top, z0), new Vector3(b1, h, z1), wall);
        }

        /// <summary>Walls and floors drawn from the same cells the smoke feels. The ceiling is left out of the picture.</summary>
        void BuildMap(RoomLayout l)
        {
            float c = l.Cell, top = l.Zones.Max(z => z.Height) + c;
            Strips(l, i => l.WallPlan[i] || Column(l, i) != RoomLayout.Wall, 0, c, floor);
            Strips(l, i => l.WallPlan[i] && Column(l, i) == RoomLayout.Wall, c, top, wall);
            Strips(l, i => l.WallPlan[i] && IsDoor(l, Column(l, i)), 2.1f + c, top, wall);
        }

        static int Column(RoomLayout l, int plan) => l.Region[plan % l.Nx + l.Nx + plan / l.Nx * l.Nx * l.Ny]; // just above the floor
        static bool IsDoor(RoomLayout l, int region) => l.Doors.Any(d => d.Region == region);

        /// <summary>One box per rectangle of plan cells that pass the test.</summary>
        void Strips(RoomLayout l, System.Func<int, bool> test, float y0, float y1, Material m)
        {
            var left = new bool[l.Nx * l.Nz];
            for (int i = 0; i < left.Length; i++) left[i] = test(i);
            for (int z = 0; z < l.Nz; z++) for (int x = 0; x < l.Nx; x++)
            {
                if (!left[x + z * l.Nx]) continue;
                int w = 1, d = 1;
                while (x + w < l.Nx && left[x + w + z * l.Nx]) w++;
                bool Row(int zz) { for (int k = 0; k < w; k++) if (!left[x + k + zz * l.Nx]) return false; return true; }
                while (z + d < l.Nz && Row(z + d)) d++;
                for (int a = 0; a < d; a++) for (int k = 0; k < w; k++) left[x + k + (z + a) * l.Nx] = false;
                Box("part", new Vector3(x * l.Cell, y0, z * l.Cell), new Vector3((x + w) * l.Cell, y1, (z + d) * l.Cell), m);
            }
        }

        GameObject Box(string name, Vector3 min, Vector3 max, Material m)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(g.GetComponent<Collider>());
            g.name = name; g.transform.SetParent(_building.transform, false); g.transform.position = (min + max) / 2; g.transform.localScale = max - min;
            g.GetComponent<Renderer>().sharedMaterial = m;
            return g;
        }

        void Leaf(GameObject g, RoomLayout.Door door, bool open)
        {
            var l = Sim.Layout; int region = door.Region; Vector3 lo = Vector3.one * 1e9f, hi = Vector3.zero;
            for (int z = 0, i = 0; z < l.Nz; z++) for (int y = 0; y < l.Ny; y++) for (int x = 0; x < l.Nx; x++, i++)
                if (l.Region[i] == region) { var p = new Vector3(x, y, z); lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p + Vector3.one); }
            lo *= l.Cell; hi *= l.Cell;
            Vector3 mid = (lo + hi) / 2, size = hi - lo;
            if (door.Width > 0)
            {
                Vector3 dir = new Vector3(door.Along.x, 0, door.Along.y), side = new Vector3(-dir.z, 0, dir.x), at = new Vector3(door.Middle.x, mid.y, door.Middle.y) + new Vector3(l.Cell, 0, l.Cell) / 2;
                g.transform.localScale = new Vector3(door.Width, size.y, 0.05f);
                g.transform.SetPositionAndRotation(open ? at + (side - dir) * door.Width / 2 : at, Quaternion.LookRotation(open ? dir : side));
                return;
            }
            bool alongX = size.x > size.z; float w = Mathf.Max(size.x, size.z);
            // an open leaf stands square to the wall, hinged at one side
            if (open) mid = alongX ? new Vector3(lo.x, mid.y, mid.z + w / 2) : new Vector3(mid.x + w / 2, mid.y, lo.z);
            g.transform.localScale = alongX != open ? new Vector3(w, size.y, 0.05f) : new Vector3(0.05f, size.y, w);
            g.transform.position = mid;
        }

        void OnGUI()
        {
            GUI.skin.font = _font;
            var e = Event.current;
            if (e.type == EventType.ScrollWheel) _distance = Mathf.Clamp(_distance + e.delta.y * 0.5f, 4f, 30f);
            GUILayout.BeginArea(new Rect(12, 12, 300, Screen.height - 24), GUI.skin.box);
            GUILayout.Label($"연기 시험   {Sim.Time:0}초   불 {(Sim.SourceOn ? Sim.HeatNowKW : 0):0} kW" + (speed > 1 ? $"  ({speed}배속)" : ""));
            var l = Sim.Layout;
            for (int k = 0; k < l.Doors.Length; k++)
                if (GUILayout.Button($"{l.Doors[k].Name} 문 {(Sim.DoorOpen[k] ? "닫기" : "열기")}", GUILayout.Height(30)))
                { var open = (bool[])Sim.DoorOpen.Clone(); open[k] = !open[k]; SetDoors(open); }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Sim.SourceOn ? "불 끄기" : "불 켜기", GUILayout.Height(30))) Sim.SourceOn = !Sim.SourceOn;
            if (GUILayout.Button(speed == 1 ? "4배속" : "보통 속도", GUILayout.Height(30))) speed = speed == 1 ? 4 : 1;
            GUILayout.EndHorizontal(); GUILayout.BeginHorizontal();
            if (GUILayout.Button(paused ? "계속" : "잠깐 멈춤", GUILayout.Height(30))) paused = !paused;
            if (GUILayout.Button("처음부터", GUILayout.Height(30))) Restart();
            GUILayout.EndHorizontal();
            if (GUILayout.Button(bigFire ? "불: 이미 활활 타는 의자" : "불: 천천히 커지는 의자", GUILayout.Height(30))) { bigFire = !bigFire; Restart(); }
            if (GUILayout.Button(useMap ? "방 두 개로 바꾸기" : "3층 지도로 바꾸기", GUILayout.Height(30))) ShowMap(!useMap);
            GUILayout.Label("방마다: 짙기(0~1), 연기층, 온도\n" + string.Join("\n", Sim.Layout.Zones.Select((z, k) => Row(z.Name, k))));
            GUILayout.Label("화면 드래그: 돌려 보기\n휠: 가까이/멀리");
            GUILayout.EndArea();
            var tag = new GUIStyle(GUI.skin.box) { fontSize = 13, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(), clipping = TextClipping.Overflow, wordWrap = false };
            tag.normal.textColor = Color.white;
            foreach (var z in Sim.Layout.Zones)
            {
                var p = Camera.main.WorldToScreenPoint(new Vector3(z.Middle.x, 2.6f, z.Middle.y));
                if (p.z > 0) GUI.Box(new Rect(p.x - 50, Screen.height - p.y - 11, 100, 22), z.Name, tag);
            }
            if (e.type == EventType.MouseDrag)
            {
                _orbit.x += e.delta.x * 0.3f;
                _orbit.y = Mathf.Clamp(_orbit.y + e.delta.y * 0.3f, 5f, 89f);
            }
        }

        string Row(string name, int k)
        {
            float y = _zones.LayerY[k];
            return $"{name}: {_zones.Density[k]:0.00}, " + (y >= Sim.Layout.Zones[k].Height - 0.05f && _zones.Density[k] < ZoneSmoke.DensityThere ? "층 없음" : $"{y:0.0}m") + $", {_zones.TempC[k]:0}도" + (y < 1.65f ? "  숙이기" : "");
        }

        void OnDestroy() => Sim?.Dispose();
    }
}

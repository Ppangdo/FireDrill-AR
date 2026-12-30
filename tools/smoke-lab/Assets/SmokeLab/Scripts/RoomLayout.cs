using UnityEngine;

namespace SmokeLab
{
    /// <summary>Test building: two rooms and a corridor, drawn on a 0.2 m plan of 64 x 16 x 32 cells
    /// (12.8 x 3.2 x 6.4 m). Scale 2 gives the same building with 0.1 m cells.</summary>
    public sealed class RoomLayout
    {
        public const int W = 64, H = 16, D = 32;
        public const float PlanCell = 0.2f;
        public const int Wall = 0, RoomA = 1, RoomB = 2, Corridor = 3, DoorA = 4, DoorB = 5;
        public const int DoorWallZ = 10, RoomWallX = 31, DoorAX0 = 13, DoorBX0 = 45, DoorW = 5, DoorTop = 10;
        // the burning object, on the floor of room A (0.6 x 0.4 x 0.6 m)
        public static readonly Vector3Int FireMin = new Vector3Int(6, 1, 22), FireMax = new Vector3Int(8, 2, 24);

        public readonly int Scale, Nx, Ny, Nz;
        public readonly float Cell;
        public readonly int[] Region;
        public Vector3Int FireLo, FireHi; // burning object in cells, inclusive
        public sealed class Door { public string Id, Name, Zone; public int Region; public bool StartsOpen; public Vector2 Middle, Along; public float Width; }
        public sealed class Zone { public string Id, Name; public int Region; public float Area, Height; public Vector2 Middle; }
        public Door[] Doors =
        {
            new Door { Id = "A", Name = "왼쪽 방", Region = DoorA, StartsOpen = true },
            new Door { Id = "B", Name = "오른쪽 방", Region = DoorB, StartsOpen = true },
        };
        public Zone[] Zones =
        {
            new Zone { Id = "A", Name = "왼쪽 방", Region = RoomA, Height = 2.8f, Middle = new Vector2(3f, 4.2f) },
            new Zone { Id = "corridor", Name = "복도", Region = Corridor, Height = 2.8f, Middle = new Vector2(6.4f, 1.1f) },
            new Zone { Id = "B", Name = "오른쪽 방", Region = RoomB, Height = 2.8f, Middle = new Vector2(9.4f, 4.2f) },
        };
        public float FloorTop = PlanCell; // height of the floor surface above cell 0
        public float Turned;              // degrees the map was turned to stand straight on the grid
        public bool[] WallPlan;           // columns with a wall to draw (maps only)
        public int Count => Region.Length;

        public RoomLayout(int scale)
        {
            Scale = scale; Nx = W * scale; Ny = H * scale; Nz = D * scale; Cell = PlanCell / scale;
            Region = new int[Nx * Ny * Nz];
            for (int z = 0, i = 0; z < Nz; z++) for (int y = 0; y < Ny; y++) for (int x = 0; x < Nx; x++, i++)
                Region[i] = PlanRegion(x / scale, y / scale, z / scale);
            FireLo = FireMin * scale; FireHi = (FireMax + Vector3Int.one) * scale - Vector3Int.one;
        }

        /// <summary>Any other building; sizes must divide by 8.</summary>
        public RoomLayout(int nx, int ny, int nz, float cell, System.Func<int, int, int, int> region)
        {
            Scale = 1; Nx = nx; Ny = ny; Nz = nz; Cell = cell;
            Region = new int[nx * ny * nz];
            for (int z = 0, i = 0; z < nz; z++) for (int y = 0; y < ny; y++) for (int x = 0; x < nx; x++, i++) Region[i] = region(x, y, z);
        }

        static int PlanRegion(int x, int y, int z)
        {
            if (x == 0 || y == 0 || z == 0 || x == W - 1 || y == H - 1 || z == D - 1) return Wall;
            if (z < DoorWallZ) return Corridor;
            if (z == DoorWallZ)
            {
                if (y > DoorTop) return Wall;
                if (x >= DoorAX0 && x < DoorAX0 + DoorW) return DoorA;
                if (x >= DoorBX0 && x < DoorBX0 + DoorW) return DoorB;
                return Wall;
            }
            return x == RoomWallX ? Wall : x < RoomWallX ? RoomA : RoomB;
        }

        /// <summary>The 0.6 x 0.4 x 0.6 m chair on the floor of a zone, as near to a point as the walls allow.</summary>
        public void PlaceFire(Zone zone, Vector2 at)
        {
            int w = Mathf.RoundToInt(0.6f / Cell), h = Mathf.RoundToInt(0.4f / Cell);
            var want = new Vector2(at.x / Cell - w / 2f, at.y / Cell - w / 2f);
            int x0 = Mathf.RoundToInt(want.x), z0 = Mathf.RoundToInt(want.y), bx = -1, bz = -1; float best = float.MaxValue;
            bool Fits(int x, int z)
            {
                if (x < 0 || z < 0 || x + w > Nx || z + w > Nz) return false;
                for (int k = 0; k < w; k++) for (int i = 0; i < w; i++) if (Region[x + i + Nx + (z + k) * Nx * Ny] != zone.Region) return false;
                return true;
            }
            if (Fits(x0, z0)) { bx = x0; bz = z0; }
            else for (int z = 0; z < Nz; z++) for (int x = 0; x < Nx; x++)
            {
                float d = (new Vector2(x, z) - want).sqrMagnitude;
                if (d < best && Fits(x, z)) { best = d; bx = x; bz = z; }
            }
            if (bx < 0) throw new System.InvalidOperationException("no room for the fire in " + zone.Id);
            FireLo = new Vector3Int(bx, 1, bz);
            FireHi = FireLo + new Vector3Int(w - 1, h - 1, w - 1);
        }

        public float[] Obstacles(bool[] open)
        {
            var shut = new bool[256]; shut[Wall] = true;
            for (int k = 0; k < Doors.Length; k++) if (!open[k]) shut[Doors[k].Region] = true;
            var o = new float[Count];
            for (int i = 0; i < o.Length; i++)
                o[i] = shut[Region[i]] ? 1f : 0f;
            return o;
        }
    }
}

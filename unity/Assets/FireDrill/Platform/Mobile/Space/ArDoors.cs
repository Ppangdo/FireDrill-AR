using System.Collections.Generic;
using FireDrill.Core;
using FireDrill.Runtime;
using UnityEngine;

namespace FireDrill.Platform.Mobile
{
    /// <summary>Door leaves in AR (INTERFACES v1.3, D3): the real doors stand open, so the phone draws the closed ones.
    /// A trainee who comes up to the leaf sees it pushed open to the other side and walks with a clear view. That is
    /// only the picture: the engine opens the door (DOOR_OPEN) when the trainee has walked through.</summary>
    public sealed class ArDoors
    {
        private readonly BuildingView _building;
        private readonly IFloorMapSource _map;
        private readonly MobileRuntimeConfig.ArDoorSettings _cfg;
        private readonly HashSet<DoorView> _sized = new HashSet<DoorView>();

        public ArDoors(BuildingView building, IFloorMapSource map, MobileRuntimeConfig.ArDoorSettings cfg)
        {
            _building = building;
            _map = map;
            _cfg = cfg;
        }

        /// <param name="shown">False while the instructor compares the outlines with the real door frames.</param>
        /// <param name="head">Head in building coordinates; null = unknown, doors keep what they do.</param>
        public void Update(bool shown, Vec3? head)
        {
            foreach (var edge in _map.Graph.Edges)
            {
                if (edge.Type != EdgeType.Door || !_building.Doors.TryGetValue(edge.Id, out var door)) continue;
                if (_sized.Add(door) && _map.TryGetDoorFrame(edge.Id, out _, out _, out float top)) door.FitTop(top);
                door.Visible = shown;
                if (!head.HasValue) continue;
                bool wallAlongX = edge.WallAxis == WallAxis.X;
                float along = wallAlongX ? head.Value.X - edge.Center.X : head.Value.Z - edge.Center.Z;
                float across = Mathf.Abs(wallAlongX ? head.Value.Z - edge.Center.Z : head.Value.X - edge.Center.X);
                bool inWidth = Mathf.Abs(along) <= edge.Width / 2f + _cfg.WidthMarginM;
                bool pushed = shown && inWidth && across <= (door.Pushed ? _cfg.CloseBeyondM : _cfg.OpenNearM);
                door.Push(pushed, head.Value);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using FireDrill.Core;
using UnityEngine;

namespace FireDrill.Runtime
{
    /// <summary>Interactables for objects (명세서 14.4, 16.7, 16.10): pick up / drop, alarm call point, faucet,
    /// towel, elevator button and extinguisher. Owns the Inventory and the objects' visible state.</summary>
    public sealed class ItemInteractions
    {
        public const string FireTarget = "fire";

        private readonly BuildingView _view;
        private readonly ZoneGraph _graph;
        private readonly Scenario _scenario;
        private readonly FireConfig _fireCfg;
        private readonly RuntimeConfig _rt;
        private readonly FireDirector _fire;
        private readonly IRunRecorder _recorder;
        private readonly IPlayerRig _rig;
        private readonly GameFlow _flow;
        private readonly Dictionary<string, BuildingObject> _objects = new Dictionary<string, BuildingObject>();
        private readonly Dictionary<string, string> _kinds = new Dictionary<string, string>();
        private float _busyUntil; // scaled game time
        private float _sprayed;      // seconds sprayed within range while the fire was initial (FireEngine.Extinguish)
        private float _extinguisherUsed;
        private float _burstDuration;
        private FirePhase _burstPhase;
        public bool IsSpraying { get; private set; }
        public bool SprayHitsFire { get; private set; }
        public float ExtinguishProgress => Mathf.Clamp01(_sprayed / _fireCfg.ExtinguishNeededS);

        public Inventory Inventory { get; }
        public string LastRefusal { get; private set; }
        /// <summary>Other item actions wait during pickup_s.</summary>
        public bool Busy => Time.time < _busyUntil;
        public float ExtinguisherLeftS => Mathf.Max(0, _rt.Items.ExtinguisherCapacityS - _extinguisherUsed);

        public event Action AlarmPressed;
        public event Action TowelWetted;
        public event Action<bool> Sprayed; // success
        public event Action ElevatorCalled;

        public ItemInteractions(BuildingView view, ZoneGraph graph, Scenario scenario, FireConfig fireCfg, RuntimeConfig rt,
                                FireDirector fire, IRunRecorder recorder, IPlayerRig rig, GameFlow flow, IInteractionSource input)
        {
            _view = view;
            _graph = graph;
            _scenario = scenario;
            _fireCfg = fireCfg;
            _rt = rt;
            _fire = fire;
            _recorder = recorder;
            _rig = rig;
            _flow = flow;
            foreach (var z in graph.Zones)
                foreach (var o in z.Objects ?? new List<BuildingObject>())
                {
                    _objects[o.Id] = o;
                    _kinds[o.Id] = Snake(o.Kind);
                }
            Inventory = new Inventory(rt.Items.BagSlots, id => _kinds.TryGetValue(id, out var k) ? k : null);
            input.IntentRaised += Handle;
            flow.RunStarted += _ => ResetItems();
            flow.RunFinishing += () => FinishBurst(false);
            flow.StateChanged += (from, to) =>
            {
                // Retry-style start (명세서 16.12): the errand document is already in hand.
                if (to == FlowState.PreFire && from != FlowState.Tutorial) GiveErrandObject();
            };
        }

        public string KindOf(string objectId) => objectId != null && _kinds.TryGetValue(objectId, out var k) ? k : null;

        public bool IsPickable(string objectId) =>
            _kinds.TryGetValue(objectId, out var k) && _rt.Scene.Objects.TryGetValue(k, out var s) && s.Pickable;

        private void ResetItems()
        {
            Inventory.Reset();
            _sprayed = _extinguisherUsed = _burstDuration = 0;
            IsSpraying = SprayHitsFire = false;
            foreach (var o in _objects.Values)
            {
                if (!_view.Objects.TryGetValue(o.Id, out var v)) continue;
                v.Go.transform.position = _view.transform.TransformPoint(SceneBuilder.ToWorld(o.Pos));
                v.Go.SetActive(true);
            }
        }

        private void GiveErrandObject()
        {
            var id = _scenario.Tutorial?.ErrandObject;
            if (id == null || !_objects.ContainsKey(id) || Inventory.Has(id)) return;
            Inventory.Pickup(id);
            SetVisible(id, false);
        }

        private void Handle(Intent intent)
        {
            if (Busy) { LastRefusal = "busy picking up"; return; }
            switch (intent.Kind)
            {
                case IntentKind.Grab: Grab(intent.TargetId); break;
                case IntentKind.Use: Use(intent); break;
                case IntentKind.Drop: Drop(); break;
                case IntentKind.SwapBag1: Inventory.SwapWithBag(0); break;
                case IntentKind.SwapBag2: Inventory.SwapWithBag(1); break;
                case IntentKind.TowelToggle: ToggleTowel(); break;
            }
        }

        private void Grab(string id)
        {
            if (id == null || !IsPickable(id)) { LastRefusal = "not pickable: " + id; return; }
            if (Inventory.Has(id) || !_view.Objects[id].Go.activeSelf) { LastRefusal = "already taken: " + id; return; }
            if (!InRange(id, _rt.Pc.InteractRangeM)) return;
            var dropped = Inventory.Pickup(id);
            SetVisible(id, false);
            if (dropped != null) PlaceAtFeet(dropped);
            _busyUntil = Time.time + _rt.Pc.PickupS;
            var kind = _kinds[id];
            _recorder.Record(EventTypes.Pickup, new { item = kind, @object = id, essential = _rt.Scene.Objects[kind].Essential });
        }

        private void Use(Intent intent)
        {
            if (intent.TargetId == FireTarget) { Spray(intent.HoldSeconds ?? 0f); return; }
            var id = intent.TargetId;
            if (id == null || !_kinds.TryGetValue(id, out var kind)) { LastRefusal = "nothing to use: " + id; return; }
            if (!InRange(id, _rt.Pc.InteractRangeM)) return;
            switch (kind)
            {
                case "alarm":
                    _recorder.Record(EventTypes.AlarmPressed, new { @object = id });
                    _fire.AlarmPressed();
                    AlarmPressed?.Invoke();
                    break;
                case "faucet":
                    if (!Inventory.HasTowel) { LastRefusal = "no towel to wet"; break; }
                    if (intent.HoldSeconds is float held && held + 1e-4f < _rt.Pc.FaucetHoldS) { LastRefusal = "faucet hold too short"; break; } // null (staff) = met
                    Inventory.WetTowel();
                    _recorder.Record(EventTypes.TowelWet);
                    TowelWetted?.Invoke();
                    break;
                case "elevator_button":
                    _recorder.Record(EventTypes.ElevatorCall);
                    ElevatorCalled?.Invoke();
                    break;
                default:
                    if (IsPickable(id)) Grab(id);
                    else LastRefusal = "cannot use " + kind;
                    break;
            }
        }

        private void Drop()
        {
            bool towelWasOn = Inventory.TowelEquipped && Inventory.HandKind == "towel";
            var id = Inventory.Drop();
            if (id == null) { LastRefusal = "nothing in hand"; return; }
            PlaceAtFeet(id);
            if (towelWasOn) _recorder.Record(EventTypes.TowelEquip, new { on = false });
        }

        private void ToggleTowel()
        {
            var on = Inventory.ToggleTowel();
            if (on == null) { LastRefusal = "no towel"; return; }
            _recorder.Record(EventTypes.TowelEquip, new { on = on.Value });
        }

        public void UpdateSpray(bool held, bool aimedAtFire, float dt)
        {
            IsSpraying = held && _flow.RunActive && !_flow.Paused && !Busy &&
                Inventory.HandKind == "extinguisher" && ExtinguisherLeftS > 0f && dt > 0f;
            var engine = _fire.Engine;
            var phase = engine.Phase;
            float distance = HorizontalDistance(FireCenter());
            SprayHitsFire = IsSpraying && aimedAtFire && distance <= _fireCfg.ExtinguishRangeM;
            if (!IsSpraying)
            {
                FinishBurst(false);
                return;
            }

            if (_burstDuration > 0f && _burstPhase != phase) FinishBurst(false);
            float duration = Mathf.Min(dt, ExtinguisherLeftS);
            _extinguisherUsed += duration;
            _burstPhase = phase;
            _burstDuration += duration;
            if (SprayHitsFire && phase == FirePhase.Initial)
            {
                _sprayed += duration;
                if (engine.Extinguish(_flow.T, _sprayed, distance) == ExtinguishResult.Extinguished)
                    FinishBurst(true);
            }
            if (ExtinguisherLeftS <= 0f) FinishBurst(false);
        }

        private void FinishBurst(bool success)
        {
            if (_burstDuration <= 0f) return;
            if (_burstPhase != FirePhase.None && _burstPhase != FirePhase.Extinguished)
                _recorder.Record(EventTypes.Extinguish,
                    new { phase = _burstPhase.ToString().ToLowerInvariant(), duration = (float)Math.Round(_burstDuration, 2), success });
            _burstDuration = 0f;
            if (success) Sprayed?.Invoke(true);
        }

        /// <summary>Extinguisher in hand, aimed at the fire for <paramref name="seconds"/> (mouse button held).</summary>
        private void Spray(float seconds)
        {
            if (Inventory.HandKind != "extinguisher") { LastRefusal = "no extinguisher in hand"; return; }
            float duration = Mathf.Min(seconds, ExtinguisherLeftS);
            if (duration <= 0) { LastRefusal = "extinguisher empty"; return; }
            _extinguisherUsed += duration;
            var engine = _fire.Engine;
            var phase = engine.Phase;
            float distance = HorizontalDistance(FireCenter());
            if (phase == FirePhase.Initial && distance <= _fireCfg.ExtinguishRangeM) _sprayed += duration;
            var result = engine.Extinguish(_flow.T, _sprayed, distance);
            bool success = result == ExtinguishResult.Extinguished && phase != FirePhase.Extinguished;
            if (phase != FirePhase.None && phase != FirePhase.Extinguished)
                _recorder.Record(EventTypes.Extinguish, new { phase = phase.ToString().ToLowerInvariant(), duration = (float)Math.Round(duration, 2), success });
            Sprayed?.Invoke(success);
        }

        public Vector3 FireCenter()
        {
            var z = _graph.Zone(_scenario.Fire.OriginZone);
            return new Vector3(z.Polygon.Average(p => p.X), 0, z.Polygon.Average(p => p.Z));
        }

        private void SetVisible(string id, bool visible)
        {
            if (_view.Objects.TryGetValue(id, out var v)) v.Go.SetActive(visible);
        }

        private void PlaceAtFeet(string id)
        {
            if (!_view.Objects.TryGetValue(id, out var v)) return;
            var h = _rig.Head;
            var f = _rig.Forward;
            var flat = new Vector3(f.X, 0, f.Z);
            flat = flat.sqrMagnitude > 1e-4f ? flat.normalized : Vector3.forward;
            var size = _rt.Scene.Objects[_kinds[id]].SizeM;
            var halfSize = new Vector3(size[0], size[1], size[2]) / 2f;
            var floorCenter = new Vector3(h.X, halfSize.y, h.Z);
            float clearance = _rt.Pc.BodyRadiusM + Mathf.Max(halfSize.x, halfSize.z);
            // Sweep the item's footprint so it stays on this side of walls and furniture. Building coordinates → world.
            var root = _view.transform;
            float padding = _rt.Scene.WallThicknessM / 2f;
            var sweepCenter = floorCenter + Vector3.up * padding;
            if (Physics.BoxCast(root.TransformPoint(sweepCenter), halfSize, root.TransformDirection(flat), out var obstacle, root.rotation,
                clearance + padding, ~0, QueryTriggerInteraction.Ignore))
                clearance = Mathf.Max(0f, obstacle.distance - padding);
            v.Go.transform.position = root.TransformPoint(floorCenter + flat * clearance);
            v.Go.SetActive(true);
            Physics.SyncTransforms();
        }

        private bool InRange(string id, float range)
        {
            var pos = _view.Objects.TryGetValue(id, out var v) ? _view.transform.InverseTransformPoint(v.Go.transform.position) : SceneBuilder.ToWorld(_objects[id].Pos);
            if (v != null && v.Go.TryGetComponent<Collider>(out var collider))
            {
                var head = _rig.Head;
                var probe = _view.transform.TransformPoint(new Vector3(head.X, pos.y, head.Z));
                pos = _view.transform.InverseTransformPoint(collider.ClosestPoint(probe));
            }
            float d = HorizontalDistance(pos);
            if (d <= range) return true;
            LastRefusal = $"{id} too far ({d:0.00} m > {range} m)";
            Debug.Log("[FireDrill] " + LastRefusal);
            return false;
        }

        private float HorizontalDistance(Vector3 p)
        {
            var h = _rig.Head;
            return Vector2.Distance(new Vector2(h.X, h.Z), new Vector2(p.x, p.z));
        }

        private static string Snake(ObjectKind k) =>
            string.Concat(k.ToString().Select((ch, i) => i > 0 && char.IsUpper(ch) ? "_" + char.ToLowerInvariant(ch) : char.ToLowerInvariant(ch).ToString()));
    }
}

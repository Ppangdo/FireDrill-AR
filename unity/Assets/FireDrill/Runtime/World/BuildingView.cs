using System.Collections.Generic;
using FireDrill.Core;
using UnityEngine;

namespace FireDrill.Runtime
{
    /// <summary>What SceneBuilder made, by id. Presentation only: state lives in GameFlow / Interactables.</summary>
    public sealed class BuildingView : MonoBehaviour, ISpaceProvider
    {
        public bool Ready => true;
        public Matrix4x4 BuildingToWorld => transform.localToWorldMatrix;

        // Sampling the tracked camera in the current map frame leaves the camera outside the map hierarchy.
        public Pose ToBuildingPose(Pose worldPose)
        {
            return new Pose(transform.InverseTransformPoint(worldPose.position),
                Quaternion.Inverse(transform.rotation) * worldPose.rotation);
        }

        /// <summary>How the structure was drawn (PC visible / phone depth occluder).</summary>
        public ScenePresentation Presentation { get; internal set; }

        public readonly Dictionary<string, ZoneView> Zones = new Dictionary<string, ZoneView>();
        public readonly Dictionary<string, DoorView> Doors = new Dictionary<string, DoorView>();
        public readonly Dictionary<string, ObjectView> Objects = new Dictionary<string, ObjectView>();
        public readonly List<GameObject> Walls = new List<GameObject>();
        public readonly List<GameObject> ExitSigns = new List<GameObject>();
        /// <summary>Direct children made by SceneBuilder: a map change replaces only these and keeps this root, so the
        /// alignment of the building on the real floor stays.</summary>
        internal readonly List<GameObject> Built = new List<GameObject>();
    }

    public sealed class ZoneView
    {
        public readonly string Id;
        public readonly GameObject Floor, Ceiling;
        public readonly Light Light;
        public ZoneView(string id, GameObject floor, GameObject ceiling, Light light)
        {
            Id = id; Floor = floor; Ceiling = ceiling; Light = light;
        }
    }

    public sealed class ObjectView
    {
        public readonly string Id;
        public readonly ObjectKind Kind;
        public readonly GameObject Go;
        public ObjectView(string id, ObjectKind kind, GameObject go) { Id = id; Kind = kind; Go = go; }
    }

    /// <summary>Marks a collider as an interaction target (object o_, door e_, NPC npc_) for raycasts.</summary>
    public sealed class InteractTarget : MonoBehaviour
    {
        public string TargetId;
    }

    /// <summary>A door leaf on a hinge: swings 90° into its "from" zone in door_swing_s. Blocks only when closed.
    /// On the phone the leaf can also be pushed open in the picture only (<see cref="Push"/>).</summary>
    public sealed class DoorView : MonoBehaviour
    {
        private Quaternion _closed, _open;
        private Vector3 _normal;        // building coordinates, into the "from" zone
        private bool _away;             // swinging out of the "from" zone
        private Renderer[] _renderers;
        private float _swingS;
        private Collider _collider;
        private float _progress; // 0 closed .. 1 open

        public string EdgeId { get; private set; }
        public bool IsOpen { get; private set; }
        /// <summary>Drawn as open because the trainee stands right at the leaf; <see cref="IsOpen"/> does not change.</summary>
        public bool Pushed { get; private set; }
        public bool Moving => IsOpen || Pushed ? _progress < 1f : _progress > 0f;

        /// <summary>Leaf and handle are drawn. Off on the phone until ArDoors turns it on.</summary>
        public bool Visible
        {
            get => _renderers[0].enabled;
            set { foreach (var r in _renderers) r.enabled = value; }
        }

        public void Init(string edgeId, Quaternion closed, Quaternion open, Vector3 normal, float swingS, Collider collider, params Renderer[] renderers)
        {
            _normal = normal;
            _renderers = renderers;
            EdgeId = edgeId;
            _closed = closed;
            _open = open;
            _swingS = swingS;
            _collider = collider;
        }

        public void SetOpen(bool open, bool instant = false)
        {
            IsOpen = open;
            if (_collider != null) _collider.enabled = !open;
            if (instant) Pushed = false;
            if (instant || _swingS <= 0) Apply(open ? 1f : 0f);
        }

        /// <summary>The trainee at <paramref name="head"/> (building coordinates) pushes the leaf away from them.</summary>
        public void Push(bool pushed, Vec3 head)
        {
            if (pushed && !Pushed && _progress <= 0f)
            {
                var hinge = transform.localPosition;
                _away = Vector3.Dot(new Vector3(head.X - hinge.x, 0f, head.Z - hinge.z), _normal) > 0f;
            }
            Pushed = pushed;
        }

        /// <summary>Lowers the leaf to the real lintel; the wall above door_top_m covers anything higher.</summary>
        public void FitTop(float topM)
        {
            var leaf = _collider.transform;
            float h = Mathf.Min(topM, leaf.localScale.y);
            if (h <= 0f) return;
            leaf.localScale = new Vector3(leaf.localScale.x, h, leaf.localScale.z);
            leaf.localPosition = new Vector3(leaf.localPosition.x, h / 2f, leaf.localPosition.z);
        }

        private void Update()
        {
            float target = IsOpen || Pushed ? 1f : 0f;
            if (Mathf.Approximately(_progress, target)) return;
            Apply(Mathf.MoveTowards(_progress, target, Time.deltaTime / _swingS));
        }

        private void Apply(float p)
        {
            _progress = p;
            var open = _away ? _closed * Quaternion.Inverse(Quaternion.Inverse(_closed) * _open) : _open; // the same 90° the other way
            transform.localRotation = Quaternion.Slerp(_closed, open, Mathf.SmoothStep(0, 1, p));
            if (p <= 0f) _away = false;
        }
    }
}

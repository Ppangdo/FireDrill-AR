using FireDrill.Core;

namespace FireDrill.Runtime
{
    /// <summary>Where the building map comes from. Today: zone_graph.json plus anchors from mobile_runtime.json.
    /// Later: the instructor's floor map converted to a zone graph (모바일 명세 3장). Bootstrap and the mobile
    /// adapter only see this interface.</summary>
    public interface IFloorMapSource
    {
        ZoneGraph Graph { get; }
        /// <summary>Real floor corners A and B in building coordinates [x, z]; false when the map has none (PC).</summary>
        bool TryGetAnchors(out Vec2 a, out Vec2 b);
    }

    /// <summary>The config set's zone_graph.json. Anchors come from mobile_runtime.json when there is one.</summary>
    public sealed class ConfigFloorMapSource : IFloorMapSource
    {
        private readonly MobileRuntimeConfig.AlignmentSettings _alignment;

        public ConfigFloorMapSource(ConfigSet config, MobileRuntimeConfig.AlignmentSettings alignment = null)
        {
            Graph = config.Graph;
            _alignment = alignment;
        }

        public ZoneGraph Graph { get; }

        public bool TryGetAnchors(out Vec2 a, out Vec2 b)
        {
            a = _alignment?.AnchorA ?? default;
            b = _alignment?.AnchorB ?? default;
            return _alignment != null;
        }
    }
}

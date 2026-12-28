using System.Linq;
using FireDrill.Core;
using FireDrill.Runtime;

namespace FireDrill.Platform.Mobile.Maps
{
    /// <summary>What the instructor sees while tapping A and B: the note and, when there is one, the photo file.</summary>
    public interface IAnchorGuide
    {
        void Guide(bool pointB, out string note, out string photoPath);
    }

    /// <summary>Trains on a downloaded map version (L4 4.9). Map, scenario and zone graph all come from the bundle; the
    /// template conversion of old phone registrations (FloorMapScenario) is not used.</summary>
    public sealed class BundleFloorMapSource : FloorMapSourceBase, IAnchorGuide
    {
        public MapBundle Bundle { get; }
        readonly MapCache _cache;

        BundleFloorMapSource(MapBundle bundle, MapCache cache, MobileRuntimeConfig mobile)
            : base(bundle.Map, bundle.Graph, bundle.Scenario, mobile?.FloorMap, bundle.Scenario.Tutorial?.ReturnZone,
                   bundle.Map.Objects.FirstOrDefault(o => o.Id == bundle.Scenario.Tutorial?.ErrandObject)?.Zone)
        {
            Bundle = bundle;
            _cache = cache;
        }

        /// <summary>Reads and checks a cached version again. Throws FloorMapException when it cannot be trained on.</summary>
        public static BundleFloorMapSource Open(MapCache cache, string floorMapId, int version, MobileRuntimeConfig mobile)
        {
            string json;
            try { json = cache.ReadBundle(floorMapId, version); }
            catch (System.IO.IOException e) { throw new FloorMapException($"{floorMapId} v{version}", "저장된 맵을 읽을 수 없습니다: " + e.Message); }
            return new BundleFloorMapSource(MapBundle.Parse(json, floorMapId, version), cache, mobile);
        }

        public void Guide(bool pointB, out string note, out string photoPath)
        {
            var anchor = pointB ? Map.Anchors.B : Map.Anchors.A;
            note = anchor.Note;
            photoPath = anchor.Photo == null ? null : _cache.PhotoPath(Map.FloorMapId, Map.Version, anchor.Photo);
        }
    }
}

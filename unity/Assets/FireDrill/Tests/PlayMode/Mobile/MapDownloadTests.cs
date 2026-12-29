using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using FireDrill.Core;
using FireDrill.Platform.Mobile;
using FireDrill.Platform.Mobile.Input;
using FireDrill.Platform.Mobile.Maps;
using FireDrill.Runtime;
using FireDrill.Tests.PlayMode;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace FireDrill.Tests.Mobile
{
    /// <summary>v2 package 09: a map saved on the real server is listed, downloaded, checked, kept, aligned and trained
    /// on; and the kept copy still aligns when the server is gone (I3, I4, L4 4.9).</summary>
    public class MapDownloadTests
    {
        private const string Id = "fm_demo_3f";
        private TestServer _server;
        private string _root;

        [TearDown]
        public void TearDown()
        {
            _server?.Dispose();
            foreach (var b in Object.FindObjectsByType<Bootstrap>()) Object.DestroyImmediate(b.gameObject);
            foreach (var h in Object.FindObjectsByType<VolumeKeyHub>()) Object.DestroyImmediate(h.gameObject);
            UiPanel.RouteTo(null);
            Time.timeScale = 1f;
            BootstrapOptions.Reset();
            if (_root != null && Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        internal static byte[] Photo()
        {
            var texture = new Texture2D(8, 8);
            try { return texture.EncodeToJPG(); }
            finally { Object.DestroyImmediate(texture); }
        }

        /// <summary>POST /maps like the web editor.</summary>
        internal static async Task<string> Upload(string url, string name, byte[] photo)
        {
            JObject Json(string path) => JObject.Parse(File.ReadAllText(Path.Combine(Paths.Repo, path)));
            var map = Json("contracts/examples/floor_map.demo_3f.json");
            map["anchors"]["A"]["photo"] = "a.jpg";
            map["anchors"]["A"]["note"] = "A 모서리";
            map["zones"][0]["polygon"][0][0] = (double)map["zones"][0]["polygon"][0][0] + 0.000043; // the editor sends full decimals
            var bundle = new JObject
            {
                ["schema_version"] = 1, ["name"] = name, ["floor_map"] = map, ["files"] = new JArray("a.jpg"),
                ["scenarios"] = new JArray(Json("unity/Assets/FireDrill/Config/scenario.json")),
            };
            return await Send(url, bundle, photo);
        }

        private static async Task<string> Send(string url, JObject bundle, byte[] photo = null)
        {
            using (var http = new HttpClient())
            using (var form = new MultipartFormDataContent())
            {
                form.Add(new StringContent(bundle.ToString(), Encoding.UTF8, "application/json"), "\"bundle\"");
                if (photo != null)
                {
                    var file = new ByteArrayContent(photo);
                    file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
                    form.Add(file, "\"files\"", "\"a.jpg\"");
                }
                http.DefaultRequestHeaders.Add("X-Device-Token", TestServer.Token);
                var response = await http.PostAsync(url + "/maps", form);
                var text = await response.Content.ReadAsStringAsync();
                Assert.IsTrue(response.IsSuccessStatusCode, text);
                return text;
            }
        }

        private static IEnumerator Done(Task task)
        {
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted) throw task.Exception.GetBaseException();
        }

        private static IEnumerator Done(MapCatalog catalog)
        {
            yield return Harness.WaitFor(() => { catalog.Update(); return !catalog.Busy; }, 20, () => "still busy: " + catalog.Message);
        }

        private MapCatalog Catalog(string token = TestServer.Token) =>
            new MapCatalog(new MapServer(new PhoneServer { ServerUrl = _server.Url, DeviceId = TestServer.Device, DeviceToken = token }, 5f),
                           new MapCache(_root, 2));

        [UnityTest]
        public IEnumerator Map_FromTheRealServer_IsKept_Aligned_AndTrainedOn_EvenWithoutTheServer()
        {
            _root = Path.Combine(Paths.Out, "maps_" + Guid.NewGuid().ToString("N"));
            _server = new TestServer();
            yield return _server.Start();
            var photo = Photo();
            yield return Done(Upload(_server.Url, "본관 3층", photo));

            using (var stranger = Catalog("wrong"))
            {
                stranger.Refresh();
                yield return Done(stranger);
                StringAssert.Contains("토큰", stranger.Message);
            }

            using (var catalog = Catalog())
            {
                catalog.Refresh();
                yield return Done(catalog);
                Assert.AreEqual("", catalog.Message);
                var row = catalog.Rows.Single();
                Assert.AreEqual((Id, "본관 3층", 1, 0), (row.FloorMapId, row.Name, row.ServerVersion, row.CachedVersion));

                bool? ok = null;
                catalog.Prepare(Id, 1, r => ok = r);
                yield return Done(catalog);
                Assert.IsTrue(ok, catalog.Message);
                CollectionAssert.AreEqual(photo, File.ReadAllBytes(catalog.Cache.PhotoPath(Id, 1, "a.jpg")));

                // A newer version is offered, not taken.
                yield return Done(Upload(_server.Url, "본관 3층", photo));
                catalog.Refresh();
                yield return Done(catalog);
                row = catalog.Rows.Single();
                Assert.AreEqual((2, 1, true), (row.ServerVersion, row.CachedVersion, row.HasNewer));

                // Choosing the kept version again asks for the button pairs and keeps the photos.
                ok = null;
                catalog.Prepare(Id, 1, r => ok = r);
                yield return Done(catalog);
                Assert.IsTrue(ok, catalog.Message);
                Assert.IsTrue(File.Exists(catalog.Cache.PhotoPath(Id, 1, "a.jpg")));

                ok = null;
                catalog.Prepare(Id, 9, r => ok = r);
                yield return Done(catalog);
                Assert.IsFalse(ok);
                StringAssert.Contains("404", catalog.Message);
            }

            BundleFloorMapSource source = null;
            var boot = LaunchWithoutServer(Id, s => source = s);
            source.Guide(false, out var note, out var path);
            Assert.AreEqual("A 모서리", note);
            CollectionAssert.AreEqual(photo, File.ReadAllBytes(path));
            yield return AlignAndStand(boot, source);
        }

        /// <summary>L1 → L4: what the web editor uploads. A and B are not along an axis and there is no tutorial.</summary>
        [UnityTest]
        public IEnumerator EditorMap_IsDownloaded_Aligned_AndBurns()
        {
            _root = Path.Combine(Paths.Out, "maps_" + Guid.NewGuid().ToString("N"));
            _server = new TestServer();
            yield return _server.Start();
            var bundle = JObject.Parse(File.ReadAllText(Path.Combine(Paths.Repo, "contracts/examples/floor_map_draft.min.bundle.json")));
            var id = (string)bundle["floor_map"]["floor_map_id"];
            yield return Done(Send(_server.Url, bundle));
            using (var catalog = Catalog())
            {
                catalog.Refresh();
                yield return Done(catalog);
                bool? ok = null;
                catalog.Prepare(id, 1, r => ok = r);
                yield return Done(catalog);
                Assert.IsTrue(ok, catalog.Message);
            }

            BundleFloorMapSource source = null;
            var boot = LaunchWithoutServer(id, s => source = s);
            yield return AlignAndStand(boot, source);
            boot.Flow.TutorialDone();
            Assert.AreEqual(FlowState.PreFire, boot.Flow.State);
            Time.timeScale = 10f;
            yield return Harness.WaitFor(() => boot.Flow.State == FlowState.Fire, 20, () => $"state {boot.Flow.State}, t {boot.Flow.T}, paused {boot.Flow.PauseReasons}");
        }

        private Bootstrap LaunchWithoutServer(string id, Action<BundleFloorMapSource> opened)
        {
            _server.Dispose();
            _server = null;
            var cache = new MapCache(_root, 2); // the app starts again, no server
            BootstrapOptions.Reset();
            BootstrapOptions.MapSource = (config, mob) =>
            {
                var source = BundleFloorMapSource.Open(cache, id, 1, mob);
                opened(source);
                return source;
            };
            BootstrapOptions.PlatformArgs = new Dictionary<string, string> { ["wearable"] = "off", ["diag_dir"] = Path.Combine(Paths.Out, "mobile", "diag") };
            BootstrapOptions.Platform = "mobile";
            BootstrapOptions.Offline = true;
            BootstrapOptions.LogDir = Path.Combine(Paths.Out, "mobile");
            var boot = Harness.Launch();
            Assert.IsNull(boot.ConfigError, boot.ConfigError);
            return boot;
        }

        private static IEnumerator AlignAndStand(Bootstrap boot, BundleFloorMapSource source)
        {
            var mobile = (MobilePlatform)boot.Platform;
            var camera = new Pose(new Vector3(0, 0.3f, 0), Quaternion.identity);
            mobile.TrackingProbe = () => true;
            mobile.PoseProbe = () => camera;
            yield return Harness.WaitFor(() => boot.Flow.State == FlowState.Calibration, 10, () => "never reached Calibration");
            yield return null;
            Assert.AreEqual(AlignmentState.None, mobile.AlignmentState);
            float baseline = source.Map.Anchors.BaselineM;
            var a = new Vector3(1f, -1.3f, 2f);
            Assert.IsTrue(mobile.TryAlign(a, a + new Vector3(baseline, 0, 0)), mobile.Feedback);
            Assert.AreEqual(AlignmentState.Placed, mobile.AlignmentState);
            mobile.ConfirmDoorCheck();
            Assert.AreEqual(AlignmentState.Confirmed, mobile.AlignmentState);

            var spawn = boot.Config.Scenario.PlayerSpawn.Pos;
            var root = boot.Building.transform;
            camera = new Pose(root.TransformPoint(new Vector3(spawn.X, 1.7f, spawn.Z)), root.rotation);
            yield return Harness.WaitFor(() => boot.Flow.State == FlowState.Tutorial, 10, () => $"state {boot.Flow.State}, paused {boot.Flow.PauseReasons}");
            Assert.AreEqual(boot.Config.Graph.ZoneAt(spawn), boot.Config.Graph.ZoneAt(mobile.Head));
        }
    }
}

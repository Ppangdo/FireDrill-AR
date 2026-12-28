using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FireDrill.Core;
using FireDrill.Platform.Mobile.Maps;
using NUnit.Framework;
using UnityEngine;

namespace FireDrill.Tests.Mobile
{
    /// <summary>L4 4.9, 5.1: map versions on the phone, in a temporary folder.</summary>
    public class MapCacheTests
    {
        const string Id = "fm_a";
        static readonly KeyValuePair<string, byte[]>[] NoPhotos = new KeyValuePair<string, byte[]>[0];
        string _root;

        [SetUp]
        public void SetUp() => _root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "out", "editmode", "maps_" + Guid.NewGuid().ToString("N")));

        [TearDown]
        public void TearDown() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

        MapCache New(int keep = 3) => new MapCache(_root, keep);
        static int[] Versions(MapCache c, string id = Id) => c.Entries.Where(e => e.FloorMapId == id).Select(e => e.Version).ToArray();

        [Test]
        public void StoredVersion_IsThereAfterRestart_WithPhotosAndLastChoice()
        {
            var cache = New();
            cache.Store(Id, 1, "본관 3층", "{\"n\":1}", new[] { new KeyValuePair<string, byte[]>("a.jpg", new byte[] { 1, 2 }) });
            cache.Choose(Id, 1, "s_x");

            cache = New();
            Assert.AreEqual("{\"n\":1}", cache.ReadBundle(Id, 1));
            CollectionAssert.AreEqual(new byte[] { 1, 2 }, File.ReadAllBytes(cache.PhotoPath(Id, 1, "a.jpg")));
            Assert.AreEqual("본관 3층", cache.Entries.Single().Name);
            Assert.AreEqual((Id, 1, "s_x"), (cache.Last.FloorMapId, cache.Last.Version, cache.Last.ScenarioId));
        }

        [Test]
        public void FailedWrite_LeavesNothing_AndKeepsTheOldCopy()
        {
            var cache = New();
            cache.Store(Id, 1, "a", "old", NoPhotos);
            var bad = new[] { new KeyValuePair<string, byte[]>("missing_dir/a.jpg", new byte[1]) };
            Assert.Catch<IOException>(() => cache.Store(Id, 1, "a", "new", bad));
            Assert.Catch<IOException>(() => cache.Store(Id, 2, "a", "new", bad));
            Assert.AreEqual("old", cache.ReadBundle(Id, 1));
            CollectionAssert.AreEqual(new[] { 1 }, Versions(cache));
            CollectionAssert.IsEmpty(Directory.GetDirectories(_root, ".tmp-*"));
        }

        [Test]
        public void InterruptedWrite_IsClearedAtStart_DamagedIndexIsRebuilt()
        {
            New().Store(Id, 1, "a", "x", NoPhotos);
            Directory.CreateDirectory(Path.Combine(_root, ".tmp-left", "files"));
            Directory.CreateDirectory(Path.Combine(_root, Id, "v2")); // no bundle.json: not a version
            File.WriteAllText(Path.Combine(_root, "index.json"), "{ broken");
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("map index rebuilt"));
            var cache = New();
            CollectionAssert.AreEqual(new[] { 1 }, Versions(cache));
            Assert.IsNull(cache.Last);
            CollectionAssert.IsEmpty(Directory.GetDirectories(_root, ".tmp-*"));
        }

        [Test]
        public void KeepVersions_DropsOldest_ExceptVersionsInUse_AndPerMap()
        {
            var cache = New(keep: 2);
            cache.Store("fm_b", 1, "b", "x", NoPhotos);
            cache.Store(Id, 1, "a", "x", NoPhotos);
            cache.Choose(Id, 1, "s");
            cache.Store(Id, 2, "a", "x", NoPhotos, new[] { 1 });
            cache.Store(Id, 3, "a", "x", NoPhotos, new[] { 1 });
            CollectionAssert.AreEqual(new[] { 3, 2, 1 }, Versions(cache), "v1 belongs to a run not sent yet");
            cache.Store(Id, 4, "a", "x", NoPhotos);
            CollectionAssert.AreEqual(new[] { 4, 3 }, Versions(cache));
            Assert.IsFalse(cache.Has(Id, 1));
            Assert.IsNull(cache.Last, "the chosen version is gone");
            CollectionAssert.AreEqual(new[] { 1 }, Versions(cache, "fm_b"));
        }

        [Test]
        public void SameVersionAgain_ReplacesIt_BadIdIsRefused()
        {
            var cache = New();
            cache.Store(Id, 1, "a", "one", new[] { new KeyValuePair<string, byte[]>("a.jpg", new byte[1]) });
            cache.Store(Id, 1, "a", "two", NoPhotos);
            Assert.AreEqual("two", cache.ReadBundle(Id, 1));
            Assert.IsFalse(File.Exists(cache.PhotoPath(Id, 1, "a.jpg")));
            cache.ReplaceBundle(Id, 1, "three");
            Assert.AreEqual("three", cache.ReadBundle(Id, 1));
            Assert.AreEqual(1, cache.Entries.Count);
            Assert.Throws<ArgumentException>(() => cache.Store("../x", 1, "a", "x", NoPhotos));
        }

        [Test]
        public void Catalog_WithoutServer_ListsTheCache_AndCachedVersionStaysUsable()
        {
            var cache = New();
            cache.Store(Id, 1, "a", "x", NoPhotos);
            var catalog = new MapCatalog(null, cache);
            Assert.AreEqual(MapCatalog.NoServer, catalog.Message);
            Assert.AreEqual((1, 0, false), (catalog.Rows.Single().CachedVersion, catalog.Rows.Single().ServerVersion, catalog.Rows.Single().HasNewer));

            // A server address nobody answers on.
            var nobody = new PhoneServer { ServerUrl = "http://127.0.0.1:9", DeviceId = "p", DeviceToken = "t" };
            using (catalog = new MapCatalog(new MapServer(nobody, 3f), cache))
            {
                catalog.Refresh();
                Finish(catalog);
                Assert.IsFalse(catalog.ServerReached);
                StringAssert.StartsWith(MapCatalog.NoServer, catalog.Message);
                Assert.AreEqual(1, catalog.Rows.Count);
                bool? old = null, missing = null;
                catalog.Prepare(Id, 1, ok => old = ok);
                Finish(catalog);
                catalog.Prepare(Id, 2, ok => missing = ok);
                Finish(catalog);
                Assert.IsTrue(old, "the kept version is still usable");
                Assert.IsFalse(missing, "a version that was never downloaded is not");
            }
        }

        static void Finish(MapCatalog catalog)
        {
            for (int i = 0; i < 200 && catalog.Busy; i++) { Thread.Sleep(50); catalog.Update(); }
            Assert.IsFalse(catalog.Busy, "request never ended");
        }

        [Test]
        public void PhoneServer_FileWins_OfflinePackageMeansNone_BadValuesAreTold()
        {
            Directory.CreateDirectory(_root);
            var path = Path.Combine(_root, "server.json");
            var app = new AppConfig { ServerUrl = "http://127.0.0.1:8000", DeviceId = "pc-01", DeviceToken = "t", Offline = true };
            Assert.IsNull(PhoneServer.Load(app, path, out var error));
            Assert.IsNull(error);
            app.Offline = false;
            Assert.AreEqual("pc-01", PhoneServer.Load(app, path, out _).DeviceId);

            var mine = new PhoneServer { ServerUrl = "http://192.168.0.10:8000", DeviceId = "phone-01", DeviceToken = "abc" };
            File.WriteAllText(path, FireDrillJson.Serialize(mine));
            Assert.AreEqual("phone-01", PhoneServer.Load(app, path, out error).DeviceId);
            mine.ServerUrl = "192.168.0.10:8000";
            File.WriteAllText(path, FireDrillJson.Serialize(mine));
            Assert.IsNull(PhoneServer.Load(app, path, out error), "never falls back to another server silently");
            StringAssert.Contains("http://", error);
            File.WriteAllText(path, "{");
            Assert.IsNull(PhoneServer.Load(app, path, out error));
            Assert.IsNotNull(error);
        }
    }
}

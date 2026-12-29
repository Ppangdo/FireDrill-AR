using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FireDrill.Core;

namespace FireDrill.Platform.Mobile.Maps
{
    /// <summary>One line of the map list: a map known to the server, the cache, or both.</summary>
    public sealed class MapRow
    {
        public string FloorMapId { get; internal set; }
        public string Name { get; internal set; }
        /// <summary>Newest version on the server; 0 = not on the server, or the server was not reached.</summary>
        public int ServerVersion { get; internal set; }
        /// <summary>Newest version on this phone; 0 = none.</summary>
        public int CachedVersion { get; internal set; }
        public bool HasNewer => ServerVersion > CachedVersion;
    }

    /// <summary>
    /// Map list, download and cache for the menu (L4 4.9). One request at a time: network work runs on tasks, results
    /// are checked, stored and shown in <see cref="Update"/> on the main thread. Without a server the cache still lists.
    /// </summary>
    public sealed class MapCatalog : IDisposable
    {
        public const string NoServer = "서버 없음: 훈련은 서버가 있어야 시작합니다";

        readonly MapServer _server;
        Task _task;
        Action _finish;
        Action<string> _failed;
        List<MapList.Item> _onServer = new List<MapList.Item>();

        public MapCache Cache { get; }
        /// <summary>Versions of a map that runs not sent yet were on: never pruned (L4 4.9).</summary>
        public Func<string, ICollection<int>> InUse { get; set; }
        public IReadOnlyList<MapRow> Rows { get; private set; }
        public bool Busy => _task != null;
        /// <summary>The server answered the last request.</summary>
        public bool ServerReached { get; private set; }
        /// <summary>What is going on or what went wrong, for the screen ("" = nothing).</summary>
        public string Message { get; private set; } = "";

        /// <param name="server">null = no server address yet: cache only.</param>
        public MapCatalog(MapServer server, MapCache cache)
        {
            _server = server;
            Cache = cache;
            BuildRows();
            if (server == null) Message = NoServer;
        }

        /// <summary>GET /maps.</summary>
        public void Refresh()
        {
            if (_server == null || Busy) return;
            Message = "맵 목록을 받는 중…";
            var list = _server.List();
            Run(list, () =>
            {
                _onServer = list.Result.Maps.Where(m => MapBundle.IsMapId(m.FloorMapId) && m.LatestVersion >= 1).ToList();
                Message = _onServer.Count == 0 ? "서버에 저장된 맵이 없습니다" : "";
                BuildRows();
            }, why => { _onServer.Clear(); BuildRows(); Message = $"{NoServer}\n{why}"; });
        }

        /// <summary>Get a version ready to train on. Not cached: bundle and photos are downloaded and checked. Cached: the
        /// button pairs are brought up to date (they change without a new version), and a version whose content differs
        /// (the server's database was replaced) is downloaded again. <paramref name="done"/> gets false when the version
        /// cannot be used; a cached version stays usable when the server is not reached.</summary>
        public void Prepare(string floorMapId, int version, Action<bool> done)
        {
            if (Busy) return;
            bool cached = Cache.Has(floorMapId, version);
            if (_server == null) { done(cached); return; }
            string before = cached ? Cache.ReadBundle(floorMapId, version) : null;
            Message = cached ? "버튼 짝을 확인하는 중…" : $"맵 v{version}을 받는 중…";
            var download = Download(floorMapId, version, before);
            Run(download, () =>
            {
                var (json, name, photos) = download.Result;
                if (photos == null) Cache.ReplaceBundle(floorMapId, version, json);
                else Cache.Store(floorMapId, version, name, json, photos, InUse?.Invoke(floorMapId));
                BuildRows();
                Message = "";
                done(true);
            }, why =>
            {
                Message = (cached ? "저장된 맵을 그대로 씁니다: " : "맵을 받지 못했습니다: ") + why;
                done(cached);
            });
        }

        /// <summary>photos = null: the cached copy has the same content, only bundle.json is replaced.</summary>
        async Task<(string json, string name, List<KeyValuePair<string, byte[]>> photos)> Download(string floorMapId, int version, string before)
        {
            var json = await _server.Bundle(floorMapId, version).ConfigureAwait(false);
            var bundle = MapBundle.Parse(json, floorMapId, version);
            if (before != null && MapBundle.SameContent(before, json)) return (json, bundle.Name, null);
            var photos = new List<KeyValuePair<string, byte[]>>();
            foreach (var file in bundle.Files)
                photos.Add(new KeyValuePair<string, byte[]>(file, await _server.Photo(floorMapId, version, file).ConfigureAwait(false)));
            return (json, bundle.Name, photos);
        }

        void Run(Task task, Action finish, Action<string> failed)
        {
            _task = task;
            _finish = finish;
            _failed = failed;
        }

        /// <summary>Every frame.</summary>
        public void Update()
        {
            if (_task == null || !_task.IsCompleted) return;
            var (task, finish, failed) = (_task, _finish, _failed);
            _task = null; // the callbacks may start the next request
            var error = task.IsCanceled ? new OperationCanceledException() : task.Exception?.GetBaseException();
            ServerReached = error == null || error is FloorMapException;
            if (error == null)
            {
                try { finish(); return; }
                catch (Exception e) { error = e.GetBaseException(); } // e.g. the phone's storage is full
            }
            UnityEngine.Debug.Log("[FireDrill] maps: " + error.Message);
            failed(error.Message);
        }

        void BuildRows()
        {
            var rows = _onServer.Select(m => new MapRow { FloorMapId = m.FloorMapId, Name = m.Name, ServerVersion = m.LatestVersion }).ToList();
            foreach (var entry in Cache.Entries) // newest version of a map first
            {
                var row = rows.FirstOrDefault(r => r.FloorMapId == entry.FloorMapId);
                if (row == null) rows.Add(row = new MapRow { FloorMapId = entry.FloorMapId, Name = entry.Name });
                if (row.CachedVersion == 0) row.CachedVersion = entry.Version;
            }
            Rows = rows.OrderBy(r => r.Name, StringComparer.Ordinal).ThenBy(r => r.FloorMapId, StringComparer.Ordinal).ToList();
        }

        public void Dispose() => _server?.Dispose();
    }
}

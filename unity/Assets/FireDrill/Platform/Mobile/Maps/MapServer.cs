using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using FireDrill.Core;
using Newtonsoft.Json.Linq;

namespace FireDrill.Platform.Mobile.Maps
{
    /// <summary>GET /maps answer (I4).</summary>
    public sealed class MapList
    {
        public int SchemaVersion { get; set; }
        public string ServerTime { get; set; }
        public List<Item> Maps { get; set; } = new List<Item>();

        public sealed class Item
        {
            public string FloorMapId { get; set; }
            public string BuildingId { get; set; }
            public string Name { get; set; }
            public int LatestVersion { get; set; }
            public string UpdatedAt { get; set; }
        }
    }

    /// <summary>A request that failed; the message is Korean and meant for the screen.</summary>
    public sealed class MapServerException : Exception
    {
        public MapServerException(string message, Exception inner = null) : base(message, inner) { }
    }

    /// <summary>The three I4 requests the phone makes. Tasks run off the main thread and never touch Unity.</summary>
    public sealed class MapServer : IDisposable
    {
        readonly HttpClient _http;
        readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public MapServer(PhoneServer server, float timeoutS)
        {
            _http = new HttpClient { BaseAddress = new Uri(server.ServerUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(timeoutS) };
            _http.DefaultRequestHeaders.Add("X-Device-Token", server.DeviceToken);
        }

        public async Task<MapList> List()
        {
            var text = await Text("maps").ConfigureAwait(false);
            try { return FireDrillJson.Deserialize<MapList>(text); }
            catch (Newtonsoft.Json.JsonException e) { throw new MapServerException("맵 목록을 읽을 수 없습니다: " + e.Message, e); }
        }

        /// <summary>The bundle exactly as sent; the cache keeps this text.</summary>
        public Task<string> Bundle(string floorMapId, int version) => Text($"maps/{floorMapId}/versions/{version}");

        public Task<byte[]> Photo(string floorMapId, int version, string name) =>
            Get($"maps/{floorMapId}/versions/{version}/files/{Uri.EscapeDataString(name)}", c => c.ReadAsByteArrayAsync());

        Task<string> Text(string path) => Get(path, c => c.ReadAsStringAsync());

        async Task<T> Get<T>(string path, Func<HttpContent, Task<T>> read)
        {
            try
            {
                using (var response = await _http.GetAsync(path, _cts.Token).ConfigureAwait(false))
                {
                    if (response.IsSuccessStatusCode) return await read(response.Content).ConfigureAwait(false);
                    int status = (int)response.StatusCode;
                    var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    throw new MapServerException(status == 401 ? "서버가 기기 토큰을 받지 않습니다" : $"서버 오류 {status}: {Message(body)}");
                }
            }
            catch (OperationCanceledException e) when (!_cts.IsCancellationRequested) { throw new MapServerException("서버가 제때 답하지 않습니다", e); }
            catch (HttpRequestException e) { throw new MapServerException("서버에 닿지 않습니다 (주소와 Wi-Fi 확인)", e); }
        }

        static string Message(string body)
        {
            try { return (string)JObject.Parse(body)["error"]?["message"] ?? body; }
            catch (Exception) { return body.Length > 200 ? body.Substring(0, 200) : body; }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _http.Dispose();
        }
    }
}
